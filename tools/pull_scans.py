"""Copy scan recordings (.tirec) from the headset to work/scans, for TwinInspector > Scan replay in the Editor.

usage: python -I tools/pull_scans.py [--list] [--latest] [--delete] [--adb PATH] [--serial ID]

Recordings are made on the headset under 03 Annotate > Auto compare > Recording, and stored in
/sdcard/Android/data/<app>/files/scans. Files already in work/scans with the same size are skipped.
--delete removes each recording from the headset after it was copied and its size checked.
"""
import argparse
import glob
import re
import shutil
import subprocess
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
DEST = ROOT / "work" / "scans"
SAFE = re.compile(r"^[A-Za-z0-9_.-]+\.tirec$")


def find_adb():
    found = shutil.which("adb")
    if found:
        return found
    hub = sorted(glob.glob("/Applications/Unity/Hub/Editor/*/PlaybackEngines/AndroidPlayer/SDK/platform-tools/adb"))
    return hub[-1] if hub else "adb"


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--list", action="store_true", help="only list the recordings on the headset")
    parser.add_argument("--latest", action="store_true", help="copy only the newest recording")
    parser.add_argument("--delete", action="store_true", help="delete from the headset after a verified copy")
    parser.add_argument("--adb", default=None)
    parser.add_argument("--serial", default="")
    parser.add_argument("--app", default="com.mrtwin.inspector")
    args = parser.parse_args()
    if not re.match(r"^[A-Za-z0-9_.]+$", args.app):
        raise SystemExit("Unsafe app id")
    adb = [args.adb or find_adb()] + (["-s", args.serial] if args.serial else [])
    source = f"/sdcard/Android/data/{args.app}/files/scans"

    def run(*command):
        result = subprocess.run(adb + list(command), capture_output=True, text=True)
        if result.returncode != 0:
            raise SystemExit(f"adb {' '.join(command)} failed: {result.stderr.strip() or result.stdout.strip()}")
        return result.stdout

    # "ls -l" prints: permissions links owner group size date time name
    listing = run("shell", f"ls -l {source} 2>/dev/null || true")
    files = []
    for line in listing.splitlines():
        parts = line.split()
        if len(parts) >= 8 and SAFE.match(parts[-1]) and parts[4].isdigit():
            files.append((parts[-1], int(parts[4])))
    files.sort()
    if not files:
        print(f"No recordings in {source}")
        return
    if args.latest:
        files = [max(files, key=lambda f: re.sub(r"^.*-(\d{8}-\d{6})\.tirec$", r"\1", f[0]))]
    for name, size in files:
        print(f"{name}  {size / 1048576:.1f} MB")
    if args.list:
        return
    DEST.mkdir(parents=True, exist_ok=True)
    for name, size in files:
        target = DEST / name
        if target.exists() and target.stat().st_size == size:
            print(f"have  {name}")
        else:
            run("pull", f"{source}/{name}", str(target))
            if target.stat().st_size != size:
                raise SystemExit(f"Size mismatch after copying {name}; the headset copy was kept")
            print(f"copied {name} -> {target.relative_to(ROOT)}")
        if args.delete:
            run("shell", "rm", f"{source}/{name}")
            print(f"deleted {name} from the headset")


if __name__ == "__main__":
    main()
