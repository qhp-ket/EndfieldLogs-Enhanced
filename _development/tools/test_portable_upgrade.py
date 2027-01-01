"""Isolated Windows integration, no hooks, focus, real configuration, private signing key or upload."""
import argparse
from contextlib import ExitStack
import json
import os
import re
from pathlib import Path
import shutil
import subprocess
import tempfile
import time
import zipfile
import xml.etree.ElementTree as ET

import build_dotnet_portable as portable
import portable_update as updates

ROOT = portable.ROOT
APP = portable.APP + '.exe'
MANIFEST = portable.MANIFEST
HELPER = '_internal/updater/EndfieldLogs.Updater.exe'


def run(*args, cwd=None, env=None):
    result = subprocess.run(args, cwd=cwd, env=env, timeout=240, creationflags=subprocess.CREATE_NO_WINDOW,
                            stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    if result.returncode:
        raise RuntimeError(result.stdout.decode('utf8', errors='replace')[-1800:] or f'Exit code {result.returncode}')


def insert(file, original, changed):
    text = file.read_text(encoding='utf8')
    assert text.count(original) == 1, original
    file.write_text(text.replace(original, changed), encoding='utf8')


def isolate(out, key):
    code = out / 'src'
    for name in subprocess.check_output(['git', 'ls-files', '-co', '--exclude-standard', '-z', '_internal/dotnet'],
                                        cwd=ROOT).decode().split('\0'):
        if not name or not (ROOT / name).is_file():
            continue
        target = code / Path(name).relative_to('_internal/dotnet')
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(ROOT / name, target)
    run('dotnet', 'build', 'UpdateSigner', '-c', 'Release', '-p:NuGetAudit=false', cwd=code)
    updates.SIGNER = code / 'UpdateSigner/bin/Release/net10.0-windows/EndfieldLogs.UpdateSigner.dll'
    pin = subprocess.check_output(['dotnet', updates.SIGNER, 'generate', key], cwd=code).decode().strip()
    if subprocess.run(['dotnet', updates.SIGNER, 'generate', key], cwd=code,
                      capture_output=True).returncode == 0:
        raise RuntimeError('Key generation unexpectedly overwrote an existing key')
    if subprocess.check_output(['dotnet', updates.SIGNER, 'public', key], cwd=code).decode().strip() != pin:
        raise RuntimeError('DPAPI round trip failed')
    pins = code / 'Runtime/Updates/Shared/Verification/PublisherKeys.cs'
    declaration = re.search(r'Trusted = \[.*?\];', pins.read_text(encoding='utf8'), re.S)
    if not declaration:
        raise ValueError('Unknown signing pin declaration')
    insert(pins, declaration.group(), f'Trusted = ["{pin}"];')
    run('dotnet', 'build', 'UpdateSigner', '-c', 'Release', '-p:NuGetAudit=false', cwd=code)
    run('dotnet', updates.SIGNER, 'check', key, cwd=code)
    prepare_driver(code)
    return code


def prepare_driver(code):
    # Simulate the API and CDN only in this disposable build. Keep production asset and signature checks.
    runtime = code / 'Runtime/Updates'
    for name in ('ReleaseUpdates', 'UpdateDownload'):
        path = runtime / (name + '.cs')
        handlers = re.findall(r'new HttpClientHandler\s*\{[^{}]*\}', path.read_text(encoding='utf8'))
        if len(handlers) != 1:
            raise ValueError(f'Expected one HTTP handler in {name}')
        insert(path, handlers[0], 'new FixtureHandler()')
    (runtime / 'FixtureHandler.cs').write_text('''
namespace EndfieldLogs.Runtime.Updates;
internal sealed class FixtureHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        var uri = request.RequestUri!;
        string name = uri == ReleaseUpdates.Endpoint ? "fixture.json" : Path.GetFileName(uri.AbsolutePath);
        if (name.EndsWith("-update.zip") && Environment.GetEnvironmentVariable("TEST_FAIL") == "fallback")
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
        var path = Path.Combine(Path.GetDirectoryName(Environment.GetEnvironmentVariable("TEST_ARCHIVE")!)!, name);
        return Task.FromResult(new HttpResponseMessage { Content = new StreamContent(File.OpenRead(path)) });
    }
}''', encoding='utf8')
    insert(code / 'Desktop/Presentation/MainWindow.Shell.cs', 'private readonly UpdatePanel updates;',
           'internal readonly UpdatePanel updates;')
    insert(code / 'Desktop/Presentation/MainWindow.cs', 'occupied: () => ServicesBusy',
           'occupied: () => ServicesBusy || Environment.GetEnvironmentVariable("TEST_FAIL") is "defer" or "discard" or "closewaiting" or "badqueue"')
    # Address the actual controls, independent of the number of layout panels or button order.
    insert(code / 'Desktop/Presentation/UpdatePanel.cs', 'internal bool Busy =>', '''
    internal (Button, Button, Button, ProgressBar) TestControls => (check, install, cancel, progress);
    internal bool Busy =>''')
    end = '{p.Total / 1048576d:N2} MiB";'
    insert(code / 'Desktop/Presentation/UpdatePanel.cs', end, end + '''
                if (progress.Value == 1 && !progress.IsIndeterminate)
                    System.IO.File.WriteAllText(System.IO.Path.Combine(UpdateHost.Installation!, "progress.txt"), status.Text);''')
    # Only the private test build includes the isolated profile and the WPF update driver.
    shutil.copyfile(code / 'DesktopChecks/IsolatedSettings.cs', code / 'Desktop/IsolatedSettings.cs')
    insert(code / 'Desktop/ProductApplication.cs', 'SettingsCodec codec = new(new SettingsContext(root));', '''
            var profile = Path.Combine(Path.GetDirectoryName(root)!, "profile-" + Guid.NewGuid().ToString("N"));
            SettingsCodec codec = new(new SettingsContext(profile));
            Verification.IsolatedSettings.PrepareSettings(codec);''')
    insert(code / 'Desktop/ProductApplication.cs', 'SettingsStore settings = new(codec.Load(), codec);', '''
            SettingsStore settings = new(codec.Load(), new SettingsCodec(new(root)), Path.Combine(profile, "probe.json"));
            Verification.IsolatedSettings.ValidateSettings(settings.Current);''')
    start = 'var window = CreateWindow(root, settings, update);'
    insert(code / 'Desktop/ProductApplication.cs', start, start + '''
            window.ShowActivated = false; window.ShowInTaskbar = false;
            window.Opacity = 0; window.IsHitTestVisible = false;
            window.Loaded += async (_, _) =>
            {
                try
                {
                    if (update == null)
                    {
                        if (Environment.GetEnvironmentVariable("TEST_FAIL") == "invalidated")
                        {
                            if (UpdateHost.StartupNotice == null) throw new IOException("Expected staged validation failure");
                            File.WriteAllText(Path.Combine(root, "rejected.txt"), UpdateHost.StartupNotice);
                            window.Close();
                            return;
                        }
                        var scenario = Environment.GetEnvironmentVariable("TEST_FAIL");
                        if (scenario is "online" or "fallback" or "cancel" or "defer" or "discard" or "closewaiting" or "badqueue")
                        {
                            var panel = window.updates;
                            var (check, install, cancel, bar) = panel.TestControls;
                            void Click(System.Windows.Controls.Button button)
                            {
                                if (!button.IsEnabled) throw new IOException(panel.Status);
                                button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                            }
                            Click(check);
                            while (panel.Busy) await Task.Delay(20);
                            if (panel.Release?.Options.FirstOrDefault()?.Delta != true) throw new IOException(panel.Status);
                            Click(install);
                            if (bar.Visibility != Visibility.Visible) throw new IOException("Missing progress bar");
                            if (scenario is "defer" or "discard" or "closewaiting" or "badqueue")
                            {
                                while (panel.Busy && cancel.Content?.ToString() != "下次启动时安装") await Task.Delay(20);
                                if (!panel.Busy) throw new IOException(panel.Status);
                                if (scenario != "closewaiting")
                                {
                                    Click(cancel);
                                    panel.ResumeWhenIdle();
                                    if (cancel.Content?.ToString() != "放弃更新") throw new IOException(panel.Status);
                                    if (scenario == "discard") Click(cancel);
                                }
                                window.Close();
                            }
                            else if (scenario == "cancel")
                            {
                                Click(cancel);
                                while (panel.Busy) await Task.Delay(20);
                                if (panel.Status != "已取消更新" || bar.Visibility == Visibility.Visible) throw new IOException(panel.Status);
                                File.WriteAllText(Path.Combine(root, "cancelled.txt"), panel.Status);
                                window.Close();
                            }
                            else
                            {
                                while (panel.Busy && !window.Dispatcher.HasShutdownStarted)
                                    await Task.Delay(20);
                                if (!window.Dispatcher.HasShutdownStarted) throw new IOException(panel.Status);
                            }
                            return;
                        }
                        var job = await Task.Run(() => EndfieldLogs.Runtime.Updates.UpdateDownload.PrepareAsync(
                            UpdateHost.Installation!, UpdatePanel.Version, null, Environment.GetEnvironmentVariable("TEST_ARCHIVE")!,
                            new Progress<EndfieldLogs.Runtime.Updates.DownloadStatus>(), default));
                        if (Environment.GetEnvironmentVariable("TEST_FAIL") == "tamper") File.AppendAllText(job.At("stage/README.zh-CN.md"), "changed");
                        if (Environment.GetEnvironmentVariable("TEST_FAIL") == "helper") File.Delete(job.Recovery);
                        await window.InstallAsync(job);
                    }
                    else
                    {
                        await Task.Delay(900);
                        File.WriteAllText(Path.Combine(root, "boot.txt"), UpdatePanel.Version);
                        window.Close();
                    }
                }
                catch (Exception ex) { File.WriteAllText(Path.Combine(root,"failure.txt"), ex.ToString()); window.Close(); }
            };''')
    insert(code / 'Desktop/Presentation/MainWindow.cs', 'private async Task InstallAsync', 'internal async Task InstallAsync')
    insert(code / 'Desktop/Program.cs', '    private static int Main(string[] args) =>', '''    private static int Main(string[] args) =>
        args.FirstOrDefault() == "--updated" && Environment.GetEnvironmentVariable("TEST_FAIL") == "boot" ? 5 :''')
    plan = code / 'Runtime/Updates/Shared/Transactions/UpdatePlan.cs'
    for statement, label in [('Save(Job.Active, Encoding.ASCII.GetBytes(Job.Id));', 'auto'),
                             ('File.Move(file, backup);', 'backup'), ('File.Move(staged, file);', 'apply'),
                             ('if (saved) File.Move(backup, file);', 'rollback')]:
        insert(plan, statement, statement + f'\n            if (Environment.GetEnvironmentVariable("TEST_FAIL") == "{label}") Environment.Exit(77);')


def build(out, code, template, key):
    old = ET.parse(code / 'Directory.Build.props').findtext('.//Version')
    (major, minor, patch), stable = updates.version_order(old)
    new = f'{major}.{minor}.{patch + int(stable)}'
    archives = []
    for v in (old, new):
        dest = out / ('Endfield-Logs-Enhanced-' + v + '-csharp-windows-x64')
        with zipfile.ZipFile(template) as z:
            z.extractall(dest)
        if v != old:
            insert(code / 'Directory.Build.props', f'<Version>{old}</Version>', f'<Version>{new}</Version>')
        common = ['-c', 'Release', '-r', 'win-x64', '-p:NuGetAudit=false']
        publish = out / ('publish-' + v)
        run('dotnet', 'publish', 'Desktop/EndfieldLogs.Desktop.csproj', *common, '--self-contained', 'false', '-p:PortableAppHost=true',
            '-p:DebugSymbols=false', '-p:DebugType=None', '-o', publish, cwd=code)
        run('dotnet', 'publish', 'Updater', *common, '-o', out / ('aot-' + v), cwd=code)
        for f in publish.rglob('*'):
            if f.is_file() and f.name.startswith('EndfieldLogs'):
                shutil.copyfile(f, dest / (APP if f.name == APP else '_internal/app/' + f.name))
        (dest / HELPER).parent.mkdir(exist_ok=True)
        shutil.copyfile(out / ('aot-' + v) / Path(HELPER).name, dest / HELPER)
        (dest / 'licenses' / ('obsolete.txt' if v == old else 'added.txt')).write_text(v)
        (dest / '_internal/dotnet/test-runtime.txt').write_text(v)
        (dest / 'README.zh-CN.md').write_text('Signed integration fixture ' + v, encoding='utf8')
        manifest = json.loads((dest / MANIFEST).read_bytes())
        manifest.pop('release_signature', None)
        manifest.update(version=v, source_dirty=True, files=portable.inventory(dest))
        (dest / MANIFEST).write_text(json.dumps(manifest), encoding='utf8')
        updates.sign(dest / MANIFEST, 'manifest', key)
        archives.append(portable.package_zip(dest))
    report = updates.publish(archives[1], archives[0], key)
    updates.verify_release(archives[1])
    assets = []
    for name in [archives[1].name, report['delta']]:
        for asset in (name, name + '.update.json'):
            url = f'https://github.com/qhp-ket/EndfieldLogs-Enhanced/releases/download/v{new}/{asset}'
            assets.append(dict(name=asset, state='uploaded', size=(out / asset).stat().st_size,
                               browser_download_url=url, digest='sha256:' + portable.digest(out / asset)))
    (out / 'fixture.json').write_text(json.dumps(dict(tag_name='v' + new, assets=assets,
                                                      published_at='2026-10-01T10:00:00Z')))
    return dict(old=old, new=new, full=archives[1].name, delta=report['delta'], base=archives[0].name)


def wait(predicate, timeout=140):
    start = time.monotonic()
    while not predicate():
        if time.monotonic() - start > timeout:
            raise TimeoutError('Updater did not finish')
        time.sleep(.25)


def updater_released(work):
    # The native process holds this file exclusively from startup through rollback or commit.
    try:
        with (work / 'lock').open('rb'):
            return True
    except (FileNotFoundError, PermissionError):
        return False


def exercise(out, data, case, handles):
    if not re.fullmatch('[a-z_]+', case):
        raise ValueError('Invalid case')
    install = out / ('中文 便携版 ' + case)
    temp = out / ('fresh-' + case)
    with zipfile.ZipFile(out / data['base']) as z:
        z.extractall(temp)
    temp.rename(install)
    users = ['.dev-gui/settings.json', '.dev-gui/settings.json.bak', '.dev-gui/logs/combat.jsonl',
             '.dev-gui/logs/trace.input.jsonl', '.dev-gui/history-index/test', 'notes.txt', 'other/custom.dat',
             '_internal/data/user.dat']
    if case == 'conflict':
        users.append('licenses/added.txt')
    expected_user = {name: json.dumps({'marker': name}).encode() for name in users}
    for name in users:
        file = install / name
        file.parent.mkdir(parents=True, exist_ok=True)
        file.write_bytes(expected_user[name])
    if case == 'modified':
        (install / 'README.zh-CN.md').write_bytes(b'edited')
    if case == 'readonly':
        (install / 'README.zh-CN.md').chmod(0o444)
    if case == 'missing':
        (install / 'licenses/THIRD_PARTY_NOTICES.md').unlink()
    archive = out / data['full' if case in ('full','missing','modified') else 'delta']
    if case in ('signature', 'hash', 'downgrade'):
        pair = out / ('download-' + case)
        pair.mkdir()
        metadata = archive.with_name(archive.name + '.update.json')
        if case == 'downgrade':
            # Locally running the new version must never apply the signed same-version target.
            with zipfile.ZipFile(out / data['full']) as current:
                current.extractall(install)
        else:
            shutil.copyfile(archive, pair / archive.name)
            shutil.copyfile(metadata, pair / metadata.name)
            archive = pair / archive.name
            with (pair / (metadata.name if case == 'signature' else archive.name)).open('r+b') as file:
                file.seek(41)
                file.write(bytes([file.read(1)[0] ^ 1]))
    if case == 'multi':
        # Same read lease as a second running client, held until all checks complete.
        handles.enter_context((install / MANIFEST).open('rb'))
    env = dict(os.environ, TEST_ARCHIVE=str(archive), TEST_FAIL=case)
    start = time.monotonic()
    child = subprocess.Popen([install / APP], cwd=install, env=env, creationflags=subprocess.CREATE_NO_WINDOW)
    peak = 0
    until = time.monotonic() + 150
    work = install / '.endfield-update'
    def measure():
        nonlocal peak
        if time.monotonic() > until:
            raise TimeoutError(case)
        if work.exists():
            try:
                peak = max(peak, sum(f.stat().st_size for f in work.rglob('*') if f.is_file()))
            except FileNotFoundError:
                pass
        time.sleep(.15)
    while child.poll() is None:
        measure()
    work = install / '.endfield-update'
    marker = work / 'pending'
    if case in ('defer', 'badqueue'):
        assert marker.exists() and not (work / 'active').exists(), case
        folder = work / marker.read_text(encoding='ascii')
        assert (folder / 'package.zip').is_file() and (folder / 'Recover.exe').is_file()
        if case == 'badqueue':
            (folder / 'stage/README.zh-CN.md').write_bytes(b'changed')
        run(install / APP, cwd=install, env=dict(env, TEST_FAIL='invalidated'))
        assert not marker.exists()
    if case in ('discard', 'closewaiting', 'badqueue'):
        assert not marker.exists() and not list(work.glob('*/package.zip')) and not list(work.glob('*/stage')), case
        if case == 'badqueue':
            assert (install / 'rejected.txt').exists(), case
    elif case == 'cancel':
        assert (install / 'cancelled.txt').exists() and not list(work.glob('*/package.zip'))
    elif case in ('tamper','helper','modified','conflict','signature','hash','readonly','downgrade'):
        assert (install / 'failure.txt').exists() and not (work / 'active').exists(), case
    else:
        if (install / 'failure.txt').exists():
            raise RuntimeError((install / 'failure.txt').read_text(encoding='utf8'))
        if case in ('backup', 'apply', 'auto'):
            wait(lambda: (work / 'active').exists())
            recover = work / (work / 'active').read_text() / 'Recover.exe'
            wait(lambda: updater_released(work))
            if case == 'apply':
                interrupted = subprocess.run([recover], env=dict(env, TEST_FAIL='rollback'), timeout=45)
                assert interrupted.returncode == 77
            if case == 'auto':
                run(install / APP, cwd=install)
            else:
                run(recover, cwd=work)
        while not (install / 'boot.txt').exists() and not (case not in ('boot', 'backup', 'apply', 'auto', 'multi') and any(work.glob('*/result.txt'))):
            measure()
        if not (install / 'boot.txt').exists():
            raise RuntimeError(next(work.glob('*/result.txt')).read_text(encoding='utf8'))
    elapsed = time.monotonic() - start
    success = case in ('full', 'delta', 'missing', 'online', 'fallback', 'defer')
    if case in ('online', 'fallback'):
        expected = '差量包' if case == 'online' else '完整包'
        assert expected in (install / 'progress.txt').read_text(encoding='utf8')
    if (install / 'boot.txt').exists():
        assert (install / 'boot.txt').read_text() == data['new' if success else 'old'], case
    if case == 'downgrade':
        success = True
    base = out / Path(data['full' if success else 'base']).stem
    for row in json.loads((base / MANIFEST).read_bytes())['files']:
        file = install / row['path']
        if case == 'modified' and row['path'] == 'README.zh-CN.md':
            assert file.read_bytes() == b'edited'
        else:
            assert file.stat().st_size == row['bytes'] and portable.digest(file) == row['sha256'], row['path']
    assert (base / MANIFEST).read_bytes() == (install / MANIFEST).read_bytes()
    for name, content in expected_user.items():
        assert (install / name).read_bytes() == content, (case, name)
    assert not (work / 'active').exists()
    if case != 'downgrade':
        assert (install / 'licenses/obsolete.txt').exists() != success
    assert (install / 'licenses/added.txt').exists() == (success or case == 'conflict')
    print(case, round(elapsed, 2), 'seconds; inventories and user data verified', flush=True)
    return dict(seconds=elapsed, peak_work_bytes=peak)


if __name__ == '__main__':
    if not __debug__:
        raise RuntimeError('Do not disable upgrade verification assertions')
    parser = argparse.ArgumentParser()
    parser.add_argument('directory', type=Path)
    parser.add_argument('--template', type=Path)
    parser.add_argument('--cases', nargs='+', default=['online', 'fallback', 'cancel', 'defer', 'discard', 'closewaiting', 'badqueue', 'delta', 'full', 'multi', 'boot', 'auto', 'backup', 'apply', 'conflict', 'modified', 'missing', 'helper', 'tamper', 'hash', 'signature', 'readonly', 'downgrade'])
    args = parser.parse_args()
    directory = args.directory.resolve()
    index = directory / 'test.json'
    if args.template:
        directory.mkdir(parents=True, exist_ok=False)
        portable.verify_zip(args.template)
        with tempfile.TemporaryDirectory() as keys:
            ephemeral = Path(keys) / 'ephemeral.dpapi'
            configuration = build(directory, isolate(directory, ephemeral), args.template, ephemeral)
            index.write_text(json.dumps(configuration))
    data = json.loads(index.read_bytes())
    for scenario in args.cases:
        with ExitStack() as handles:
            data.setdefault('timings', {})[scenario] = exercise(directory, data, scenario, handles)
        index.write_text(json.dumps(data, indent=2))
