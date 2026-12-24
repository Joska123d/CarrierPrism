"""Verify a clean CarrierPrism checkout with only the Python standard library."""
import hashlib
from pathlib import Path
import re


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


def verify(root):
    files = local_files(root)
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
    print('PASS CarrierPrism source files:', verify(Path(__file__).resolve().parents[1]))
