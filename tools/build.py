#!/usr/bin/env python3
"""
Maintainer build for Living Los Santos.

WHAT THIS IS
------------
This repository does not vendor the proprietary GTA V runtime or the official
ScriptHookVDotNet binaries. On a normal Windows machine you build the mod with
MSBuild/Visual Studio (see README.md — that is the supported path for users).

This script exists so the maintainer (or CI) can verify that the sources
compile, on a machine without Windows or .NET Framework, using:

  * .NET Core 3.1 runtime      — from the `dotnetcore2` wheel on PyPI
                                 (pure runtime, no SDK needed)
  * Roslyn (Microsoft.CodeAnalysis 3.3) — from the `gg.sunday.roslyn` package
                                 on npmjs.org (compiler as a library)
  * pythonnet + clr-loader     — to drive the compiler in-process
  * OpenSSL 1.1                — .NET Core 3.1's crypto backend; needed only
                                 when emitting assemblies (SHA hashing)

All third-party inputs are pinned by URL + SHA-256 (see PINNED below).

WHAT IT BUILDS
--------------
  1. tools/stubs/System.Drawing.cs        -> System.Drawing.dll        (4.0.0.0)   ┐ compile-time only
  2. tools/stubs/System.Windows.Forms.cs  -> System.Windows.Forms.dll  (4.0.0.0)   ┘ identities match .NET Framework
  3. ScriptHookVDotNet v3.6.0 (pinned tarball from codeload.github.com)
     source/scripting_v3                  -> ScriptHookVDotNet3.dll    (3.6.0.0)   (verification reference; never shipped)
  4. LivingLosSantos/source/**            -> LivingLosSantos.dll                 (the mod; copied to dist/)

REQUIREMENTS
------------
  python3 -m pip install -r tools/requirements.txt
  .NET Core 3.1 needs libssl 1.1 / libcrypto 1.1 in the loader path for emit
  (Debian 12 ships only OpenSSL 3, so see README "Offline build": building
  OpenSSL 1.1.1w from source works and takes ~1 minute with 2 cores).

USAGE
-----
  python3 tools/build.py                    # full build + verification, outputs to dist/
  python3 tools/build.py --work /tmp/lls    # custom build workspace
  python3 tools/build.py --skip-verify      # skip the assembly-load smoke test
"""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import shutil
import subprocess
import sys
import tarfile
import urllib.request
import xml.etree.ElementTree as ET
import zipfile
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parent.parent
MOD_DIR = REPO_ROOT / "LivingLosSantos"
STUBS_DIR = REPO_ROOT / "tools" / "stubs"

# Pinned third-party artifacts (URL, sha256). DO NOT bump without re-verifying.
PINNED = {
    "dotnetcore2_whl": (
        "https://files.pythonhosted.org/packages/d9/04/ddd3fc5c374870e5e3d386b18512e8c0c7557aca9fbc1d9f286bf9f4844d/dotnetcore2-3.1.23-py3-none-manylinux1_x86_64.whl",
        "5f076ddc39da0c685e7de20ecb91ee81185928918ec86fbeb3bffc55dd867ab5",
    ),
    "roslyn_tgz": (
        "https://registry.npmjs.org/gg.sunday.roslyn/-/gg.sunday.roslyn-1.0.0.tgz",
        "54c4e080ed89b3626927523d18dd18123aa587a3eb3224dbbab114393019760f",
    ),
    "shvdn_tarball": (
        "https://codeload.github.com/scripthookvdotnet/scripthookvdotnet/tar.gz/refs/tags/v3.6.0",
        "e63896b3a34362e6f8b0dc0c30c8fed9e601db71f7c42dd01b1782724ce37287",
    ),
}

SHVDN_CSPROJ = "source/scripting_v3/ScriptHookVDotNet_APIv3.csproj"
MOD_CSPROJ = "LivingLosSantos.csproj"

# Framework facade assemblies in the 3.1 runtime whose (empty) identities clash
# with our .NET Framework compile-time shims. Excluded from reference sets.
EXCLUDED_FROM_REFS = {"System.Drawing.dll", "System.Windows.dll", "System.Drawing.Primitives.dll"}

RUNTIME_CONFIG_TEMPLATE = (
    '{"runtimeOptions":{"tfm":"netcoreapp3.1","framework":'
    '{"name":"Microsoft.NETCore.App","version":"3.1.23"},'
    '"configProperties":{"System.Globalization.Invariant":true}}}'
)

# ---------------------------------------------------------------------------
# small helpers
# ---------------------------------------------------------------------------

def log(msg: str) -> None:
    print(f"[build] {msg}", flush=True)


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with open(path, "rb") as fh:
        for chunk in iter(lambda: fh.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def fetch(url: str, dest: Path, expected_sha256: str) -> None:
    if dest.exists():
        if sha256_file(dest) == expected_sha256:
            log(f"cached {dest.name}")
            return
        log(f"hash mismatch on cached {dest.name}; re-downloading")
        dest.unlink()
    log(f"downloading {url}")
    dest.parent.mkdir(parents=True, exist_ok=True)
    with urllib.request.urlopen(url, timeout=600) as response, open(dest, "wb") as out:
        shutil.copyfileobj(response, out)
    actual = sha256_file(dest)
    if actual != expected_sha256:
        raise RuntimeError(f"SHA-256 mismatch for {url}:\n  expected {expected_sha256}\n  actual   {actual}")


def compile_items_from_csproj(csproj_path: Path) -> list[Path]:
    """Return the Compile item list of a classic (non-SDK) .csproj."""
    tree = ET.parse(csproj_path)
    root = tree.getroot()
    # classic csproj uses the msbuild namespace
    ns = ""
    if root.tag.startswith("{"):
        ns = root.tag[: root.tag.index("}") + 1]
    base = csproj_path.parent
    items: list[Path] = []
    for include in root.iter(f"{ns}Compile"):
        rel = include.get("Include")
        if not rel:
            continue
        rel = rel.replace("\\", "/")
        items.append(base / rel)
    return [p for p in items if p.suffix.lower() == ".cs"]


def runtime_ref_dir(dotnet_root: Path) -> Path:
    fx = dotnet_root / "shared" / "Microsoft.NETCore.App"
    if not fx.is_dir():
        raise RuntimeError(f"Microsoft.NETCore.App not found under {dotnet_root}")
    versions = sorted(p for p in fx.iterdir() if p.is_dir())
    if not versions:
        raise RuntimeError(f"No runtime versions under {fx}")
    return versions[-1]


def runtime_refs(dotnet_root: Path) -> list[Path]:
    ref_dir = runtime_ref_dir(dotnet_root)
    return sorted(p for p in ref_dir.glob("*.dll") if p.name not in EXCLUDED_FROM_REFS)


# ---------------------------------------------------------------------------
# pythonnet / coreclr bootstrap
# ---------------------------------------------------------------------------

def write_runtime_config(work_dir: Path) -> Path:
    cfg = work_dir / "runtimeconfig.json"
    cfg.write_text(RUNTIME_CONFIG_TEMPLATE, encoding="utf-8")
    return cfg


def _load_coreclr(dotnet_root: Path, runtime_config: Path):
    os.environ.setdefault("DOTNET_SYSTEM_GLOBALIZATION_INVARIANT", "1")
    try:
        import pythonnet
        from clr_loader import get_coreclr
    except ImportError as exc:  # pragma: no cover - environment problem
        raise SystemExit(
            "pythonnet/clr-loader not installed. Run:\n"
            "  python3 -m pip install -r tools/requirements.txt"
        ) from exc
    runtime = get_coreclr(runtime_config=str(runtime_config), dotnet_root=str(dotnet_root))
    pythonnet.set_runtime(runtime)
    import clr  # noqa: F401
    return runtime


def crypto_self_test(dotnet_root: Path, runtime_config: Path) -> bool:
    probe = (
        "import os,sys\n"
        "os.environ['DOTNET_SYSTEM_GLOBALIZATION_INVARIANT']='1'\n"
        "from clr_loader import get_coreclr\n"
        "import pythonnet\n"
        f"rt = get_coreclr(runtime_config={str(runtime_config)!r}, dotnet_root={str(dotnet_root)!r})\n"
        "pythonnet.set_runtime(rt)\n"
        "import clr\n"
        "from System.Security.Cryptography import SHA256\n"
        "SHA256.Create().ComputeHash(b'lls')\n"
        "print('crypto-ok')\n"
    )
    result = subprocess.run([sys.executable, "-c", probe], capture_output=True, text=True, timeout=120)
    return "crypto-ok" in (result.stdout or "")


# ---------------------------------------------------------------------------
# Roslyn driver (runs inside coreclr via pythonnet)
# ---------------------------------------------------------------------------

class RoslynCompiler:
    def __init__(self, dotnet_root: Path, runtime_config: Path, roslyn_dir: Path):
        if not crypto_self_test(dotnet_root, runtime_config):
            raise SystemExit(
                "libssl 1.1 not usable by .NET Core 3.1 (SHA256 self-test failed).\n"
                "Debian 12+ ships OpenSSL 3 only. Build OpenSSL 1.1.1w from source\n"
                "(takes ~1 minute) and re-run with:\n"
                "  LD_LIBRARY_PATH=/path/to/openssl111-lib python3 tools/build.py\n"
                "See README.md -> 'Offline (Linux/CI) build' for exact commands."
            )
        _load_coreclr(dotnet_root, runtime_config)
        import clr

        roslyn_binaries = [
            "System.Collections.Immutable.dll",
            "System.Reflection.Metadata.dll",
            "System.Buffers.dll",
            "System.Memory.dll",
            "System.Numerics.Vectors.dll",
            "System.Runtime.CompilerServices.Unsafe.dll",
            "System.Linq.Expressions.dll",
            "Microsoft.CodeAnalysis.dll",
            "Microsoft.CodeAnalysis.CSharp.dll",
        ]
        for name in roslyn_binaries:
            candidate = roslyn_dir / name
            if not candidate.is_file():
                raise RuntimeError(f"Roslyn binary missing: {candidate}")
            clr.AddReference(str(candidate))

        from System.Collections.Generic import List
        from Microsoft.CodeAnalysis import MetadataReference

        self._List = List
        self._MetadataReference = MetadataReference

    def compile(self, assembly_name: str, sources: list[Path], refs: list[Path],
                out_dll: Path, allow_unsafe: bool = True, csharp8: bool = False,
                defines: tuple[str, ...] = ()) -> list[str]:
        import clr
        from System.Collections.Generic import List
        from System.IO import MemoryStream
        from System.Text import UTF8Encoding
        from Microsoft.CodeAnalysis import (
            MetadataReference, OutputKind, OptimizationLevel, Platform, SyntaxTree,
            DocumentationMode, SourceCodeKind, DiagnosticSeverity,
        )
        from Microsoft.CodeAnalysis.CSharp import (
            CSharpCompilation, CSharpCompilationOptions, CSharpParseOptions,
            CSharpSyntaxTree, LanguageVersion,
        )
        from Microsoft.CodeAnalysis.Text import SourceText, SourceHashAlgorithm

        refs_list = List[MetadataReference]()
        for ref in refs:
            refs_list.Add(MetadataReference.CreateFromFile(str(ref)))

        define_list = List[str]()
        for define in defines:
            define_list.Add(define)

        parse_options = CSharpParseOptions(
            LanguageVersion.CSharp8 if csharp8 else LanguageVersion.CSharp7_3,
            DocumentationMode.Parse,
            SourceCodeKind.Regular,
            define_list,
        )

        encoding = UTF8Encoding(False)
        trees = List[SyntaxTree]()
        for src in sources:
            text = src.read_text(encoding="utf-8")
            source_text = SourceText.From(text, encoding, SourceHashAlgorithm.Sha256)
            trees.Add(CSharpSyntaxTree.ParseText(source_text, parse_options, str(src)))

        options = CSharpCompilationOptions(
            OutputKind.DynamicallyLinkedLibrary,
            optimizationLevel=OptimizationLevel.Release,
            platform=Platform.AnyCpu,
            allowUnsafe=allow_unsafe,
        )
        compilation = CSharpCompilation.Create(assembly_name, trees, refs_list, options)

        ms = MemoryStream()
        result = compilation.Emit(ms)
        ms.Flush()
        pe_bytes = bytes(ms.ToArray())
        out_dll.parent.mkdir(parents=True, exist_ok=True)
        out_dll.write_bytes(pe_bytes)

        diagnostics = []
        error_count = 0
        for diag in result.Diagnostics:
            severity = diag.Severity  # DiagnosticSeverity enum
            if severity == DiagnosticSeverity.Error:
                diagnostics.append(str(diag))
                error_count += 1
            elif severity == DiagnosticSeverity.Warning:
                diagnostics.append("warn: " + str(diag))

        success = bool(result.Success)
        warnings = [d for d in diagnostics if d.startswith("warn:")]
        errors_list = [d for d in diagnostics if not d.startswith("warn:")]
        for warning in warnings:
            log(warning)
        log(f"emit: success={success} errors={error_count} warnings={len(warnings)} bytes={len(pe_bytes)} -> {out_dll.name}")
        if not success:
            return [f"emit failed (success=False, size={len(pe_bytes)})"] + errors_list
        return errors_list


# ---------------------------------------------------------------------------
# main pipeline
# ---------------------------------------------------------------------------

def main() -> int:
    parser = argparse.ArgumentParser(description="Build Living Los Santos offline.")
    parser.add_argument("--work", type=Path, default=REPO_ROOT / ".build", help="build workspace (default: .build/)")
    parser.add_argument("--out", type=Path, default=REPO_ROOT / "dist", help="output directory (default: dist/)")
    parser.add_argument("--skip-verify", action="store_true", help="skip the assembly-load smoke test")
    args = parser.parse_args()

    work = args.work
    work.mkdir(parents=True, exist_ok=True)
    log(f"workspace: {work}")

    # --- provision third-party artifacts (all pinned) ----------------------
    dotnet_whl = work / "dotnetcore2-3.1.23.whl"
    roslyn_tgz = work / "gg.sunday.roslyn-1.0.0.tgz"
    shvdn_tgz = work / "scripthookvdotnet-3.6.0.tar.gz"
    fetch(PINNED["dotnetcore2_whl"][0], dotnet_whl, PINNED["dotnetcore2_whl"][1])
    fetch(PINNED["roslyn_tgz"][0], roslyn_tgz, PINNED["roslyn_tgz"][1])
    fetch(PINNED["shvdn_tarball"][0], shvdn_tgz, PINNED["shvdn_tarball"][1])

    dotnet_root = work / "dotnet-runtime"
    if not (dotnet_root / "dotnet").exists():
        log("extracting .NET Core 3.1 runtime")
        with zipfile.ZipFile(dotnet_whl) as zf:
            zf.extractall(work / "dotnet-wheel")
        srcroot = work / "dotnet-wheel" / "dotnetcore2" / "bin"
        if dotnet_root.exists():
            shutil.rmtree(dotnet_root)
        shutil.copytree(srcroot, dotnet_root)
        os.chmod(dotnet_root / "dotnet", 0o755)
        shutil.rmtree(work / "dotnet-wheel")

    roslyn_dir = work / "roslyn"
    if not (roslyn_dir / "Microsoft.CodeAnalysis.CSharp.dll").exists():
        log("extracting Roslyn compiler package")
        with tarfile.open(roslyn_tgz) as tf:
            tf.extractall(work / "roslyn-extract")
        pkg = work / "roslyn-extract" / "package"
        if roslyn_dir.exists():
            shutil.rmtree(roslyn_dir)
        shutil.copytree(pkg, roslyn_dir)
        shutil.rmtree(work / "roslyn-extract")

    shvdn_dir = work / "scripthookvdotnet-3.6.0"
    if not shvdn_dir.is_dir():
        log("extracting ScriptHookVDotNet v3.6.0 sources")
        with tarfile.open(shvdn_tgz) as tf:
            tf.extractall(work)
        if not shvdn_dir.is_dir():
            raise RuntimeError("Unexpected SHVDN tarball layout")

    runtime_config = write_runtime_config(work)
    compiler = RoslynCompiler(dotnet_root, runtime_config, roslyn_dir)
    base_refs = runtime_refs(dotnet_root)
    log(f"runtime references: {len(base_refs)} assemblies")

    # --- 1+2+2b. compile-time framework shims --------------------------------
    shim_drawing = work / "ref" / "System.Drawing.dll"
    shim_forms = work / "ref" / "System.Windows.Forms.dll"
    shim_codedom = work / "ref" / "System.CodeDom.dll"
    log("compiling System.Drawing shim (compile-time only)")
    errors = compiler.compile("System.Drawing", [STUBS_DIR / "System.Drawing.cs"], base_refs, shim_drawing, allow_unsafe=False)
    if errors:
        raise SystemExit("System.Drawing shim failed:\n" + "\n".join(errors))
    log("compiling System.Windows.Forms shim (compile-time only)")
    errors = compiler.compile("System.Windows.Forms", [STUBS_DIR / "System.Windows.Forms.cs"], base_refs, shim_forms, allow_unsafe=False)
    if errors:
        raise SystemExit("System.Windows.Forms shim failed:\n" + "\n".join(errors))
    log("compiling System.CodeDom shim (compile-time only)")
    errors = compiler.compile("System.CodeDom", [STUBS_DIR / "System.CodeDom.cs"], base_refs, shim_codedom, allow_unsafe=False)
    if errors:
        raise SystemExit("System.CodeDom shim failed:\n" + "\n".join(errors))

    refs_with_shims = base_refs + [shim_drawing, shim_forms, shim_codedom]

    # --- 3. ScriptHookVDotNet3 (verification reference; never shipped) ------
    # NOTE: the real ScriptHookVDotNet3.dll is produced from these same sources
    # by the official release. The `SHVDN.*` interop types used by scripting_v3
    # live in the native host project (ScriptHookVDotNet.vcxproj, C++/CLI), so
    # for offline verification we compile scripting_v3 + source/core into a
    # single assembly. This reference is used only to compile and smoke-test
    # the mod; it is never copied into dist/.
    shvdn_csproj = work / "scripthookvdotnet-3.6.0" / SHVDN_CSPROJ
    shvdn_sources = compile_items_from_csproj(shvdn_csproj)
    core_dir = work / "scripthookvdotnet-3.6.0" / "source" / "core"
    # ScriptDomain.cs needs .NET Framework AppDomain APIs (absent on Core) — replaced
    # by tools/stubs/SHVDN.ScriptDomain.stub.cs. Console.cs is not referenced by
    # scripting_v3 and needs Clipboard/Color members absent from our shims — excluded.
    core_exclude = {"ScriptDomain.cs", "Console.cs"}
    core_sources = [p for p in sorted(core_dir.glob("*.cs")) if p.name not in core_exclude]
    core_sources.append(STUBS_DIR / "SHVDN.ScriptDomain.stub.cs")
    if not shvdn_sources or not core_sources:
        raise SystemExit("No SHVDN sources found — csproj parse failed?")
    shvdn_out = work / "ref" / "ScriptHookVDotNet3.dll"
    log(f"compiling ScriptHookVDotNet3.dll from {len(shvdn_sources)} API + {len(core_sources)} core sources")
    errors = compiler.compile(
        "ScriptHookVDotNet3", list(shvdn_sources) + core_sources, refs_with_shims, shvdn_out,
        allow_unsafe=True, csharp8=True, defines=("TRACE",),
    )
    if errors:
        print("\n".join(errors), file=sys.stderr)
        raise SystemExit(f"ScriptHookVDotNet3 failed to compile ({len(errors)} diagnostics)")
    log("ScriptHookVDotNet3.dll built")

    # --- 4. the mod ----------------------------------------------------------
    mod_sources = compile_items_from_csproj(MOD_DIR / MOD_CSPROJ)
    if not mod_sources:
        raise SystemExit("No mod sources found — csproj parse failed?")
    if not (MOD_DIR / "LivingLosSantos.ini").is_file():
        raise SystemExit("LivingLosSantos.ini missing")
    mod_out = args.out / "LivingLosSantos.dll"
    log(f"compiling LivingLosSantos.dll from {len(mod_sources)} sources")
    errors = compiler.compile(
        "LivingLosSantos", mod_sources,
        refs_with_shims + [shvdn_out], mod_out,
        allow_unsafe=False, csharp8=False, defines=("TRACE",),
    )
    if errors:
        print("\n".join(errors), file=sys.stderr)
        raise SystemExit(f"LivingLosSantos failed to compile ({len(errors)} diagnostics)")

    shutil.copy2(MOD_DIR / "LivingLosSantos.ini", args.out / "LivingLosSantos.ini")
    log(f"wrote {mod_out}")

    # --- verification ---------------------------------------------------------
    if not args.skip_verify:
        verify_dir = work / "verify"
        if verify_dir.exists():
            shutil.rmtree(verify_dir)
        verify_dir.mkdir(parents=True)
        for artifact in (mod_out, args.out / "LivingLosSantos.ini", shvdn_out, shim_drawing, shim_forms, shim_codedom):
            shutil.copy2(artifact, verify_dir / artifact.name)
        probe = f"""
import os, sys
os.environ['DOTNET_SYSTEM_GLOBALIZATION_INVARIANT'] = '1'
from clr_loader import get_coreclr
import pythonnet
rt = get_coreclr(runtime_config={str(runtime_config)!r}, dotnet_root={str(dotnet_root)!r})
pythonnet.set_runtime(rt)
import clr
vdir = {str(verify_dir)!r}
clr.AddReference(os.path.join(vdir, 'ScriptHookVDotNet3.dll'))
clr.AddReference(os.path.join(vdir, 'LivingLosSantos.dll'))
from System.Reflection import Assembly
shvdn = Assembly.LoadFrom(os.path.join(vdir, 'ScriptHookVDotNet3.dll'))
mod = Assembly.LoadFrom(os.path.join(vdir, 'LivingLosSantos.dll'))
print('shvdn:', shvdn.FullName)
print('mod  :', mod.FullName)
script = mod.GetType('LivingLosSantos.LivingLosSantosScript')
assert script is not None, 'script type missing'
base = script.BaseType
print('script:', script.FullName, '->', base.FullName)
assert base.FullName == 'GTA.Script', 'script does not derive from GTA.Script'
ctors = [c for c in script.GetConstructors() if not c.GetParameters()]
assert ctors, 'no parameterless constructor'
types = list(mod.GetTypes())
print('types in mod:', len(types))
for t in sorted(t.FullName for t in types):
    print('   ', t)
print('VERIFY-OK')
"""
        result = subprocess.run([sys.executable, "-c", probe], capture_output=True, text=True, timeout=180)
        print(result.stdout)
        if result.returncode != 0 or "VERIFY-OK" not in result.stdout:
            print(result.stderr, file=sys.stderr)
            raise SystemExit("Verification failed")

    manifest = {
        "assembly": "LivingLosSantos.dll",
        "version": "1.0.0.0",
        "sha256": sha256_file(mod_out),
        "compiled_against": "ScriptHookVDotNet v3.6.0 (public source, compiled locally)",
        "note": "Compiled with Roslyn via tools/build.py. Not tested in-game by the author of this build.",
    }
    (args.out / "build-manifest.json").write_text(json.dumps(manifest, indent=2), encoding="utf-8")

    if not args.skip_verify:
        log("running settings verification (shipped INI + hostile INI)")
        env_python = sys.executable
        env = dict(os.environ)
        result = subprocess.run(
            [env_python, str(REPO_ROOT / "tools" / "verify_settings.py"), "--work", str(args.work), "--dist", str(args.out)],
            capture_output=True, text=True, timeout=300, env=env,
        )
        sys.stdout.write(result.stdout)
        if result.returncode != 0:
            sys.stderr.write(result.stderr)
            raise SystemExit("Settings verification failed")

    log("DONE. dist/ contains LivingLosSantos.dll, LivingLosSantos.ini and build-manifest.json")
    log("NOTE: compiling OK does not guarantee the mod works in-game. See README.md.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
