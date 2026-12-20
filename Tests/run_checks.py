"""Run the release plugin and native game callbacks in a disposable Windows player."""
from pathlib import Path
import shutil
import subprocess
import tempfile

project = Path(__file__).resolve().parents[1]
root = project.parents[1]
isolation = project.parent / "QuitToMainMenu/Tests/Isolation"
release = Path("bin/Release/netstandard2.1")

for build in (isolation / "Isolation.csproj", project / "Tests/Checks.csproj"):
    subprocess.run(["dotnet", "build", str(build), "-c", "Release", "--nologo", "-m:1",
                    "-p:UseSharedCompilation=false", "-p:NuGetAudit=false"], check=True)

artifacts = root / "artifacts"
artifacts.mkdir(exist_ok=True)
with tempfile.TemporaryDirectory(prefix="RoutineLightingQA-", dir=artifacts) as folder:
    game = Path(folder)
    for name in ("Silverpine.exe", "UnityPlayer.dll", "winhttp.dll", "doorstop_config.ini"):
        shutil.copy2(root / name, game)
    for name in ("MonoBleedingEdge", "BepInEx/core", "Silverpine_Data/Managed",
                 "Silverpine_Data/Plugins", "Silverpine_Data/Resources"):
        shutil.copytree(root / name, game / name)
    for path in (root / "Silverpine_Data").iterdir():
        if path.is_file():
            shutil.copy2(path, game / "Silverpine_Data")
    (game / "quit-to-menu-test.instance").touch()
    patchers = game / "BepInEx/patchers"
    patchers.mkdir()
    shutil.copy2(isolation / release / "QuitToMenuTestIsolation.dll", patchers)
    plugins = game / "BepInEx/plugins"
    plugins.mkdir()
    shutil.copy2(project / release / "NPCRoutineLightingFix.dll", plugins)
    shutil.copy2(project / "Tests" / release / "NPCRoutineLightingFix.Checks.dll", plugins)
    try:
        result = subprocess.run([str(game / "Silverpine.exe"), "-batchmode", "-nographics",
                                 "-logFile", "unity.log"], cwd=game, timeout=60,
                                creationflags=subprocess.CREATE_NO_WINDOW)
        report = (game / "checks.log").read_text(encoding="utf-8-sig")
        print(report)
        if result.returncode or not report.strip().endswith("PASS"):
            raise RuntimeError("NPC routine lighting checks failed")
    except Exception:
        for name in ("BepInEx/LogOutput.log", "unity.log"):
            if (game / name).exists():
                print((game / name).read_text(encoding="utf-8-sig", errors="replace")[-4500:])
        raise
