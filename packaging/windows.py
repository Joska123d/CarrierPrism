"""Verify and package a clean CarrierPrism .NET 10 Windows publish directory.

python -I -B windows.py {win-x64,win-arm64} PUBLISH_DIR OUT_DIR
No compiler, network access, DLL loading or external commands.
"""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import stat
import struct
import sys
import tempfile
import zipfile

sys.path.insert(0, str(Path(__file__).resolve().parent))
from notices import read_notices


MACHINES = {"win-x64": 0x8664, "win-arm64": 0xAA64}
APP = "CarrierPrismCross"
HOST, MAIN = APP + ".exe", APP + ".dll"
CONFIG, DEPS = APP + ".runtimeconfig.json", APP + ".deps.json"
NATIVE = {HOST, "hostfxr.dll", "hostpolicy.dll", "coreclr.dll", "clrjit.dll",
          "av_libglesv2.dll", "libHarfBuzzSharp.dll", "libSkiaSharp.dll"}
MANAGED = {MAIN, "System.Private.CoreLib.dll", "Avalonia.Desktop.dll", "Avalonia.Win32.dll"}
SYMBOLS = {APP + ".pdb", "libHarfBuzzSharp.pdb", "libSkiaSharp.pdb"}
README = "README-Windows.md"


def require(condition, reason):
    if not condition:
        raise ValueError(reason)


def inspect_pe(data, rid):
    """Return native / managed / AnyCPU. Inspect CLR flags even for PE32 images."""
    def unpack(fmt, start):
        require(0 <= start <= len(data) - struct.calcsize("<" + fmt), "truncated PE")
        return struct.unpack_from("<" + fmt, data, start)

    require(data[:2] == b"MZ", "missing DOS header")
    pe, = unpack("I", 0x3C)
    require(pe >= 64 and data[pe:pe+4] == b"PE\0\0", "invalid PE signature")
    machine, count, size, flags = unpack("HH12xHH", pe + 4)
    require(0 < count <= 96 and flags & 2, "invalid executable image")
    opt = pe + 24
    magic, = unpack("H", opt)
    require((machine == 0x14C and magic == 0x10B) or
            (machine == MACHINES[rid] and magic == 0x20B),
            f"machine 0x{machine:04x}, PE magic 0x{magic:04x}, expected {rid} or AnyCPU")
    directories = 96 if magic == 0x10B else 112
    total, = unpack("I", opt + directories - 4)
    sections = opt + size
    require(directories + total * 8 <= size and sections + count * 40 <= len(data),
            "truncated PE directories or section table")
    offsets = []
    for index in range(count):
        rva, raw_size, ptr = unpack("III", sections + 40 * index + 12)
        if raw_size:
            require(ptr >= sections + count * 40 and ptr + raw_size <= len(data), "invalid section extent")
            offsets.append((rva, raw_size, ptr))

    def resolve(address, length):
        hits = [ptr + address - base for base, extent, ptr in offsets
                if 0 < length and base <= address and address + length <= base + extent]
        require(len(hits) == 1, "invalid or ambiguous CLR directory")
        return hits[0]

    require(offsets, "empty PE image")
    # IMAGE_DIRECTORY_ENTRY_COM_DESCRIPTOR is data directory 14.
    clr = unpack("II", opt + directories + 14 * 8) if total > 14 else (0, 0)
    if clr == (0, 0):
        require(machine == MACHINES[rid], "32-bit native image")
        return "native"
    start = resolve(*clr)
    header_size, meta, meta_size, cor_flags = unpack("I4xIII", start)
    require(72 <= header_size <= clr[1], "invalid CLR header size")
    pos = resolve(meta, meta_size)
    require(meta_size >= 16 and data[pos:pos+4] == b"BSJB", "invalid CLR metadata")
    native = unpack("II", start + 64)
    if native != (0, 0):
        resolve(*native)
    # 32BITREQUIRED and 32BITPREFERRED do not belong in this 64-bit distribution.
    require(not (cor_flags & (2 | 0x20000)), "32-bit CLR flag")
    if machine == 0x14C:
        require((cor_flags & 1) and not (cor_flags & 0x10) and native == (0, 0),
                "I386 image is not IL-only AnyCPU")
        return "AnyCPU"
    return "managed"  # Architecture-specific CLR images, including ReadyToRun.


def check_runtime(payload, rid, kinds):
    """Check .NET's declared target, framework mode and actual runtime assets."""
    missing = (NATIVE | MANAGED | {CONFIG, DEPS}) - payload.keys()
    require(not missing, "missing files: " + ", ".join(sorted(missing)))
    options = json.loads(payload[CONFIG])["runtimeOptions"]
    require(options.get("tfm") == "net10.0" and not any(k in options for k in ("framework", "frameworks")),
            "expected a self-contained net10.0 publish")
    require(any(x["name"] == "Microsoft.NETCore.App" and x["version"].startswith("10.")
                for x in options.get("includedFrameworks", ())), "missing included .NET 10 runtime")
    deps = json.loads(payload[DEPS])
    target = deps["runtimeTarget"]["name"]
    require(target == ".NETCoreApp,Version=v10.0/" + rid, f"{DEPS} has target {target}, expected {rid}")
    expected = set()
    native = set()
    for package in deps["targets"][target].values():
        for section in ("runtime", "native", "resources"):
            for name, info in package.get(section, {}).items():
                filename = name.replace("\\", "/").split("/")[-1]
                if filename.lower().endswith((".exe", ".dll")):
                    locale = info.get("locale") if section == "resources" else None
                    key = (locale + "/" if locale else "") + filename
                    expected.add(key)
                    if section == "native":
                        native.add(key)
    require(MAIN in expected, f"{MAIN} not declared in {DEPS}")
    require(not (expected - payload.keys()), "missing runtime assets: " +
            ", ".join(sorted(expected - payload.keys())))
    extra = payload.keys() - expected - {CONFIG, DEPS, HOST}
    require(not extra, "undeclared files: " + ", ".join(sorted(extra)))
    mismatch = (native | {HOST}) ^ set(kinds["native"])
    require(not mismatch, "native/CLR mismatch in dependency list: " + ", ".join(sorted(mismatch)))


def plain(path):
    info = path.lstat()
    require(not stat.S_ISLNK(info.st_mode) and not getattr(info, "st_file_attributes", 0) & 0x400,
            f"link or reparse point: {path.name}")
    return info


def read_payload(root, rid):
    require(stat.S_ISDIR(plain(root).st_mode), "publish directory required")
    payload, kinds, seen = {}, {"native": [], "managed": [], "AnyCPU": []}, set()
    for path in sorted(root.rglob("*"), key=lambda p: p.as_posix().casefold()):
        rel = path.relative_to(root).as_posix()
        info = plain(path)
        require(rel.casefold() not in seen and not path.name.endswith((" ", ".")) and
                not re.search(r'[<>:"\\|?*\x00-\x1f]', path.name) and
                not re.fullmatch(r"(?i:con|prn|aux|nul|com[0-9¹²³]|lpt[0-9¹²³])",
                                 path.name.split(".", 1)[0].rstrip()), f"ambiguous Windows name: {rel}")
        seen.add(rel.casefold())
        if stat.S_ISDIR(info.st_mode):
            require(path.name.casefold() not in {"data", "tmp", ".git", "obj", "bin", "artifacts"},
                    f"not a clean publish directory: {rel}")
            continue
        require(stat.S_ISREG(info.st_mode), f"not a regular file: {rel}")
        data = path.read_bytes()
        if rel in SYMBOLS and data[:2] != b"MZ":
            continue
        if rel not in (CONFIG, DEPS):
            try:
                kind = inspect_pe(data, rid)
                require(path.suffix.lower() in {".exe", ".dll"}, "unexpected PE extension")
                if rel in NATIVE:
                    require(kind == "native", "expected native host/runtime")
                if rel in MANAGED:
                    require(kind != "native", "expected a managed assembly")
            except ValueError as exc:
                raise ValueError(f"{rel}: {exc}") from exc
            kinds[kind].append(rel)
        payload[rel] = data
    check_runtime(payload, rid, kinds)
    here = Path(__file__).resolve().parent
    for path in (here / README, here.parent / "ORIGINAL-LICENSE"):
        require(stat.S_ISREG(plain(path).st_mode), f"missing {path.name}")
        payload[path.name] = path.read_bytes()
    payload.update(read_notices())
    return payload, kinds


def verify_zip(archive, payload):
    expected = {APP + "/" + key: value for key, value in payload.items()}
    with zipfile.ZipFile(archive) as z:
        require(not z.comment and len(z.infolist()) == len(expected) and set(z.namelist()) == set(expected),
                "unexpected ZIP inventory")
        for entry in z.infolist():
            require(entry.orig_filename == entry.filename and not entry.comment and not entry.extra and
                    not entry.flag_bits & 1 and entry.external_attr == 0x20 and
                    entry.file_size == len(expected[entry.filename]) and
                    z.read(entry) == expected[entry.filename], f"ZIP mismatch: {entry.filename}")


def package(rid, publish, out):
    require(rid in MACHINES, "expected win-x64 or win-arm64")
    source = Path(os.path.abspath(publish))
    dest = Path(os.path.abspath(out))
    require(source.resolve() == source and dest.resolve() == dest, "path contains a link or unresolved parent")
    require(not dest.is_relative_to(source), "output must be outside publish directory")
    payload, kinds = read_payload(source, rid)
    dest.mkdir(parents=True, exist_ok=True)
    archive = dest / f"CarrierPrism-Cross-8.14.1-{rid}.zip"
    if os.path.lexists(archive):
        require(stat.S_ISREG(plain(archive).st_mode), "invalid existing archive")
        verify_zip(archive, payload)  # Only reuse an identical set of verified bytes.
    else:
        with tempfile.TemporaryDirectory(dir=dest, prefix=".package-") as folder:
            temp = Path(folder) / archive.name
            with zipfile.ZipFile(temp, "x") as z:
                for name, data in sorted(payload.items()):
                    entry = zipfile.ZipInfo(APP + "/" + name, (2026, 1, 1, 0, 0, 0))
                    entry.create_system = 0
                    entry.external_attr = 0x20
                    z.writestr(entry, data, compress_type=zipfile.ZIP_DEFLATED, compresslevel=6)
            verify_zip(temp, payload)
            if os.name == "nt":
                temp.rename(archive)
            else:
                os.link(temp, archive)
    with archive.open("rb") as stream:
        digest = hashlib.sha256()
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(block)
    return {"archive": archive.name, "rid": rid, "sha256": digest.hexdigest(), "files": len(payload),
            "bytes": archive.stat().st_size, "checkedPE": sum(map(len, kinds.values())),
            "counts": {k: len(v) for k, v in kinds.items()}, "native": kinds["native"]}


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("rid", choices=MACHINES)
    cli.add_argument("publish")
    cli.add_argument("out")
    args = cli.parse_args()
    try:
        print(json.dumps(package(args.rid, args.publish, args.out), indent=2))
    except (ValueError, KeyError, TypeError, AttributeError, OSError, zipfile.BadZipFile) as exc:
        sys.exit(f"Packaging failed: {exc}")
