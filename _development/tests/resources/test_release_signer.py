"""Only disposable signing tools, pins and DPAPI files. Never use the operator's key."""
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / 'tools'))
import release
import portable_update as updates


class ReleaseTests(unittest.TestCase):
    def test_select_signed_predecessor(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            for version in ('0.3.9', '0.3.10', '0.3.11', '0.3.12', '0.3.20', '0.3.11-alpha', '0.3.011'):
                path = root / updates.FORMAT['full'].format(version=version)
                path.touch()
                if version != '0.3.11':
                    Path(str(path) + '.update.json').touch()
            self.assertEqual(release.previous_zip('0.3.12', root).name, updates.FORMAT['full'].format(version='0.3.10'))
            self.assertIsNone(release.previous_zip('0.3.9', root))
            self.assertIsNone(release.previous_zip('0.3.12-alpha', root))
        for bad in ('../escape', 'X:drive', 'aux', 'abc.dpapi', 'a/b'):
            with self.assertRaises(ValueError):
                release.key_path(bad)

    @unittest.skipUnless(os.name == 'nt', 'Windows DPAPI')
    def test_dpapi_rotation_and_recovery(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        root = Path(folder.name)
        code = root / 'src'
        code.mkdir()
        original = release.CODE
        for name in ('Directory.Build.props', 'global.json', 'NuGet.Config'):
            shutil.copyfile(original / name, code / name)
        for name in ('UpdateSigner', 'Runtime/Updates/Shared'):
            shutil.copytree(original / name, code / name, ignore=shutil.ignore_patterns('bin', 'obj'))
        pins = code / release.PINS.relative_to(original)
        pins.write_text('namespace EndfieldLogs.Runtime.Updates; internal static class PublisherKeys '
                        '{ internal static readonly string[] Trusted = []; }', encoding='utf8')
        # Exercise the same encrypted backup implementation without sending passwords over a pipe.
        main = code / 'UpdateSigner/Program.cs'
        main.write_text(main.read_text(encoding='utf8').replace('switch (args)', '''
    if (args is ["probe", var first, var backup, var restored])
    {
        using var original = SigningKey.Load(first);
        var password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        SigningKey.Backup(original, backup, password);
        try { SigningKey.Restore(backup, restored, password + "x"); return 3; }
        catch (CryptographicException) { }
        SigningKey.Restore(backup, restored, password);
        return 0;
    }
    switch (args)'''), encoding='utf8')
        signer = code / updates.SIGNER.relative_to(original)
        with patch.multiple(release, CODE=code, PINS=pins, storage=lambda: root / 'keys'), patch.object(updates, 'SIGNER', signer):
            def build():
                release.run('dotnet', 'build', 'UpdateSigner', '-c', 'Release',
                            '-p:RestoreLockedMode=true', '-p:NuGetAudit=false', capture=True)

            build()
            release.initialize(release.DEFAULT, False)
            first = release.key_path(release.DEFAULT)
            public = release.signer('public', first, capture=True)
            self.assertEqual(len(public.strip()), 124)
            self.assertNotIn('PRIVATE', public)
            release.initialize('second', True)
            self.assertEqual(release.active(), release.DEFAULT)
            with self.assertRaises(ValueError):
                release.initialize('second', True)
            build()
            before = pins.read_bytes()
            release.initialize(release.DEFAULT, False)
            self.assertEqual(before, pins.read_bytes())
            release.select('second')
            self.assertEqual(release.active(), 'second')
            second = release.key_path('second')
            self.assertNotEqual(public, release.signer('check', second, capture=True))
            release.signer('probe', first, root / 'backup.p8', root / 'restored.dpapi')
            self.assertEqual(public, release.signer('check', root / 'restored.dpapi', capture=True))
            for key in (first, second):
                doc = root / 'fixture.json'
                version = '1.2.3'
                doc.write_text(json.dumps(dict(updates.IDENTITY, version=version, **{'from': None}, base_manifest=None,
                    target_manifest='0' * 64, bytes=123, name=updates.FORMAT['full'].format(version=version),
                    sha256='1' * 64)), encoding='utf8')
                updates.sign(doc, 'package', key)
            bad = root / 'invalid.dpapi'
            bad.write_bytes(b'not a protected key')
            result = subprocess.run(['dotnet', signer, 'public', bad], capture_output=True)
            self.assertNotEqual(result.returncode, 0)
            self.assertEqual(result.stdout, b'')
            self.assertFalse(list(root.rglob('*.pk8')))
