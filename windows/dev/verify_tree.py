"""Verify a clean CarrierPrism checkout with only the Python standard library."""
import hashlib
from pathlib import Path
import re
import stat
import zipfile


MANIFEST = 'Source.sha256'
DENIED = frozenset({'.git', '__pycache__', 'bin', 'obj', 'tmp', 'artifacts', 'data'})
DEVICE = re.compile(r'(?:con|nul|prn|aux|com[0-9¹²³]|lpt[0-9¹²³])', re.I)


def local_files(root):
    # Walk the checkout. Never turn paths from the manifest into reads.
    todo = [root]
    files = {}
    seen = set()
    while todo:
        for path in todo.pop().iterdir():
            key = path.relative_to(root).as_posix()
            name = path.name
            if (path.is_symlink() or path.is_junction() or key.casefold() in seen
                    or name.casefold() in DENIED or name.endswith(('.', ' '))
                    or re.search(r'[<>:"/\\|?*\x00-\x1f]', name)
                    or DEVICE.fullmatch(name.partition('.')[0].rstrip(' '))):
                raise ValueError(f'Invalid or ambiguous source path: {key!r}')
            seen.add(key.casefold())
            if path.is_dir():
                todo.append(path)
            elif path.is_file():
                files[key] = path
            else:
                raise ValueError(f'Unexpected file type: {key!r}')
    return files


def compare_archive(archive, files):
    """Compare the release ZIP with a clean checkout. Never extract its contents."""
    pending = dict(files)
    with zipfile.ZipFile(archive) as source:
        if source.comment or len(source.infolist()) != len(pending):
            raise ValueError('Unexpected archive contents')
        for item in source.infolist():
            path = pending.pop(item.filename, None)
            kind = stat.S_IFMT(item.external_attr >> 16)
            if (path is None or item.orig_filename != item.filename or item.is_dir()
                    or item.external_attr & 0x410 or kind not in (0, stat.S_IFREG)
                    or item.flag_bits & 1 or item.comment or item.extra
                    or item.compress_type not in (zipfile.ZIP_STORED, zipfile.ZIP_DEFLATED)
                    or item.file_size != path.stat().st_size):
                raise ValueError(f'Unexpected archive member: {item.filename!r}')
            with source.open(item) as packed, path.open('rb') as local:
                if hashlib.file_digest(packed, 'sha256').digest() != hashlib.file_digest(local, 'sha256').digest():
                    raise ValueError(f'Archive differs: {item.filename!r}')
    if pending:
        raise ValueError('Incomplete release archive')


def verify(root, archive=None):
    files = local_files(root)
    if archive is not None:
        compare_archive(archive, files)
    manifest = files.pop(MANIFEST, None)
    if manifest is None or not files:
        raise ValueError('Missing source or manifest')
    rows = manifest.read_text('utf-8-sig').splitlines()
    if len(rows) != len(files):
        raise ValueError('Source file count differs from the manifest')
    for line in rows:
        parsed = re.fullmatch(r'([a-f0-9]{64})  (.+)', line)
        if not parsed:
            raise ValueError('Invalid source manifest record')
        name = parsed[2]
        path = files.pop(name, None)
        if path is None:
            raise ValueError(f'Missing or duplicate source entry: {name!r}')
        with path.open('rb') as stream:
            if hashlib.file_digest(stream, 'sha256').hexdigest() != parsed[1]:
                raise ValueError(f'Source hash differs: {name!r}')
    if files:
        raise ValueError('Unexpected source entries')
    return len(rows)


if __name__ == '__main__':
    import argparse
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--archive', type=Path, help='Also compare the separate source-and-tests.zip')
    args = parser.parse_args()
    count = verify(Path(__file__).resolve().parents[1], args.archive)
    print('PASS CarrierPrism source files:', count, 'and release ZIP' if args.archive else '')
