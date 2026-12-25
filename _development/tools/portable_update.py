"""Generate and verify single-hop file updates. Signing is performed by the offline .NET tool."""
import argparse
import json
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import zipfile

from build_dotnet_portable import (ROOT, MANIFEST, FORMAT, IDENTITY, compare_packages, digest, inventory,
                                   member_path, verify_tree, verify_zip, zip_inventory)

SIGNER = ROOT / '_internal/dotnet/UpdateSigner/bin/Release/net10.0-windows/EndfieldLogs.UpdateSigner.dll'
DELTA = 'UPDATE.json'


def sign(path, kind, key):
    if key.resolve().is_relative_to(ROOT.resolve()):
        raise ValueError('Store the signing key outside the repository')
    subprocess.run(['dotnet', SIGNER, 'sign', kind, path, key], check=True)
    subprocess.run(['dotnet', SIGNER, 'verify', kind, path], check=True)


def version_order(value):
    number = value.removesuffix('-alpha')
    if not re.fullmatch(r'(0|[1-9][0-9]*)(\.(0|[1-9][0-9]*)){2}', number):
        raise ValueError('Unsupported release version')
    parts = tuple(map(int, number.split('.')))
    if max(parts) > 2**31 - 1:
        raise ValueError('Unsupported release version')
    return parts, number == value


def version(manifest):
    value = manifest['version']
    version_order(value)
    if any(manifest.get(k) != v for k, v in IDENTITY.items()):
        raise ValueError('Unsupported release identity')
    return value


def verify_release(path):
    metadata = Path(str(path) + '.update.json')
    subprocess.run(['dotnet', SIGNER, 'verify', 'package', metadata], check=True)
    signed = json.loads(metadata.read_bytes())
    if (signed['name'] != path.name or signed['bytes'] != path.stat().st_size
            or signed['sha256'] != digest(path)):
        raise ValueError('Signed metadata does not match ZIP')
    if signed['from'] is not None:
        raise ValueError('Expected a complete release ZIP')
    manifest = verify_zip(path)
    if version(manifest) != signed['version']:
        raise ValueError('Signed version does not match the manifest')
    with tempfile.TemporaryDirectory() as tmp, zipfile.ZipFile(path) as archive:
        doc = archive.extract(MANIFEST, tmp)
        if digest(Path(doc)) != signed['target_manifest']:
            raise ValueError('Manifest digest differs from signed metadata')
        subprocess.run(['dotnet', SIGNER, 'verify', 'manifest', doc], check=True)
    return manifest


def verify_delta(previous, delta, target):
    before, after = zip_inventory(previous), zip_inventory(target)
    changes = {k for k in after if before.get(k) != after[k]}
    removed = sorted(before.keys() - after.keys())
    with tempfile.TemporaryDirectory(dir=delta.parent) as folder, zipfile.ZipFile(delta) as patch:
        root = Path(folder)
        with zipfile.ZipFile(previous) as old:
            verify_zip(previous)
            old.extractall(root)
        if sorted(patch.namelist()) != sorted([*changes, DELTA]):
            raise ValueError('Incorrect update members')
        info = json.loads(patch.read(DELTA))
        if info != dict(IDENTITY, **{'from': version(verify_tree(root))}, version=version(verify_zip(target)),
                        base_manifest=before[MANIFEST]['sha256'], target_manifest=after[MANIFEST]['sha256'], removed=removed):
            raise ValueError('Incorrect update metadata')
        for name in removed:
            (root / member_path(name)).unlink()
        for name in changes:
            output = root / member_path(name)
            output.parent.mkdir(parents=True, exist_ok=True)
            with patch.open(name) as source, output.open('wb') as destination:
                shutil.copyfileobj(source, destination)
        verify_tree(root)
        if digest(root / MANIFEST) != after[MANIFEST]['sha256'] or any(
                row != after[row['path']] for row in inventory(root)):
            raise ValueError('Reconstructed release differs from full ZIP')


def publish(target, previous=None, key=None):
    new = version(verify_zip(target))
    expected = FORMAT['full'].format(version=new)
    if target.name != expected:
        raise ValueError('Expected ' + expected)
    after = zip_inventory(target)
    report = dict(full=target.name, full_bytes=target.stat().st_size, signed=bool(key))

    def describe(path, start=None, base=None):
        if not key:
            return
        metadata = path.with_name(path.name + '.update.json')
        data = dict(IDENTITY, **{'from': start}, version=new, name=path.name, bytes=path.stat().st_size,
                    sha256=digest(path), base_manifest=base, target_manifest=after[MANIFEST]['sha256'])
        with metadata.open('x', encoding='utf8') as stream:
            json.dump(data, stream, separators=(',', ':'))
        sign(metadata, 'package', key)

    if key:
        with tempfile.TemporaryDirectory(dir=target.parent) as tmp, zipfile.ZipFile(target) as bundle:
            manifest = bundle.extract(MANIFEST, tmp)
            subprocess.run(['dotnet', SIGNER, 'verify', 'manifest', manifest], check=True)
    if previous:
        old = version(verify_zip(previous))
        if version_order(old) >= version_order(new):
            raise ValueError('Expected a strictly newer target')
        comparison = compare_packages(previous, target)
        before = zip_inventory(previous)
        base = before[MANIFEST]['sha256']
        info = dict(IDENTITY, **{'from': old}, version=new, base_manifest=base,
                    target_manifest=after[MANIFEST]['sha256'], removed=comparison['removed'])
        delta = target.with_name(FORMAT['delta'].format(version=new, **{'from': old}))
        with zipfile.ZipFile(target) as source, zipfile.ZipFile(delta, 'x', zipfile.ZIP_DEFLATED, compresslevel=6) as patch:
            patch.writestr(DELTA, json.dumps(info, separators=(',', ':')))
            for name in sorted(comparison['added'] + [r['path'] for r in comparison['changed']]):
                with source.open(name) as input_file, patch.open(name, 'w') as output:
                    shutil.copyfileobj(input_file, output)
        verify_delta(previous, delta, target)
        delta.with_suffix('.zip.sha256').write_text(digest(delta) + '  ' + delta.name + '\n', encoding='ascii')
        describe(delta, old, base)
        report.update(comparison, delta=delta.name, delta_bytes=delta.stat().st_size)
    describe(target)
    target.with_suffix('.report.json').write_text(json.dumps(report, indent=2), encoding='utf8')
    return report


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('target', type=Path)
    parser.add_argument('--previous', type=Path)
    parser.add_argument('--signing-key', type=Path)
    args = parser.parse_args()
    result = publish(args.target, args.previous, args.signing_key)
    print({k: v for k, v in result.items() if k not in ('added', 'changed', 'removed', 'unchanged')})
