"""Build isJuzu in Release and package it as dist/JuzuTracker-<version>.zip.

Extra arguments are passed to dotnet build, for example -p:Sts2DataPath=/path/to/data.
"""

import json
from pathlib import Path
import subprocess
import sys
import tempfile
import zipfile

ROOT = Path(__file__).resolve().parent.parent
PROJECT = ROOT / "JuzuTracker"


def main():
    version = json.loads((PROJECT / "JuzuTracker.json").read_text())["version"]
    archive = ROOT / "dist" / f"JuzuTracker-{version}.zip"
    with tempfile.TemporaryDirectory(prefix="juzu-package-") as temp:
        build = Path(temp)
        subprocess.run(["dotnet", "build", PROJECT / "JuzuTracker.csproj", "-c", "Release", "-o", build, *sys.argv[1:]],
                       check=True)
        archive.parent.mkdir(exist_ok=True)
        with zipfile.ZipFile(archive, "w", zipfile.ZIP_DEFLATED) as zip_file:
            for name in ("JuzuTracker.dll", "JuzuTracker.json"):
                zip_file.write(build / name, f"JuzuTracker/{name}")
    print(archive.relative_to(ROOT))


if __name__ == "__main__":
    main()
