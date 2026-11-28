#!/usr/bin/env python3
"""
Settings pipeline verification for Living Los Santos.

Runs the real ModSettings loader (reflection) inside .NET Core against two
INI files:

  1. the shipped LivingLosSantos.ini            — must load with ZERO warnings
  2. a hostile INI (out-of-range / garbage)     — must clamp + warn, never crash

Requires tools/build.py to have run once (uses .build/dotnet-runtime).

Usage:
  python3 tools/verify_settings.py [--work .build] [--dist dist]
"""

from __future__ import annotations

import argparse
import os
import shutil
import subprocess
import sys
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parent.parent

HOSTILE_INI = """; hostile INI: every value intentionally broken/out-of-range
[General]
Enabled = yes
Debug = definitely-not-a-bool
ToggleKey = NotARealKey
DebugKey = F9
PauseDuringMissions = 0
DensityEnabled = true

[Density]
VehicleDensity = 99
RandomVehicleDensity = -1
ParkedVehicleDensity = 1.5
PedDensity = banana

[PedLife]
Enable = true
WantedFear = potato
WantedFearRadius = 9999
WantedFearMinLevel = -3
WantedFearChance = 7
NearMiss = definitely-not-a-bool
NearMissSpeed = banana
NearMissRadius = 99
GawkerChance = 99
GawkerRadius = -10

[PedReactions]
Enable = true
Radius = 3
ScanIntervalMs = 10
ReactionChance = banana
MaxReactionsPerScan = 1000
CopsCallChance = 5
AmbientIntervalMs = 1
MaxAmbientPerScan = 999

[Traffic]
Enable = true
Radius = 9999
ScanIntervalMs = 1
Aggressiveness = 100
AggressiveChance = 2
DriverCooldownMs = 1

[RandomEvents]
Enable = true
EventFrequencyMinutes = 1000
MaxConcurrentEvents = 99
SpawnDistanceMin = 120
SpawnDistanceMax = 30
EventDurationSeconds = 9999
ChanceArguments = 0
ChanceMinorAccidents = 0
ChanceBreakdowns = 0
ChanceInjured = 0
ChanceConflicts = 0
ChanceMusician = 7
ChanceDogWalk = 9
ChanceCornerDeal = 8

[Limits]
MaxSpawnedPeds = -5
MaxSpawnedVehicles = 999

[Districts]
Enable = potato
"""

PROBE_TEMPLATE = r"""
import os, sys
from System import Enum
from System.Reflection import Assembly

work = {verify_dir!r}
clr_dir = {dotnet_root!r}

# Load dependencies, then the mod assembly under a fixed file name.
for name in ["LivingLosSantos.dll", "ScriptHookVDotNet3.dll"]:
    asm = Assembly.LoadFrom(os.path.join(work, name))

mod = Assembly.LoadFrom(os.path.join(work, "LivingLosSantos.dll"))
msettings = mod.GetType("LivingLosSantos.ModSettings")
assert msettings is not None, "ModSettings type not found"
load = msettings.GetMethod("Load")
assert load is not None, "ModSettings.Load not found"
settings = load.Invoke(None, None)
assert settings is not None

def dump(s):
    props = {}
    for p in s.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance):
        props[p.Name] = p.GetValue(s)
    return props

from System.Reflection import BindingFlags
props = dump(settings)
for key in sorted(props):
    print("PROP", key, "=", props[key])
warnings = props.get("Warnings")
print("WARNINGS", len(warnings))
for w in warnings:
    print("WARN", w)
"""


def prepare_dir(verify_dir: Path, work_dir: Path, dist_dir: Path,
                mod_dll: Path | None, shvdn_dll: Path | None) -> None:
    shutil.rmtree(verify_dir, ignore_errors=True)
    verify_dir.mkdir(parents=True)
    mod_dll = mod_dll or dist_dir / "LivingLosSantos.dll"
    shvdn_dll = shvdn_dll or work_dir / "ref" / "ScriptHookVDotNet3.dll"
    shutil.copy2(mod_dll, verify_dir / "LivingLosSantos.dll")
    shutil.copy2(shvdn_dll, verify_dir / "ScriptHookVDotNet3.dll")
    # compile-time shims are needed at load time too, so the runtime can resolve
    # System.Windows.Forms/System.Drawing (Keys, Color...) referenced by the mod
    for shim in ("System.Drawing.dll", "System.Windows.Forms.dll", "System.CodeDom.dll"):
        shutil.copy2(work_dir / "ref" / shim, verify_dir / shim)


def run_probe(verify_dir: Path, runtime_config: Path, dotnet_root: Path) -> str:
    probe = (PROBE_TEMPLATE
             .replace("{verify_dir!r}", repr(str(verify_dir)))
             .replace("{dotnet_root!r}", repr(str(dotnet_root))))
    env = dict(os.environ)
    result = subprocess.run([sys.executable, "-c",
                             "import os\nos.environ['DOTNET_SYSTEM_GLOBALIZATION_INVARIANT']='1'\n"
                             "from clr_loader import get_coreclr\nimport pythonnet\n"
                             f"rt = get_coreclr(runtime_config={str(runtime_config)!r}, dotnet_root={str(dotnet_root)!r})\n"
                             "pythonnet.set_runtime(rt)\nimport clr\n" + probe],
                            capture_output=True, text=True, timeout=180, env=env)
    if result.returncode != 0:
        print(result.stdout)
        print(result.stderr, file=sys.stderr)
        raise SystemExit("settings probe crashed")
    return result.stdout


def parse_props(output: str) -> tuple[dict, int, list[str]]:
    props: dict[str, str] = {}
    warnings: list[str] = []
    saw_warnings = None
    for line in output.splitlines():
        if line.startswith("PROP "):
            rest = line[5:]
            key, _, value = rest.partition(" = ")
            props[key] = value
        elif line.startswith("WARNINGS "):
            saw_warnings = int(line.split()[1])
        elif line.startswith("WARN "):
            warnings.append(line[5:])
    return props, (saw_warnings if saw_warnings is not None else len(warnings)), warnings


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--work", type=Path, default=REPO_ROOT / ".build")
    parser.add_argument("--dist", type=Path, default=REPO_ROOT / "dist")
    parser.add_argument("--mod-dll", type=Path, default=None,
                        help="override the LivingLosSantos.dll to test (defaults to dist/LivingLosSantos.dll)")
    parser.add_argument("--shvdn-dll", type=Path, default=None,
                        help="override the reference ScriptHookVDotNet3.dll (defaults to work/ref/ScriptHookVDotNet3.dll)")
    parser.add_argument("--keep", action="store_true", help="keep temp verify dirs")
    args = parser.parse_args()

    work = args.work
    dotnet_root = work / "dotnet-runtime"
    runtime_config = work / "runtimeconfig.json"
    if not dotnet_root.is_dir() or not runtime_config.is_file():
        raise SystemExit(f"{work} missing; run tools/build.py first")

    # --- scenario 1: shipped INI must load cleanly --------------------------
    scenario = work / "settings-verify-shipped"
    prepare_dir(scenario, work, args.dist, args.mod_dll, args.shvdn_dll)
    shutil.copy2(REPO_ROOT / "LivingLosSantos" / "LivingLosSantos.ini", scenario / "LivingLosSantos.ini")
    output = run_probe(scenario, runtime_config, dotnet_root)
    props, warn_count, warnings = parse_props(output)
    print(output)
    if warn_count != 0:
        print(f"FAILED: shipped INI produced {warn_count} warning(s)", file=sys.stderr)
        return 1
    print("PASS: shipped LivingLosSantos.ini loads with zero warnings")

    # --- scenario 2: hostile INI must clamp, never crash --------------------
    scenario = work / "settings-verify-hostile"
    prepare_dir(scenario, work, args.dist, args.mod_dll, args.shvdn_dll)
    (scenario / "LivingLosSantos.ini").write_text(HOSTILE_INI, encoding="utf-8")
    output = run_probe(scenario, runtime_config, dotnet_root)
    props, warn_count, warnings = parse_props(output)
    print(output)

    checks = [
        ("VehicleDensity", "2"),           # clamped from 99
        ("RandomVehicleDensity", "0"),     # clamped from -1
        ("PedDensity", "1"),               # unparsable -> fallback 1.0
        ("ReactionChance", "1"),           # unparsable -> fallback 1.0
        ("MaxReactionsPerScan", "24"),     # clamped from 1000
        ("Aggressiveness", "3"),           # clamped from 100
        ("AggressiveChance", "0.8"),       # clamped from 2
        ("MaxSpawnedPeds", "0"),           # clamped from -5
        ("MaxSpawnedVehicles", "16"),      # clamped from 999
        ("EventFrequencyMinutes", "60"),   # clamped from 1000
        ("ToggleKey", "F8"),               # unparsable -> fallback F8
        ("SpawnDistanceMin", "30"),        # swapped
        ("SpawnDistanceMax", "120"),       # swapped
        ("Enabled", "True"),               # 'yes' parses as bool
        ("Debug", "False"),                # garbage -> fallback false
        ("DistrictsEnabled", "True"),      # 'potato' -> fallback true
    ]
    failed = []

    def _as_float(text):
        try:
            return float(text.replace(",", "."))
        except ValueError:
            return None

    for key, expected in checks:
        actual = props.get(key, "<missing>")
        exp_num, act_num = _as_float(expected), _as_float(actual)
        if exp_num is not None and act_num is not None:
            if abs(exp_num - act_num) > 1e-6:
                failed.append((key, expected, actual))
        elif actual.strip().lower() != expected.strip().lower():
            failed.append((key, expected, actual))
    if failed:
        for key, expected, actual in failed:
            print(f"FAILED: {key}: expected {expected}, got {actual}", file=sys.stderr)
        return 1
    if warn_count < 8:
        print(f"FAILED: expected several warnings, got {warn_count}", file=sys.stderr)
        return 1
    print("PASS: hostile INI clamped correctly and reported warnings")
    return 0


if __name__ == "__main__":
    sys.exit(main())
