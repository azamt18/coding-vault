"""build the one-click program: build/dist/parallelmuhit-kb (macOS, linux) or parallelmuhit-kb.exe (windows).

what it does:
  1. builds the graph ui (ui/dist)
  2. copies the graph json and the essay answers (extract/) into build/stage/data
  3. packages launcher.py with PyInstaller, bundling both

PyInstaller builds for the system it runs on, so run this on windows to get the .exe.

usage (from this folder, after `cd ui && npm install`):
  python3 -m pip install pyinstaller pyyaml pydantic beautifulsoup4 markdownify httpx
  python3 build.py
"""

import os
import shutil
import subprocess
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
UI = HERE / "ui"
EXTRACT = HERE / "extract"
BUILD = HERE / "build"
STAGE = BUILD / "stage"
NAME = "parallelmuhit-kb"


def run(cmd, cwd=None):
    print("+", " ".join(cmd), flush=True)
    subprocess.run(cmd, cwd=cwd, check=True, shell=(os.name == "nt" and cmd[0] == "npm"))


def main() -> None:
    graph = EXTRACT / "graph_grouped.json"
    sonnet = EXTRACT / "sonnet"
    if not graph.is_file() or not sonnet.is_dir():
        raise SystemExit(f"missing {graph} or {sonnet}. run the pipeline first (see README).")
    if not (UI / "node_modules").is_dir():
        raise SystemExit("ui/node_modules is missing. run `npm install` in ui/ first.")

    run(["npm", "run", "build"], cwd=UI)

    shutil.rmtree(STAGE, ignore_errors=True)
    (STAGE / "data").mkdir(parents=True)
    shutil.copy2(graph, STAGE / "data" / graph.name)
    shutil.copytree(sonnet, STAGE / "data" / "sonnet")
    shutil.copytree(UI / "dist", STAGE / "ui_dist")

    sep = os.pathsep  # --add-data uses ";" on windows and ":" elsewhere
    run([
        sys.executable, "-m", "PyInstaller", "--noconfirm", "--onefile", "--console",
        "--name", NAME,
        "--distpath", str(BUILD / "dist"),
        "--workpath", str(BUILD / "work"),
        "--specpath", str(BUILD),
        "--add-data", f"{STAGE / 'data'}{sep}data",
        "--add-data", f"{STAGE / 'ui_dist'}{sep}ui_dist",
        "--collect-submodules", "yaml",
        str(HERE / "launcher.py"),
    ], cwd=HERE)

    exe = BUILD / "dist" / (NAME + (".exe" if os.name == "nt" else ""))
    print(f"\nbuilt: {exe}")
    print("double-click it to start. the browser opens on its own.")


if __name__ == "__main__":
    main()
