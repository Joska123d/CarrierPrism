"""Run source tests independently, without a phone or a network fixture."""
import argparse
import ast
import os
from pathlib import Path
import re
import subprocess
import sys


HERE = Path(__file__).resolve().parent
ROOT = HERE.parent
CHECKS = ('release_info', 'architecture', 'guide82', 'ios_menu')
UNITS = (
    'wire_requests', 'edge81', 'privacy_checks', 'service_host', 'pipeline', 'pack_counts',
    'bundle_paths', 'package_io', 'catalog_inputs', 'reconnect', 'signatures',
    'future_releases', 'field_sources', 'reference_checks', 'reference_flow', 'companion',
    'update_bindings', 'public_examples', 'guide_manifest_cases',
    'guide_detail_cases', 'guide_matches_cases', 'voice_examples_cases', 'sample_checks', 'tablets', 'identities',
    'session_state', 'return_inventory', 'versions_cache', 'ota_source', 'access_warnings',
    'apn_masks', 'files_only', 'palette_checks', 'range_reader', 'source_check', 'lab_receipt', 'component_checks',
)
# These tests use four *real* Apple bundles from a separate download.
# Do not silently skip a broken or incomplete fixture when it is requested.
SIGNED = ('source_origin',)


def inventory(here=HERE):
    planned = CHECKS + UNITS + SIGNED
    if len(set(planned)) != len(planned):
        raise ValueError('Duplicate QA module')
    files = {path.stem: path for path in here.glob('*.py')}
    missing = set(planned) - files.keys()
    if missing:
        raise ValueError(f'Missing QA modules: {sorted(missing)}')
    discovered = set()
    for name, path in files.items():
        tree = ast.parse(path.read_bytes(), filename=path.name)
        if any(isinstance(node, ast.ClassDef) and
               (any(ast.unparse(base).split('.')[-1] == 'TestCase' for base in node.bases)
                or any(isinstance(method, (ast.FunctionDef, ast.AsyncFunctionDef))
                       and method.name.startswith('test_') for method in node.body))
               for node in tree.body):
            discovered.add(name)
    unmatched = discovered.symmetric_difference(UNITS + SIGNED)
    if unmatched:
        raise ValueError(f'Review the source-test list: {sorted(unmatched)}')


def execute(name, env):
    print(f'--- qa/{name}.py', flush=True)
    result = subprocess.run([sys.executable, '-B', '-u', f'qa/{name}.py'],
                            cwd=ROOT, env=env, stdout=subprocess.PIPE,
                            stderr=subprocess.STDOUT, timeout=600)
    sys.stdout.buffer.write(result.stdout)
    sys.stdout.buffer.flush()
    result.check_returncode()
    if name in CHECKS:
        return 0, 0
    totals = re.findall(rb'^Ran (\d+) tests? in ', result.stdout, re.M)
    if len(totals) != 1 or not int(totals[0]):
        raise RuntimeError(f'{name} did not report a test run')
    skipped = re.search(rb'^OK \(skipped=(\d+)\)', result.stdout, re.M)
    return int(totals[0]), int(skipped[1]) if skipped else 0


def main():
    if not __debug__:
        raise RuntimeError('Assertions required')
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--with-sources', action='store_true',
                        help='Also require tmp/removal-fixture/Data/cdn')
    args = parser.parse_args()
    inventory()
    planned = CHECKS + UNITS + (SIGNED if args.with_sources else ())
    env = dict(os.environ, PYTHONNOUSERSITE='1', PYTHONHASHSEED='0',
               PYTHONIOENCODING='utf-8', PYTHON_COLORS='0')
    env.pop('PYTHONOPTIMIZE', None)
    total = skipped = 0
    for name in planned:
        count, omitted = execute(name, env)
        total += count
        skipped += omitted
    print(f'PASS source checks {len(CHECKS)}, test modules {len(planned)-len(CHECKS)}, '
          f'tests passed {total-skipped}, skipped {skipped}. '
          f'Apple fixtures {"included" if args.with_sources else "separate (--with-sources)"}')


if __name__ == '__main__':
    main()
