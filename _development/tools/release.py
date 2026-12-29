"""Windows release commands. Only UpdateSigner can open a DPAPI key."""
import argparse
import base64
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET

import build_dotnet_portable as portable
import portable_update as updates

ROOT = portable.ROOT
CODE = ROOT / '_internal/dotnet'
PINS = CODE / 'Runtime/Updates/Shared/Verification/PublisherKeys.cs'
RELEASES = ROOT / '_releases'
DEFAULT = 'release-key'


def run(*args, capture=False):
    return subprocess.run(args, cwd=CODE, check=True, stdout=subprocess.PIPE if capture else None,
                          text=True).stdout


def signer(*args, capture=False):
    return run('dotnet', updates.SIGNER, *args, capture=capture)


def storage():
    return Path(os.environ['LOCALAPPDATA']) / 'EndfieldLogs-Enhanced/Signing'


def active():
    path = storage() / 'active.txt'
    return path.read_text(encoding='ascii').strip() if path.exists() else DEFAULT


def key_path(name):
    if not re.fullmatch(r'[a-z0-9][a-z0-9_-]{0,47}', name) or portable.member_path(name).name != name:
        raise ValueError('密钥名称仅接受小写英文、数字、连字符和下划线')
    path = storage() / (name + '.dpapi')
    if path.resolve().is_relative_to(ROOT.resolve()) or path.is_symlink():
        raise ValueError('禁止将签名密钥放在仓库内或使用链接')
    return path


def add_pin(pin):
    raw = PINS.read_bytes()
    if not re.fullmatch(r'[A-Za-z0-9+/]{122}==', pin):
        raise ValueError('公钥格式异常')
    source = raw.decode('utf8')
    declaration = re.search(r'Trusted = \[(.*?)\];', source, re.S)
    if not declaration:
        raise ValueError('无法识别公钥声明')
    if f'"{pin}"' not in declaration[1]:
        newline = '\r\n' if b'\r\n' in raw else '\n'
        head = declaration[1].strip().rstrip(',')
        pins = (head + ',' + newline + '        ' if head else '') + f'"{pin}"'
        updated = source[:declaration.start(1)] + newline + '        ' + pins + newline + '    ' + source[declaration.end(1):]
        PINS.write_bytes(updated.encode('utf8'))


def fingerprint(pin):
    return hashlib.sha256(base64.b64decode(pin, validate=True)).hexdigest()


def initialize(name, rotate):
    path = key_path(name)
    if rotate:
        if name == active() or path.exists():
            raise ValueError('换钥必须使用新名称，旧密钥将保留')
    initialized = 'Trusted = [];' not in PINS.read_text(encoding='utf8')
    if initialized and not rotate:
        if not path.exists():
            raise ValueError('本机缺少已配置的密钥。请从备份恢复，或明确执行 rotate')
        pin = signer('check', path, capture=True).strip()
    else:
        pin = signer('public' if path.exists() else 'generate', path, capture=True).strip()
        add_pin(pin)
    print(f'{name} 公钥 SHA-256 {fingerprint(pin)}')
    if rotate:
        print('新公钥已加入，当前签名密钥保持不变。先用旧密钥发布过渡版，再执行 activate。')


def select(name):
    pin = signer('check', key_path(name), capture=True).strip()
    with tempfile.NamedTemporaryFile(dir=storage(), mode='w', encoding='ascii', delete=False) as f:
        f.write(name)
    os.replace(f.name, storage() / 'active.txt')
    print(f'当前密钥 {name} 公钥 SHA-256 {fingerprint(pin)}')


def previous_zip(version, directory):
    target, stable = updates.version_order(version)
    if not stable:
        return None
    pattern = re.escape(updates.FORMAT['full']).replace(re.escape('{version}'), r'(\d+\.\d+\.\d+)')
    choices = []
    for path in directory.glob('*.zip'):
        match = re.fullmatch(pattern, path.name)
        if not match or not Path(str(path) + '.update.json').is_file():
            continue
        try:
            number, _ = updates.version_order(match[1])
        except ValueError:
            continue
        if number < target:
            choices.append((number, path))
    return max(choices)[1] if choices else None


def package(args):
    version = ET.parse(CODE / 'Directory.Build.props').findtext('.//Version')
    target = args.output.resolve() / Path(updates.FORMAT['full'].format(version=version)).stem
    if any(Path(str(target) + suffix).exists() for suffix in ('', '.zip', '.zip.sha256', '.zip.update.json')):
        raise ValueError('输出已存在，请使用新的 --output 目录')
    key = None
    previous = None
    if not args.unsigned:
        if run('git', 'status', '--porcelain', '--untracked-files=normal', capture=True).strip():
            raise ValueError('正式签名前须确认 Git 工作区干净。未提交构建请使用 --unsigned')
        key = key_path(active())
        signer('check', key, capture=True)
        if not args.full_only:
            previous = args.previous.resolve() if args.previous else previous_zip(version, RELEASES)
            if previous:
                prior = updates.verify_release(previous)
                if prior.get('source_dirty') is not False:
                    raise ValueError('差量基准必须是已签名的正式构建')
    elif args.previous:
        previous = args.previous.resolve()

    options = ['-c', 'Release', '-r', 'win-x64', '--no-restore']
    # WPF can create temporary *_wpftmp.csproj files alongside the real project.
    desktop = ['Desktop/EndfieldLogs.Desktop.csproj', *options, '-p:DebugType=None', '-p:DebugSymbols=false', '-p:PortableAppHost=true']
    target.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=target.parent) as temp:
        app = Path(temp) / 'app'
        native = Path(temp) / 'updater'
        run('dotnet', 'build', *desktop, '-t:Rebuild')
        run('dotnet', 'publish', *desktop, '--self-contained', 'false', '-p:PublishSingleFile=false',
            '-p:PublishTrimmed=false', '-o', app)
        run('dotnet', 'publish', 'Updater', *options, '-o', native)
        command = [sys.executable, '-B', ROOT / '_development/tools/build_dotnet_portable.py',
                   '--publish-directory', app, '--updater', native / 'EndfieldLogs.Updater.exe',
                   '--target', target, '--packages', os.environ['NUGET_PACKAGES']]
        if key:
            command.extend(['--signing-key', key])
        if previous:
            command.extend(['--previous', previous])
        run(*command)
    full = Path(str(target) + '.zip')
    if key:
        updates.verify_release(full)
    print('已生成完整包' + ('和差量包' if previous else '') + '，未上传。')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest='action', required=True)
    for command in ('init', 'status'):
        commands.add_parser(command)
    for command in ('rotate', 'activate'):
        commands.add_parser(command).add_argument('name')
    for command in ('backup', 'restore'):
        item = commands.add_parser(command)
        item.add_argument('file', type=Path)
        item.add_argument('--name')
    commands.add_parser('verify').add_argument('archive', type=Path)
    pack = commands.add_parser('package')
    pack.add_argument('--output', type=Path, default=RELEASES)
    pack.add_argument('--unsigned', action='store_true')
    group = pack.add_mutually_exclusive_group()
    group.add_argument('--previous', type=Path)
    group.add_argument('--full-only', action='store_true')
    args = parser.parse_args()
    os.environ.setdefault('NUGET_PACKAGES', str(ROOT / '.nuget/packages'))
    os.environ.setdefault('DOTNET_CLI_HOME', str(ROOT / '.dotnet-home'))
    if args.action == 'package':
        run('dotnet', 'restore', 'EndfieldLogs.slnx', '--locked-mode')
    if not getattr(args, 'unsigned', False):
        run('dotnet', 'build', 'UpdateSigner', '-c', 'Release', '-p:RestoreLockedMode=true')
    if args.action == 'package':
        package(args)
    elif args.action == 'verify':
        updates.verify_release(args.archive.resolve())
        print('完整包与签名已验证')
    elif args.action == 'activate':
        select(args.name)
    elif args.action in ('init', 'rotate'):
        initialize(getattr(args, 'name', None) or active(), args.action == 'rotate')
    elif args.action == 'status':
        name = active()
        print(f"当前密钥 {name} 公钥 SHA-256 {fingerprint(signer('check', key_path(name), capture=True).strip())}")
    else:
        external = args.file.resolve()
        if external.is_relative_to(ROOT.resolve()) or external.suffix.lower() != '.p8':
            raise ValueError('请使用仓库外的 .p8 文件')
        key = key_path(args.name or active())
        if args.action == 'backup':
            signer('backup', key, external)
        else:
            signer('restore', external, key)
        print('操作成功')


if __name__ == '__main__':
    try:
        main()
    except (ValueError, OSError, subprocess.CalledProcessError) as error:
        raise SystemExit(str(error))
