#!/usr/bin/env python3
"""
Maintainer build for Living Los Santos.

WHAT THIS IS
------------
This repository does not vendor the proprietary GTA V runtime or the official
ScriptHookVDotNet binaries. On a normal Windows machine you build the mod with
MSBuild/Visual Studio (see README.md — that is the supported path for users).

This script exists so the maintainer (or CI) can verify that the sources
compile and behave sanely, on a machine without Windows or .NET Framework.

Build outputs:
  * dist/LivingLosSantos.dll  — the mod. Compiled against REAL .NET Framework
                                4.8 reference assemblies (mono/reference-assemblies,
                                pinned+SHA256) so its assembly references match what
                                .NET Framework 4.8 can actually load at runtime.
  * .build/test-build/LivingLosSantos.dll — a .NET Core build of the same mod,
                                used ONLY to run the settings smoke tests
                                (tools/verify_settings.py). Never shipped.

WHY THE SHVDN v3.6.0 API REFERENCE (NOT THE NIGHTLY)
-----------------------------------------------------
The mod is compiled against a throwaway ScriptHookVDotNet3 reference
(assembly version 3.6.0.0) built from the legacy v3.6.0 sources (pinned +
SHA-256) — the last STABLE v3 API. The in-game runtime is expected to be
ScriptHookVDotNet v3.7.0-nightly.206, because the official v3.6.0 ASI crashes
on GTA V builds >= 1.0.3258.0. This reference choice is deliberate and safe:
SHVDN's script domain resolves the ScriptHookVDotNet* scripting API by
assembly NAME and MAJOR version, and binds the newest loaded API module
whose version is >= the requested one (see HandleResolve in
source/core/Scripting/ScriptDomain.cs, "Find the newest compatible scripting
API version"). A mod built against 3.6.0.0 therefore binds to the nightly at
runtime — that is exactly how every existing SHVDN v3 mod works. Building
against the nightly *sources* instead is not viable offline: the nightly
uses C# 9/10 constructs and InlineIL.Fody (nuget.org is unreachable here),
and a 3.7.x reference would risk refusing to bind if the installed nightly's
AssemblyVersion ever differed from the expected one.

All third-party inputs are pinned by URL + SHA-256 (see PINNED below).

REQUIREMENTS
------------
  python3 -m pip install -r tools/requirements.txt
  .NET Core 3.1 needs libssl 1.1 / libcrypto 1.1 in the loader path for emit
  (Debian 12+ ships only OpenSSL 3, so see README -> "Offline (Linux/CI) build").

USAGE
-----
  python3 tools/build.py                    # full build + verification, outputs to dist/
  python3 tools/build.py --work /tmp/lls    # custom build workspace
  python3 tools/build.py --skip-verify      # skip smoke tests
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
    # .NET Framework 4.8 reference assemblies (mono project, binary-compatible
    # with the real .NET Framework assemblies: same identities and public key
    # tokens, e.g. mscorlib 4.0.0.0 / b77a5c561934e089).
    "mono_ref_tarball": (
        "https://codeload.github.com/mono/reference-assemblies/tar.gz/refs/heads/main",
        "05cf63ebffd2c68beacb12955325993720a83c5d8b81d640da90d39ff5b7c61e",
    ),
    # SHVDN v3.6.0 sources (last STABLE v3 API) — compiled into the throwaway
    # compile-time API reference (see "WHY THE SHVDN v3.6.0 API REFERENCE" above).
    # Used for both the ship build (against net48 refs) and the test build
    # (against .NET Core refs + shims). AssemblyVersion stays 3.6.0.0 as
    # stamped by upstream's AssemblyInfo.cs.
    "shvdn_360_tarball": (
        "https://codeload.github.com/scripthookvdotnet/scripthookvdotnet/tar.gz/refs/tags/v3.6.0",
        "e63896b3a34362e6f8b0dc0c30c8fed9e601db71f7c42dd01b1782724ce37287",
    ),
}

SHVDN_360_CSPROJ = "source/scripting_v3/ScriptHookVDotNet_APIv3.csproj"
MOD_CSPROJ = "LivingLosSantos.csproj"
# Facade assemblies in the .NET Core 3.1 shared framework whose empty
# identities clash with our .NET Framework compile-time shims. Test build only.
EXCLUDED_FROM_REFS_TEST = {"System.Drawing.dll", "System.Windows.dll", "System.Drawing.Primitives.dll"}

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


def extract_tarball_strip1(tarball: Path, dest: Path) -> Path:
    if dest.is_dir() and any(dest.iterdir()):
        log(f"cached extracted {dest.name}")
        return dest
    shutil.rmtree(dest, ignore_errors=True)
    dest.mkdir(parents=True)
    log(f"extracting {tarball.name}")
    with tarfile.open(tarball) as tf:
        for member in tf.getmembers():
            parts = Path(member.name).parts
            if len(parts) <= 1:
                continue
            member.name = str(Path(*parts[1:]))
            tf.extract(member, dest)
    return dest


def compile_items_from_csproj(csproj_path: Path) -> list[Path]:
    """Return the Compile item list of a classic (non-SDK) .csproj. Test build only."""
    import xml.etree.ElementTree as ET
    tree = ET.parse(csproj_path)
    root = tree.getroot()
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
    versions = sorted(p for p in fx.iterdir() if p.is_dir())
    if not versions:
        raise RuntimeError(f"No runtime versions under {fx}")
    return versions[-1]


def netcore_refs(dotnet_root: Path) -> list[Path]:
    ref_dir = runtime_ref_dir(dotnet_root)
    return sorted(p for p in ref_dir.glob("*.dll") if p.name not in EXCLUDED_FROM_REFS_TEST)


def net48_refs(ref_root: Path) -> list[Path]:
    """.NET Framework 4.8 reference assemblies (v4.8 + netstandard facades)."""
    main = sorted(ref_root.glob("*.dll"))
    facades = sorted((ref_root / "Facades").glob("*.dll"))
    if not main or not facades:
        raise RuntimeError(f"net48 reference assemblies missing/corrupt under {ref_root}")
    return main + facades


# ---------------------------------------------------------------------------
# pythonnet / coreclr bootstrap

def write_runtime_config(work_dir: Path) -> Path:
    cfg = work_dir / "runtimeconfig.json"
    cfg.write_text(RUNTIME_CONFIG_TEMPLATE, encoding="utf-8")
    return cfg


def _load_coreclr(dotnet_root: Path, runtime_config: Path):
    os.environ.setdefault("DOTNET_SYSTEM_GLOBALIZATION_INVARIANT", "1")
    try:
        import pythonnet
        from clr_loader import get_coreclr
    except ImportError as exc:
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
        warnings = []
        for diag in result.Diagnostics:
            severity = diag.Severity  # DiagnosticSeverity enum
            if severity == DiagnosticSeverity.Error:
                diagnostics.append(str(diag))
                error_count += 1
            elif severity == DiagnosticSeverity.Warning:
                warnings.append(str(diag))

        success = bool(result.Success)
        for warning in warnings:
            log(f"warn: {warning}")
        log(f"emit: success={success} errors={error_count} warnings={len(warnings)} bytes={len(pe_bytes)} -> {out_dll.name}")
        if not success:
            return [f"emit failed (success=False, size={len(pe_bytes)})"] + diagnostics
        return diagnostics


# ---------------------------------------------------------------------------
# reference assembly hygiene check
# ---------------------------------------------------------------------------

NET48_OK_TOKENS = {
    "mscorlib": "b77a5c561934e089",
    "System": "b77a5c561934e089",
    "System.Core": "b77a5c561934e089",
    "System.Data": "b77a5c561934e089",
    "System.Xml": "b77a5c561934e089",
    "System.Windows.Forms": "b77a5c561934e089",
    "System.Drawing": "b03f5f7f11d50a3a",
    "System.CodeDom": "cc7b13ffcd2ddd51",
}


def check_reference_hygiene(dll_path: Path, work: Path, dotnet_root: Path, runtime_config: Path) -> None:
    probe = f"""
import clr
from System.Reflection import Assembly
a = Assembly.LoadFrom({str(dll_path)!r})
bad = []
ok = []
for r in a.GetReferencedAssemblies():
    ok.append((r.Name, r.Version.ToString(), ''.join(f'{{b:02x}}' for b in r.GetPublicKeyToken())))
for name, version, token in ok:
    if name == 'System.Private.CoreLib':
        bad.append((name, version, token))
    elif name.startswith('System.') and version.startswith(('4.1.', '4.2.')) and 'Facade' not in name:
        bad.append((name, version, token))
for name, version, token in ok:
    if name == 'mscorlib' and (version != '4.0.0.0' or token != 'b77a5c561934e089'):
        bad.append((name, version, token))
print('REFS-BEGIN')
for name, version, token in ok:
    print(f'REF {{name}} {{version}} {{token}}')
print('REFS-END')
print('BAD:', bad)
raise SystemExit(2 if bad else 0)
"""
    result = subprocess.run([sys.executable, "-c",
                             "import os\nos.environ['DOTNET_SYSTEM_GLOBALIZATION_INVARIANT']='1'\n"
                             "from clr_loader import get_coreclr\nimport pythonnet\n"
                             f"rt = get_coreclr(runtime_config={str(runtime_config)!r}, dotnet_root={str(dotnet_root)!r})\n"
                             "pythonnet.set_runtime(rt)\nimport clr\n" + probe],
                            capture_output=True, text=True, timeout=180)
    print(result.stdout)
    if result.returncode != 0:
        print(result.stderr, file=sys.stderr)
        raise SystemExit("Reference hygiene check failed (net48-incompatible references above)")


# ---------------------------------------------------------------------------
# main pipeline
# ---------------------------------------------------------------------------

def main() -> int:
    parser = argparse.ArgumentParser(description="Build Living Los Santos offline.")
    parser.add_argument("--work", type=Path, default=REPO_ROOT / ".build", help="build workspace (default: .build/)")
    parser.add_argument("--out", type=Path, default=REPO_ROOT / "dist", help="output directory (default: dist/)")
    parser.add_argument("--skip-verify", action="store_true", help="skip the smoke tests")
    args = parser.parse_args()

    work = args.work
    work.mkdir(parents=True, exist_ok=True)
    log(f"workspace: {work}")

    # --- provision third-party artifacts (all pinned) ----------------------
    dotnet_whl = work / "dotnetcore2-3.1.23.whl"
    roslyn_tgz = work / "gg.sunday.roslyn-1.0.0.tgz"
    mono_ref_tgz = work / "mono-reference-assemblies.tar.gz"
    shvdn_360_tgz = work / "scripthookvdotnet-3.6.0.tar.gz"
    fetch(PINNED["dotnetcore2_whl"][0], dotnet_whl, PINNED["dotnetcore2_whl"][1])
    fetch(PINNED["roslyn_tgz"][0], roslyn_tgz, PINNED["roslyn_tgz"][1])
    fetch(PINNED["mono_ref_tarball"][0], mono_ref_tgz, PINNED["mono_ref_tarball"][1])
    fetch(PINNED["shvdn_360_tarball"][0], shvdn_360_tgz, PINNED["shvdn_360_tarball"][1])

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

    # --- .NET Framework 4.8 reference assemblies ---------------------------
    net48_extract = extract_tarball_strip1(mono_ref_tgz, work / "mono-reference-assemblies")
    net48_root = work / "ref" / "net48"
    if not (net48_root / "mscorlib.dll").exists():
        shutil.rmtree(net48_root, ignore_errors=True)
        net48_root.parent.mkdir(parents=True, exist_ok=True)
        shutil.copytree(net48_extract / "v4.8", net48_root)
    net48 = net48_refs(net48_root)
    log(f"net48 reference assemblies: {len(net48)} files")

    # --- SHVDN v3.6.0 source (API reference for ship + test builds) --------
    shvdn_360_root = extract_tarball_strip1(shvdn_360_tgz, work / "scripthookvdotnet-3.6.0")

    runtime_config = write_runtime_config(work)
    compiler = RoslynCompiler(dotnet_root, runtime_config, roslyn_dir)

    shvdn_360_csproj = shvdn_360_root / SHVDN_360_CSPROJ
    api360 = compile_items_from_csproj(shvdn_360_csproj)
    core360_dir = shvdn_360_root / "source" / "core"
    core360_exclude = {"ScriptDomain.cs", "Console.cs"}
    core360 = [p for p in sorted(core360_dir.glob("*.cs")) if p.name not in core360_exclude]
    core360.append(STUBS_DIR / "SHVDN.ScriptDomain.stub.cs")
    ref_sources = api360 + core360
    log(f"SHVDN reference sources: {len(api360)} API + {len(core360)} core")

    # --- 1a) SHVDN API reference for the SHIP build (net48 refs) -----------
    ref_shvdn = work / "ref" / "ScriptHookVDotNet3.dll"
    log("compiling ScriptHookVDotNet3.dll (ship API reference, net48 refs)")
    errors = compiler.compile(
        "ScriptHookVDotNet3", ref_sources, net48, ref_shvdn,
        allow_unsafe=True, csharp8=True, defines=("TRACE",),
    )
    if errors:
        print("\n".join(errors), file=sys.stderr)
        raise SystemExit(f"SHVDN ship reference failed to compile ({len(errors)} diagnostics)")

    # --- 1b) compile-time framework shims (test build only) ----------------
    base_refs = netcore_refs(dotnet_root)
    shim_drawing = work / "ref" / "System.Drawing.dll"
    shim_forms = work / "ref" / "System.Windows.Forms.dll"
    shim_codedom = work / "ref" / "System.CodeDom.dll"
    log("compiling System.Drawing shim (test build only)")
    errors = compiler.compile("System.Drawing", [STUBS_DIR / "System.Drawing.cs"], base_refs, shim_drawing, allow_unsafe=False)
    if errors:
        raise SystemExit("System.Drawing shim failed:\n" + "\n".join(errors))
    log("compiling System.Windows.Forms shim (test build only)")
    errors = compiler.compile("System.Windows.Forms", [STUBS_DIR / "System.Windows.Forms.cs"], base_refs, shim_forms, allow_unsafe=False)
    if errors:
        raise SystemExit("System.Windows.Forms shim failed:\n" + "\n".join(errors))
    log("compiling System.CodeDom shim (test build only)")
    errors = compiler.compile("System.CodeDom", [STUBS_DIR / "System.CodeDom.cs"], base_refs, shim_codedom, allow_unsafe=False)
    if errors:
        raise SystemExit("System.CodeDom shim failed:\n" + "\n".join(errors))
    test_refs = base_refs + [shim_drawing, shim_forms, shim_codedom]

    # --- 3) legacy SHVDN reference (test build only, .NET Core refs) --------
    ref_shvdn_360 = work / "ref" / "ScriptHookVDotNet3-v3.6.0-test.dll"
    log("compiling ScriptHookVDotNet3.dll (test API reference, .NET Core refs)")
    errors = compiler.compile(
        "ScriptHookVDotNet3", ref_sources, test_refs, ref_shvdn_360,
        allow_unsafe=True, csharp8=True, defines=("TRACE",),
    )
    if errors:
        print("\n".join(errors), file=sys.stderr)
        raise SystemExit(f"legacy SHVDN reference failed to compile ({len(errors)} diagnostics)")

    # --- 4) the mod: shipping build (net48 refs) ----------------------------
    mod_sources = compile_items_from_csproj(MOD_DIR / MOD_CSPROJ)
    if not mod_sources:
        raise SystemExit("No mod sources found — csproj parse failed?")
    if not (MOD_DIR / "LivingLosSantos.ini").is_file():
        raise SystemExit("LivingLosSantos.ini missing")
    mod_out = args.out / "LivingLosSantos.dll"
    log(f"compiling LivingLosSantos.dll (net48 reference assemblies) from {len(mod_sources)} sources")
    errors = compiler.compile(
        "LivingLosSantos", mod_sources,
        net48 + [ref_shvdn], mod_out,
        allow_unsafe=False, csharp8=False, defines=("TRACE",),
    )
    if errors:
        print("\n".join(errors), file=sys.stderr)
        raise SystemExit(f"LivingLosSantos failed to compile ({len(errors)} diagnostics)")
    shutil.copy2(MOD_DIR / "LivingLosSantos.ini", args.out / "LivingLosSantos.ini")
    log(f"wrote {mod_out}")

    # --- 5) the mod: test build (.NET Core, shims) for settings smoke test --
    test_mod_out = work / "test-build" / "LivingLosSantos.dll"
    log(f"compiling LivingLosSantos.dll (test build, .NET Core) from {len(mod_sources)} sources")
    errors = compiler.compile(
        "LivingLosSantos", mod_sources,
        test_refs + [ref_shvdn_360], test_mod_out,
        allow_unsafe=False, csharp8=False, defines=("TRACE",),
    )
    if errors:
        print("\n".join(errors), file=sys.stderr)
        raise SystemExit(f"LivingLosSantos test build failed to compile ({len(errors)} diagnostics)")

    # --- verification ---------------------------------------------------------
    if not args.skip_verify:
        log("checking assembly reference hygiene (must be net48-loadable)")
        check_reference_hygiene(mod_out, work, dotnet_root, runtime_config)

        log("running settings verification (shipped INI + hostile INI)")
        env = dict(os.environ)
        result = subprocess.run(
            [sys.executable, str(REPO_ROOT / "tools" / "verify_settings.py"),
             "--work", str(work), "--dist", str(args.out),
             "--mod-dll", str(test_mod_out),
             "--shvdn-dll", str(ref_shvdn_360)],
            capture_output=True, text=True, timeout=300, env=env,
        )
        sys.stdout.write(result.stdout)
        if result.returncode != 0:
            sys.stderr.write(result.stderr)
            raise SystemExit("Settings verification failed")

    manifest = {
        "assembly": "LivingLosSantos.dll",
        "version": "1.1.0.0",
        "sha256": sha256_file(mod_out),
        "compiled_against": ".NET Framework 4.8 reference assemblies (mono/reference-assemblies, pinned) + SHVDN v3.6.0 API reference (self-built, assembly version 3.6.0.0)",
        "assembly_references": ".NET Framework 4.8 compatible (verified by tools/build.py hygiene check)",
        "note": "Compiled with Roslyn via tools/build.py. NOT tested in-game by the author of this build. Requires ScriptHookVDotNet v3.7.0-nightly.206 or newer at runtime (official v3.6.0 crashes on GTA V >= 1.0.3258.0); SHVDN's resolver binds the requested 3.6.0.0 API reference to the installed v3 API module.",
    }
    (args.out / "build-manifest.json").write_text(json.dumps(manifest, indent=2), encoding="utf-8")

    log("DONE. dist/ contains LivingLosSantos.dll, LivingLosSantos.ini and build-manifest.json")
    log("NOTE: compiling OK does not guarantee the mod works in-game. See README.md.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
