"""Round-trip synthetic recovery state with two pinned earlier source releases.

Run with the Python environment used for Windows QA and the two *source*
archives. Only local directories in TemporaryDirectory are used. No service
is started, no real device is opened and no install is simulated as successful.
"""
import argparse
import hashlib
import json
import os
from pathlib import Path, PurePosixPath
import subprocess
import sys
import tempfile
import zipfile


HERE = Path(__file__).resolve()
ARCHIVES = {
    '8.9.0': '2c67b79e599a07ffbd2806ef563199268b6e4cbe96c85bb266a969bf72286c7c',
    '8.10.0': '64b8baa152710693f8e2b0a467f372a2aea8884df00fb880cd673dad7408742f',
}
SAMPLES = ('active', 'pending', 'legacy')


def snapshot(path):
    return {f.relative_to(path).as_posix(): hashlib.sha256(f.read_bytes()).hexdigest()
            for f in path.rglob('*') if f.is_file()}


def load_engine(path, dest, version):
    # Pin the actual bytes opened for extraction. Never import arbitrary archives.
    with path.open('rb') as stream:
        if hashlib.file_digest(stream, 'sha256').hexdigest() != ARCHIVES[version]:
            raise ValueError(f'Unexpected source archive for {version}')
        stream.seek(0)
        with zipfile.ZipFile(stream) as archive:
            for info in archive.infolist():
                key = PurePosixPath(info.filename)
                if key.parts[:2] != ('engine', 'lib') or key.suffix != '.py':
                    continue
                target = dest.joinpath(*key.parts)
                if '..' in key.parts or not target.resolve().is_relative_to(dest):
                    raise ValueError('Unsafe source path')
                target.parent.mkdir(parents=True, exist_ok=True)
                with target.open('xb') as sink:
                    sink.write(archive.read(info))


def operation(path, home, write):
    sys.path[:0] = [str(path / 'engine'), str(path / 'engine/lib')]
    import carrier_app as core
    from gui_backend import Engine
    assert Path(core.__file__).resolve().is_relative_to(path)
    line = dict(imsi='001010000000001', iccid='890100000000000001')
    other = dict(imsi='001010000000002', iccid='890100000000000002')
    device = dict(udid='00000000-0000000000AABBCC', product='iPhone18,1', hardware='V53AP',
                  version='27.3', build='24C69')
    results = {}
    for kind in SAMPLES:
        folder = home / kind
        core.state_root = lambda: folder
        core.program_root = lambda: folder
        pending = kind == 'pending'
        if write:
            src = folder / 'fixture'
            src.mkdir(parents=True)
            (src / 'carrier.plist').write_bytes(b'synthetic payload only')
            core.save_recovery_bundle(line, src, 'com.apple.Example_xy', '70.0',
                                      pending=pending, metadata={} if kind == 'legacy'
                                      else {'device': device})
        check = core.pending_recovery_bundle_state if pending else core.recovery_bundle_state
        status, record, reason = check(line)
        assert check(other)[0] == 'absent'
        result = {'status': status, 'reason': reason}
        if status == 'valid':
            accepts = Engine._recovery_belongs_to_device
            can_write = kind != 'legacy' or path.resolve() != HERE.parents[1].resolve()
            assert accepts(core, record, dict(device, version='28.0', build='25A100')) == can_write
            if not can_write:
                assert not accepts(core, record, dict(device, udid='different'))
            if kind != 'legacy':
                assert not accepts(core, record, dict(device, udid='different'))
            result['format'] = record['format']
            result['owner'] = core.recovery_owner(record)[0]
            assert result['owner'] == ('legacy' if kind == 'legacy' else 'valid')
            if result['format'] == 2:
                for file in folder.rglob('*.json'):
                    data = file.read_text('utf-8')
                    assert all(value not in data for value in (device['udid'], *line.values()))
        results[kind] = result
    print(json.dumps(results, ensure_ascii=False))


def run(archives):
    with tempfile.TemporaryDirectory(prefix='prism-points-') as name:
        work = Path(name).resolve()
        engines = {}
        for (ver, stamp), path in zip(ARCHIVES.items(), archives, strict=True):
            location = work / ver
            load_engine(path, location, ver)
            engines[ver] = location
            print(f'PIN {ver} {stamp}')
        engines['current'] = HERE.parents[1]
        env = dict(os.environ, USBMUXD_SOCKET_ADDRESS='127.0.0.1:0', CARRIER_CDN_OFFLINE='1',
                   PYTHONUTF8='1', PYTHONDONTWRITEBYTECODE='1', PYTHONNOUSERSITE='1')
        env.pop('PYTHONOPTIMIZE', None)
        def probe(engine, data, mode):
            proc = subprocess.run([sys.executable, '-B', str(HERE), '--probe',
                                   str(engine), str(data), mode], cwd=work, env=env,
                                  stdout=subprocess.PIPE, check=True, timeout=90)
            return json.loads(proc.stdout)
        for writer, source in engines.items():
            data = work / ('data-' + writer)
            created = probe(source, data, 'write')
            baseline = snapshot(data)
            assert baseline and all(v['status'] == 'valid' for v in created.values())
            assert created['active']['format'] == (1 if writer == '8.9.0' else 2)
            for reader, destination in engines.items():
                observations = probe(destination, data, 'read')
                assert snapshot(data) == baseline, 'Reading changed a recovery generation'
                for kind, result in observations.items():
                    if writer != '8.9.0' and reader == '8.9.0' and kind != 'legacy':
                        assert result['status'] == 'damaged' and 'device' in result['reason'], result
                    else:
                        assert result == created[kind], result
                print('READ', writer, reader, json.dumps(observations, ensure_ascii=False))
        print(f'PASS {len(engines)**2 * len(SAMPLES)} readbacks, unchanged originals')


if __name__ == '__main__':
    if not __debug__:
        raise RuntimeError('Assertions required')
    if sys.argv[1:2] == ['--probe']:
        operation(Path(sys.argv[2]), Path(sys.argv[3]), sys.argv[4] == 'write')
    else:
        parser = argparse.ArgumentParser(description=__doc__)
        parser.add_argument('sources', type=Path, nargs=2, metavar='SOURCE_ZIP')
        run(parser.parse_args().sources)
