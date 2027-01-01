"""Build CarrierPrism Cross archives locally. Never uploads or installs a build.

python -I -B build.py                            # current OS and architecture
python -I -B build.py win-arm64 linux-x64         # explicit targets
python -I -B build.py --all --out dist            # all six desktop targets

Use Python 3.10+ and the .NET SDK selected by global.json. Restore may access
NuGet. Each invocation writes a new timestamped directory under --out. Its
SHA256SUMS.txt is written only if all requested targets have been verified.
"""
import argparse
import datetime
import hashlib
import json
import os
from pathlib import Path
import platform
import shutil
import subprocess
import sys
import tempfile


ROOT = Path(__file__).resolve().parent
PROJECT = "app/CarrierPrism.csproj"
LOCK = ROOT / "app/packages.lock.json"
SCRIPTS = {"win": "windows", "linux": "linux", "osx": "macos"}
TARGETS = tuple(f"{os_name}-{cpu}" for os_name in SCRIPTS for cpu in ("x64", "arm64"))


def host_rid():
    system = platform.system()
    machine = platform.machine()
    if system == "Windows":
        machine = os.environ.get("PROCESSOR_ARCHITEW6432") or machine
    family = {"Windows": "win", "Linux": "linux", "Darwin": "osx"}.get(system)
    arch = {"x86_64": "x64", "amd64": "x64", "x64": "x64",
            "arm64": "arm64", "aarch64": "arm64"}.get(machine.lower())
    if not family or not arch:
        raise ValueError(f"Unknown host {system} {machine}. Specify a target explicitly.")
    return family + "-" + arch


def options(argv):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("targets", nargs="*", metavar="RID", help=", ".join(TARGETS))
    parser.add_argument("--all", action="store_true", help="Build all six targets in sequence")
    parser.add_argument("--out", type=Path, default=ROOT / "dist", help="Parent of the new output folder")
    args = parser.parse_args(argv)
    if args.all and args.targets:
        parser.error("Use --all or explicit targets, not both.")
    if any(t not in TARGETS for t in args.targets):
        parser.error("Supported targets: " + ", ".join(TARGETS))
    if len(args.targets) != len(set(args.targets)):
        parser.error("Duplicate target")
    selected = TARGETS if args.all else tuple(args.targets) or (host_rid(),)
    out = args.out.resolve()
    if any(out.is_relative_to(ROOT / p) for p in ("app", "packaging", "Notices")):
        parser.error("Choose an output outside app, packaging and Notices.")
    return selected, out


def sha(path):
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for data in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(data)
    return digest.hexdigest()


def run(*args, report=False):
    cmd = [str(x) for x in args]
    print("+", *cmd, flush=True)
    env = dict(os.environ, DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1")
    proc = subprocess.run(cmd, check=True, cwd=ROOT, env=env,
                          stdout=subprocess.PIPE if report else None)
    if report:
        return json.loads(proc.stdout)


def restore(dotnet):
    locked = LOCK.read_bytes()
    run(dotnet, "restore", PROJECT, "--locked-mode", "--configfile", "NuGet.Config")
    if LOCK.read_bytes() != locked:
        raise ValueError("Restore changed packages.lock.json")
    assets = json.loads((ROOT / "app/obj/project.assets.json").read_bytes())
    packages = Path(assets["project"]["restore"]["packagesPath"])
    if not packages.is_absolute() or not packages.is_dir():
        raise ValueError("NuGet did not report a valid package directory")
    run(sys.executable, "-I", "-B", "packaging/notices.py", "--packages", packages)


def build_one(dotnet, rid, folder):
    script = "packaging/" + SCRIPTS[rid.split("-")[0]] + ".py"
    suffix = ".tar.gz" if rid.startswith("linux-") else ".zip"
    archive = folder / ("CarrierPrism-Cross-8.14.1-" + rid + suffix)
    with tempfile.TemporaryDirectory(prefix="publish-" + rid + "-", dir=folder) as temp:
        run(dotnet, "publish", PROJECT, "--self-contained", "true", "-c", "Release",
            "-r", rid, "--no-restore", "-o", temp)
        report = run(sys.executable, "-I", "-B", script, rid, temp, folder, report=True)
    if (report.get("archive") != archive.name or archive.is_symlink() or
            not archive.is_file() or report.get("sha256") != sha(archive)):
        raise ValueError(f"Package verification failed for {rid}")
    print(f"Verified {archive.name}  {report['sha256']}", flush=True)
    return report["sha256"] + "  " + archive.name + "\n"


def main(argv):
    selected, out = options(argv)
    dotnet = shutil.which("dotnet")
    if not dotnet:
        raise FileNotFoundError("Install the .NET SDK specified by global.json.")
    restore(dotnet)
    out.mkdir(parents=True, exist_ok=True)
    stamp = datetime.datetime.now(datetime.timezone.utc).strftime("%Y%m%d-%H%M%SZ-")
    folder = Path(tempfile.mkdtemp(prefix=stamp, dir=out))
    print("Output:", folder, flush=True)
    sums = [build_one(dotnet, rid, folder) for rid in selected]
    with (folder / "SHA256SUMS.txt").open("x", encoding="ascii", newline="\n") as f:
        f.writelines(sums)
    print("Completed:", folder, flush=True)


if __name__ == "__main__":
    try:
        main(sys.argv[1:])
    except (OSError, ValueError, KeyError, subprocess.CalledProcessError) as error:
        sys.exit(f"Build failed: {error}")
