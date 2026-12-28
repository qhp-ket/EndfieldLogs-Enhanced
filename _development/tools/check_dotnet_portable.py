"""Exercise a locally built portable ZIP using a separate, disposable desktop check host."""
import argparse
import json
from pathlib import Path
import shutil
import subprocess
import tempfile
import zipfile

from build_dotnet_portable import APP, APPLICATION, SOURCE, reject_desktop_checks, verify_tree, verify_zip

CHECKS = 'EndfieldLogs.DesktopChecks'


def check_copy(root, checks, output):
    app = root / APPLICATION
    verify_tree(root)
    reject_desktop_checks(app)
    with zipfile.ZipFile(root / SOURCE) as source:
        if any('/DesktopChecks/' in path or '/Desktop/Verification/' in path for path in source.namelist()):
            raise ValueError('Desktop diagnostics in source archive')
    # Invalid arguments reach managed Main without opening a window or checking for updates.
    result = subprocess.run([root / (APP + '.exe'), '--unsupported-argument'], cwd=root, timeout=30)
    if result.returncode != 2:
        raise RuntimeError(f'Product apphost did not reach managed argument handling ({result.returncode})')
    output.mkdir(parents=True)
    added = []
    for suffix in ('.exe', '.dll', '.runtimeconfig.json', '.deps.json'):
        target = (root if suffix == '.exe' else app) / (CHECKS + suffix)
        if target.exists():
            raise ValueError('Check host already present')
        shutil.copyfile(checks / target.name, target)
        added.append(target)
    for name in ('portable-layout', 'product-startup'):
        report = output / (name + '.json')
        subprocess.run([added[0], '--check-' + name, report], cwd=root, check=True, timeout=40)
        data = json.loads(report.read_text(encoding='utf8'))
        if not data['passed'] or Path(data['root']) != root:
            raise RuntimeError(f'Failed {name} in {root}')
        if name == 'product-startup':
            if Path(data['desktop_path']) != app / (APP + '.dll') or not all(
                    Path(data[key]).is_relative_to(root) for key in ('runtime_path', 'wpf_path')):
                raise RuntimeError('Startup used components outside the candidate package')
    for file in added:
        file.unlink()
    verify_tree(root)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('archive', type=Path)
    parser.add_argument('checks', type=Path)
    parser.add_argument('output', type=Path)
    args = parser.parse_args()
    verify_zip(args.archive)
    output = args.output.resolve()
    output.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=output) as folder:
        fresh = Path(folder) / '全新 解压'
        with zipfile.ZipFile(args.archive) as bundle:
            bundle.extractall(fresh)
        check_copy(fresh, args.checks, output / 'fresh')
        moved = Path(folder) / '移动后 目录'
        fresh.rename(moved)
        check_copy(moved, args.checks, output / 'moved')


if __name__ == '__main__':
    main()
