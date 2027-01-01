"""Package a conventional self-contained CarrierPrism publish, without running it."""
from __future__ import annotations

import argparse
import hashlib
import json
import os
from pathlib import Path, PurePosixPath
import plistlib
import re
import runpy
import stat
import struct
import tempfile
from zipfile import ZIP_DEFLATED, ZIP_STORED, ZipFile, ZipInfo

HERE = Path(__file__).resolve().parent
BRAND = HERE.parent / "app" / "Assets" / "Brand.png"
BRAND_SHA256 = "96d80a73e7afb05deff48c9b1ce0409fc981916273aab10ccf654a383e3e0311"
APP = "CarrierPrismCross"
BASE = f"{APP}.app/Contents/"
BIN = BASE + "MacOS/"
DEPS = APP + ".deps.json"
CONFIG = APP + ".runtimeconfig.json"
CPU = {"osx-arm64": 0x0100000C, "osx-x64": 0x01000007}
CPU_NAME = {CPU["osx-arm64"]: "arm64", CPU["osx-x64"]: "x86_64"}
REQUIRED = {
    APP, DEPS, CONFIG, APP + ".dll", "System.Private.CoreLib.dll",
    "libcoreclr.dylib", "libhostfxr.dylib", "libhostpolicy.dylib", "libclrjit.dylib",
    "libAvaloniaNative.dylib", "libSkiaSharp.dylib", "libHarfBuzzSharp.dylib",
}
STAMP = (2026, 1, 1, 0, 0, 0)


def require(ok, message):
    if not ok:
        raise ValueError(message)


def thin(data, kind):
    """Check a full 64-bit little-endian Mach-O header and its load commands."""
    require(len(data) >= 32 and data[:4] == b"\xcf\xfa\xed\xfe", "expected a 64-bit Mach-O")
    cpu, subtype, actual, count, size = struct.unpack_from("<5I", data, 4)
    require(cpu in CPU_NAME and actual == kind, "unexpected CPU or Mach-O file type")
    require(0 < count <= size // 8 and 32 + size <= len(data), "invalid load command table")
    pos = 32
    macos = False
    for _ in range(count):
        require(pos + 8 <= 32 + size, "truncated load command")
        cmd, length = struct.unpack_from("<II", data, pos)
        require(length >= 8 and length % 8 == 0 and pos + length <= 32 + size, "invalid load command size")
        if cmd == 0x32:  # LC_BUILD_VERSION
            require(length >= 24 and struct.unpack_from("<I", data, pos + 8)[0] == 1, "target is not macOS")
            macos = True
        elif cmd == 0x24:  # LC_VERSION_MIN_MACOSX
            require(length >= 16, "invalid macOS version command")
            macos = True
        elif cmd in (0x25, 0x2F, 0x30):
            raise ValueError("iOS, tvOS or watchOS binary in macOS publish")
        pos += length
    require(pos == 32 + size and macos, "missing or invalid macOS platform declaration")
    return cpu, subtype


def architectures(data, rid, kind):
    """Match CPU types in both the universal table and actual Mach-O slices."""
    formats = {
        b"\xca\xfe\xba\xbe": (">", "IIIII"), b"\xbe\xba\xfe\xca": ("<", "IIIII"),
        b"\xca\xfe\xba\xbf": (">", "IIQQII"), b"\xbf\xba\xfe\xca": ("<", "IIQQII"),
    }
    fmt = formats.get(data[:4])
    if not fmt:
        found = {thin(data, kind)[0]}
    else:
        endian, layout = fmt
        stride = struct.calcsize(endian + layout)
        require(len(data) >= 8, "truncated universal header")
        count = struct.unpack_from(endian + "I", data, 4)[0]
        end = 8 + count * stride
        require(0 < count <= 32 and end <= len(data), "invalid universal table")
        found, spans = set(), []
        for i in range(count):
            cpu, subtype, offset, length, align, *_ = struct.unpack_from(endian + layout, data, 8 + i * stride)
            require(end <= offset and offset + length <= len(data) and align <= 31
                    and offset % (1 << align) == 0, "invalid universal slice extent")
            require(all(offset + length <= a or b <= offset for a, b in spans), "overlapping universal slices")
            spans.append((offset, offset + length))
            actual = thin(memoryview(data)[offset:offset + length], kind)
            require(actual == (cpu, subtype), "universal table contradicts Mach-O header")
            found.add(cpu)
    require(CPU[rid] in found, f"{rid} architecture missing")
    return "+".join(sorted(CPU_NAME[cpu] for cpu in found))


def managed(data):
    """The .dll extension alone does not distinguish CLI assemblies from native PE libraries."""
    if len(data) < 64 or data[:2] != b"MZ":
        return False
    offset = struct.unpack_from("<I", data, 60)[0]
    if offset + 26 > len(data) or data[offset:offset+4] != b"PE\0\0":
        return False
    opt = offset + 24
    size = struct.unpack_from("<H", data, offset + 20)[0]
    directories = {0x10B: 96, 0x20B: 112}.get(struct.unpack_from("<H", data, opt)[0])
    if not directories or size < directories + 15 * 8 or opt + size > len(data):
        return False
    base = opt + directories
    if struct.unpack_from("<I", data, base - 4)[0] < 15:
        return False
    cli_rva, cli_size = struct.unpack_from("<II", data, base + 14 * 8)
    return bool(cli_rva and cli_size >= 72)


def icon():
    # PNG-in-ICNS. Reuse the exact project resource, without decoding or modifying its image.
    png = BRAND.read_bytes()
    require(hashlib.sha256(png).hexdigest() == BRAND_SHA256, "unexpected project Brand.png")
    require(png[:8] == b"\x89PNG\r\n\x1a\n" and struct.unpack_from(">II", png, 16) == (256, 256),
            "expected original 256x256 PNG")
    return struct.pack(">4sI4sI", b"icns", len(png) + 16, b"ic08", len(png) + 8) + png


def metadata(version):
    return plistlib.dumps({
        "CFBundleDevelopmentRegion": "ru",
        "CFBundleDisplayName": "CarrierPrism Cross",
        "CFBundleExecutable": APP,
        "CFBundleIdentifier": "io.github.joska123d.carrierprism.cross",
        "CFBundleIconFile": APP + ".icns",
        "CFBundleInfoDictionaryVersion": "6.0",
        "CFBundleName": APP,
        "CFBundlePackageType": "APPL",
        "CFBundleShortVersionString": version,
        "CFBundleVersion": version,
        "LSApplicationCategoryType": "public.app-category.utilities",
        "NSHighResolutionCapable": True,
    }, fmt=plistlib.FMT_XML, sort_keys=True)


def inventory(root):
    """Only real files at the publish root and actual locale resource directories."""
    files, seen = {}, set()

    def walk(directory):
        ds = directory.lstat()
        require(stat.S_ISDIR(ds.st_mode) and not getattr(ds, "st_file_attributes", 0) & 0x400,
                "directory is a link or reparse point")
        for entry in sorted(directory.iterdir()):
            name = entry.relative_to(root).as_posix()
            require(re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9_.+-]*", entry.name) and not name.endswith(".")
                    and name.casefold() not in seen, f"unexpected or duplicate path: {name}")
            seen.add(name.casefold())
            fs = entry.lstat()
            require(not getattr(fs, "st_file_attributes", 0) & 0x400, f"reparse point: {name}")
            if stat.S_ISDIR(fs.st_mode):
                require(directory == root and re.fullmatch(r"[a-z]{2,3}(?:-[a-zA-Z0-9]{2,8})*", name),
                        f"unexpected directory: {name}")
                old = len(files)
                walk(entry)
                require(len(files) > old, f"empty directory: {name}")
                continue
            require(stat.S_ISREG(fs.st_mode), f"link or non-file: {name}")
            if name == APP + ".pdb":
                continue  # never ship compiler symbols
            require(directory == root or name.endswith(".resources.dll"), f"unexpected resource: {name}")
            require(fs.st_size > 0, f"empty file: {name}")
            files[name] = entry
    walk(root)
    require(REQUIRED <= files.keys(), "missing required files: " + ", ".join(sorted(REQUIRED - files.keys())))
    return files


def manifests(files, rid):
    raw = {f: files[f].read_bytes() for f in (CONFIG, DEPS)}
    for data in raw.values():
        require(not re.search(rb"(?i)(?:[a-z]:(?:/|\\\\)|/(?:Users|home)/|\\\\\\\\[^\\])", data),
                "local path in JSON metadata")
    config = json.loads(raw[CONFIG])["runtimeOptions"]
    require(config.get("tfm") == "net10.0" and "framework" not in config and "frameworks" not in config
            and any(f["name"] == "Microsoft.NETCore.App" and f["version"].startswith("10.")
                    for f in config["includedFrameworks"]), "expected a self-contained .NET 10 publish")
    manifest = json.loads(raw[DEPS])
    target = manifest["runtimeTarget"]["name"]
    require(target == ".NETCoreApp,Version=v10.0/" + rid, "wrong .NET target or runtime identifier")
    packages = manifest["targets"][target]
    versions = [key.split("/", 1)[1] for key in packages if key.startswith(APP + "/")]
    require(len(versions) == 1, "missing or ambiguous project in .deps.json")
    version = versions[0].split("-", 1)[0].split("+", 1)[0]
    require(re.fullmatch(r"\d+\.\d+\.\d+", version), "expected a three-part project version")
    allowed = {APP, CONFIG, DEPS, "libhostfxr.dylib", "libhostpolicy.dylib"}
    for record in packages.values():
        for section in ("runtime", "native", "resources"):
            for path, meta in record.get(section, {}).items():
                name = PurePosixPath(path).name
                if name.endswith((".dll", ".dylib")) or name == "createdump":
                    if section == "resources":
                        name = meta["locale"] + "/" + name
                    allowed.add(name)
    extra = set(files) - allowed
    require(not extra, "files not declared for this publish: " + ", ".join(sorted(extra)))
    missing = allowed - files.keys()
    require(not missing, "dependencies absent from this publish: " + ", ".join(sorted(missing)))
    return raw, version


def add(z, path, data, mode, entries):
    item = ZipInfo(path, STAMP)
    item.create_system = 3  # Unix file type and permissions, including on Windows hosts
    item.external_attr = mode << 16
    if stat.S_ISDIR(mode):
        item.external_attr |= 0x10
    z.writestr(item, data, compress_type=ZIP_DEFLATED if data else ZIP_STORED, compresslevel=6)
    entries[path] = (mode, hashlib.sha256(data).digest())


def verify(path, entries, rid):
    with ZipFile(path) as z:
        require(z.namelist() == list(entries), "unexpected ZIP layout")
        for entry in z.infolist():
            mode, digest = entries[entry.filename]
            require(entry.create_system == 3 and entry.external_attr >> 16 == mode,
                    f"incorrect file mode: {entry.filename}")
            require(hashlib.sha256(z.read(entry)).digest() == digest, f"ZIP mismatch: {entry.filename}")
        info = plistlib.loads(z.read(BASE + "Info.plist"))
        require(info["CFBundleExecutable"] == APP and info["CFBundlePackageType"] == "APPL",
                "invalid CFBundleExecutable or CFBundlePackageType")
        require(z.read(BASE + "Resources/" + info["CFBundleIconFile"]) == icon(), "bad ICNS resource")
        architectures(z.read(BIN + info["CFBundleExecutable"]), rid, 2)


def package(rid, publish, out):
    require(rid in CPU, "unknown runtime")
    root, dest = publish.absolute(), out.resolve()
    require(not dest.is_relative_to(root.resolve(strict=True)), "choose an output outside the publish directory")
    files = inventory(root)
    raw, version = manifests(files, rid)
    notices = runpy.run_path(str(HERE / "notices.py"))["read_notices"]()
    name = f"CarrierPrism-Cross-8.14.1-{rid}.zip"
    dest.mkdir(parents=True, exist_ok=True)
    target = dest / name
    entries, native = {}, {}
    with tempfile.TemporaryDirectory(prefix="mac-preview-", dir=dest) as work:
        temp = Path(work) / name
        with ZipFile(temp, "x") as z:
            directories = {f"{APP}.app/", BASE, BIN, BASE + "Resources/", "Notices/", "Notices/licenses/"}
            directories.update(BIN + f.split("/", 1)[0] + "/" for f in files if "/" in f)
            for directory in sorted(directories):
                add(z, directory, b"", stat.S_IFDIR | 0o755, entries)
            add(z, BASE + "Info.plist", metadata(version), stat.S_IFREG | 0o644, entries)
            add(z, BASE + "Resources/" + APP + ".icns", icon(), stat.S_IFREG | 0o644, entries)
            for f, source in sorted(files.items()):
                data = raw[f] if f in raw else source.read_bytes()
                mode = 0o644
                if f in (APP, "createdump") or f.endswith(".dylib"):
                    try:
                        native[f] = architectures(data, rid, 6 if f.endswith(".dylib") else 2)
                    except ValueError as exc:
                        raise ValueError(f"{f}: {exc}") from exc
                    mode = 0o755
                elif f not in raw:
                    require(f.endswith(".dll") and managed(data), f"not a managed assembly: {f}")
                add(z, BIN + f, data, stat.S_IFREG | mode, entries)
            add(z, "README-macOS.md", (HERE / "README-macOS.md").read_bytes(), stat.S_IFREG | 0o644, entries)
            add(z, "ORIGINAL-LICENSE", notices["Notices/ORIGINAL-LICENSE"], stat.S_IFREG | 0o644, entries)
            for path, data in notices.items():
                add(z, path, data, stat.S_IFREG | 0o644, entries)
        verify(temp, entries, rid)
        os.replace(temp, target)
    return {
        "archive": target.name, "size": target.stat().st_size,
        "sha256": hashlib.sha256(target.read_bytes()).hexdigest(),
        "publish_files": len(files), "native": native,
        "verified": "ZIP, metadata, modes, dependency list, CPU and platform headers only",
        "tested_on_macos": False,
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("rid", choices=CPU)
    parser.add_argument("publish", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    try:
        result = package(args.rid, args.publish, args.output)
    except (ValueError, KeyError, TypeError, AttributeError, OSError, struct.error) as error:
        parser.exit(1, f"Packaging failed: {error}\n")
    print(json.dumps(result, indent=2))


if __name__ == "__main__":
    main()
