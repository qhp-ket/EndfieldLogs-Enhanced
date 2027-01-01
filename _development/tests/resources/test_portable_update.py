"""Synthetic adjacent releases, independent of signing secrets and the installed application."""
from pathlib import Path
import json
import sys
import tempfile
import unittest
import zipfile

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / 'tools'))
import build_dotnet_portable as portable
import portable_update as updates
import test_portable_upgrade as upgrade


class UpdateTools(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)

    def test_upgrade_driver_matches_current_sources(self):
        code = portable.ROOT / '_internal/dotnet'
        for name in ('Runtime/Updates/ReleaseUpdates.cs', 'Runtime/Updates/UpdateDownload.cs',
                     'Runtime/Updates/Shared/Transactions/UpdatePlan.cs', 'Desktop/Presentation/MainWindow.cs',
                     'Desktop/Presentation/MainWindow.Shell.cs', 'Desktop/Presentation/UpdatePanel.cs',
                     'DesktopChecks/IsolatedSettings.cs', 'Desktop/Program.cs', 'Desktop/ProductApplication.cs'):
            target = self.root / name
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes((code / name).read_bytes())
        upgrade.prepare_driver(self.root)
        for name in ('ReleaseUpdates', 'UpdateDownload'):
            source = (self.root / 'Runtime/Updates' / (name + '.cs')).read_text(encoding='utf8')
            self.assertIn('new FixtureHandler()', source)
            self.assertNotIn('new HttpClientHandler', source)

    def package(self, version, extra):
        path = self.root / f'Endfield-Logs-Enhanced-{version}-csharp-windows-x64'
        files = {'_internal/dotnet/unchanged.dll': 'identical',
                 '_internal/updater/EndfieldLogs.Updater.exe': version,
                 '_internal/app/product.dll': version,
                 'licenses/' + extra: extra}
        for name, content in files.items():
            file = path / name
            file.parent.mkdir(exist_ok=True, parents=True)
            file.write_text(content)
        (path / portable.MANIFEST).write_text(json.dumps(dict(
            updates.IDENTITY, version=version, files=portable.inventory(path))))
        return portable.package_zip(path)

    def test_patch_reproduces_full_tree(self):
        old = self.package('1.2.3', 'old')
        new = self.package('1.2.4', 'new')
        report = updates.publish(new, old)
        patch = self.root / report['delta']
        self.assertTrue(patch.with_suffix('.zip.sha256').is_file())
        with zipfile.ZipFile(patch) as z:
            self.assertNotIn('_internal/dotnet/unchanged.dll', z.namelist())
            self.assertIn('_internal/updater/EndfieldLogs.Updater.exe', z.namelist())
            self.assertEqual(json.loads(z.read(updates.DELTA))['removed'], ['licenses/old'])
            with zipfile.ZipFile(self.root / 'wrong.zip', 'w') as bad:
                for name in z.namelist():
                    bad.writestr(name, b'{}' if name == updates.DELTA else z.read(name))
        with self.assertRaises(ValueError):
            updates.verify_delta(old, self.root / 'wrong.zip', new)
        with self.assertRaises(ValueError):
            updates.publish(old, new)

    def test_alpha_to_stable(self):
        preview = self.package('1.2.3-alpha', 'preview')
        stable = self.package('1.2.3', 'stable')
        self.assertIn('1.2.3-alpha-to-1.2.3', updates.publish(stable, preview)['delta'])
        with self.assertRaises(ValueError):
            updates.publish(preview, stable)
        for value in ('1.2.3.0', 'v1.2.3', '01.2.3', '1.2.3-alpha-alpha', '1.2.3-alpha/..'):
            with self.assertRaises(ValueError):
                updates.version(dict(updates.IDENTITY, version=value))

    def test_foreign_layout_rejected(self):
        with self.assertRaises(ValueError):
            updates.version(dict(updates.IDENTITY, version='3.0.1') | {'runtime': 'python'})
