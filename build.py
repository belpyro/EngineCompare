#!/usr/bin/env python3
"""Build Engine Compare against an existing KSP installation and run its tests."""
import argparse
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

ROOT = Path(__file__).resolve().parent
ASSEMBLIES = (
    "Assembly-CSharp",
    "UnityEngine",
    "UnityEngine.CoreModule",
    "UnityEngine.IMGUIModule",
    "UnityEngine.InputLegacyModule",
    "UnityEngine.TextRenderingModule",
    "UnityEngine.UI",
    "UnityEngine.AnimationModule",
)


def build(ksp_root):
    candidates = (
        ksp_root / "KSP_x64_Data/Managed",
        ksp_root / "KSP_Data/Managed",
        ksp_root / "KSP.app/Contents/Resources/Data/Managed",
    )
    managed = next((path for path in candidates if (path / "Assembly-CSharp.dll").is_file()), None)
    if managed is None:
        raise SystemExit("Assembly-CSharp.dll not found in the supplied KSP installation.")

    compiler = shutil.which("mcs")
    mono = shutil.which("mono")
    if not compiler or not mono:
        raise SystemExit("Install Mono with mcs and the .NET Framework 4.8 API assemblies.")
    flags = [compiler, "-sdk:4.8", "-langversion:7.2", "-warnaserror", "-optimize+"]
    with tempfile.TemporaryDirectory(prefix="engine-compare-") as scratch:
        scratch = Path(scratch)
        plugin = scratch / "EngineCompare.dll"
        references = [f"-r:{managed / (name + '.dll')}" for name in ASSEMBLIES]
        subprocess.run([*flags, "-target:library", f"-out:{plugin}", *references,
                        *sorted((ROOT / "src").glob("*.cs"))], check=True)

        tests = scratch / "EngineCompareTests.exe"
        subprocess.run([*flags, f"-out:{tests}", ROOT / "src/Comparison.cs",
                        ROOT / "tests/ComparisonTests.cs"], check=True)
        rf_dir = ksp_root / "GameData/RealFuels/Plugins"
        solver_dir = ksp_root / "GameData/SolverEngines/Plugins"
        # Unity's bundled mscorlib is specific to the game's Mono. Only expose
        # the game API assemblies to the test runner's system Mono.
        dependencies = [managed / (name + ".dll") for name in ASSEMBLIES]
        dependencies.extend(solver_dir.glob("*.dll"))
        for dependency in dependencies:
            (scratch / dependency.name).symlink_to(dependency)
        env = dict(os.environ, MONO_PATH=str(scratch))
        subprocess.run([mono, tests, plugin, rf_dir / "RealFuels.dll"], check=True, env=env)

        output = ROOT / "dist/GameData/EngineCompare"
        plugins = output / "Plugins"
        plugins.mkdir(parents=True, exist_ok=True)
        shutil.copy2(plugin, plugins / plugin.name)
        shutil.copy2(ROOT / "GameData/EngineCompare/EngineCompare.cfg", output)
    print(output)
    subprocess.run([sys.executable, ROOT / "scripts/package.py"], check=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--ksp-root", type=Path, required=True)
    build(parser.parse_args().ksp_root.resolve())
