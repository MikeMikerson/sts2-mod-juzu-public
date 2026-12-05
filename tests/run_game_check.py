"""Exercise isJuzu during map travel and a fresh-process Continue on macOS."""

import argparse
import json
import os
from pathlib import Path
import secrets
import shutil
import subprocess
import tempfile

TESTS = Path(__file__).resolve().parent
SUPPORT = Path.home() / "Library/Application Support"
GAME = SUPPORT / "Steam/steamapps/common/Slay the Spire 2/SlayTheSpire2.app"


def play(binary, profile, output, resume, windowed):
    phase = "resume" if resume else "visits"
    args = [binary, "--force-steam=off", f"--clientId={profile.name}",
            "--windowed" if windowed else "--headless", "--resolution", "1280x720",
            "--max-fps", "30", "--log-file", output / f"{phase}-game.log"]
    env = dict(os.environ, JUZU_CHECK_OUTPUT=str(output), DOTNET_PROCESSOR_COUNT="2",
               JUZU_CHECK_RESUME=str(int(resume)))
    with (output / f"{phase}-console.log").open("w") as log:
        with subprocess.Popen(args, cwd=binary.parents[3], stdout=log, stderr=subprocess.STDOUT, env=env) as game:
            print(f"{phase}: PID {game.pid}", flush=True)
            try:
                code = game.wait(timeout=110)
            finally:
                if game.poll() is None:
                    game.kill()
                game.wait()
    failure = output / "failure.txt"
    if failure.exists():
        raise RuntimeError(failure.read_text())
    if code or not (output / f"{phase}.txt").exists():
        raise RuntimeError(f"{phase} failed (exit {code}), see {log.name}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path, help="New directory for game logs and results")
    parser.add_argument("--windowed", action="store_true", help="Capture the flash in the rendered viewport")
    parser.add_argument("--game", type=Path, default=GAME,
                        help="SlayTheSpire2.app to play on, such as another branch (default: the Steam install)")
    args = parser.parse_args()
    output = args.output.resolve()
    output.mkdir(parents=True, exist_ok=False)
    # isJuzu is built against the Steam install, as a release is, so one DLL is checked on
    # every branch. The check mod drives the game's own API and is built against the game it plays.
    data = {"JuzuTracker": GAME, "GameCheck": args.game.resolve()}
    release = json.loads((args.game / "Contents/Resources/release_info.json").read_text())
    before_0114 = tuple(int(part) for part in release["version"].lstrip("v").split(".")[:2]) < (0, 114)
    settings = dict(schema_version=8, language="eng", seen_ea_disclaimer=True, skip_intro_logo=True,
                    fullscreen=False, volume_master=0, fps_limit=30, mod_settings=dict(mods_enabled=True, mod_list=[]))
    with tempfile.TemporaryDirectory(prefix="juzu-check-") as temp:
        work = Path(temp)
        clone = work / GAME.name
        subprocess.run(["cp", "-cR", args.game.resolve(), clone], check=True)
        binary = clone / "Contents/MacOS/Slay the Spire 2"
        mods = binary.parent / "mods"
        if mods.exists():
            mods.rename(work / "existing-mods")
        for name, project in (("JuzuTracker", TESTS.parent / "JuzuTracker"), ("GameCheck", TESTS)):
            build = work / name
            subprocess.run(["dotnet", "build", project / f"{name}.csproj", "-c", "Release", "-m:1",
                            f"-p:Sts2DataPath={data[name] / 'Contents/Resources/data_sts2_macos_arm64'}",
                            f"-p:GameBefore0114={str(before_0114).lower()}", "-o", build],
                           env=dict(os.environ, DOTNET_PROCESSOR_COUNT="2"), check=True)
            target = mods / name
            target.mkdir(parents=True)
            shutil.copy(build / f"{name}.dll", target)
            shutil.copy(project / f"{name}.json", target)
        profile = SUPPORT / "SlayTheSpire2/default" / str(20_000_000 + secrets.randbelow(10_000_000))
        profile.mkdir(parents=True, exist_ok=False)
        try:
            (profile / "settings.save").write_text(json.dumps(settings))
            play(binary, profile, output, resume=False, windowed=args.windowed)
            play(binary, profile, output, resume=True, windowed=False)
        finally:
            shutil.rmtree(profile)
    print((output / "visits.txt").read_text() + (output / "resume.txt").read_text())


if __name__ == "__main__":
    main()
