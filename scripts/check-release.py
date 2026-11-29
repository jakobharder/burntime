#!/usr/bin/env python3
"""Fail closed on unfinished or stale embedded patch notes. Never execute game code."""
import argparse
import base64
from contextlib import contextmanager
import hashlib
import json
from pathlib import Path, PurePosixPath
import plistlib
import re
import shutil
import struct
import subprocess
import sys
import tarfile
import tempfile
import zipfile
import zlib

ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / 'resources/Changelog.md'
# .NET apphost marker; bundle layouts: dotnet/runtime Microsoft.NET.HostModel/Bundle.
MARKER = bytes.fromhex('8b1202b96a612038727b930214d7a03213f5b9e6efae3318ee3b2dce24b36aae')
UNRELEASED = re.compile(r'^\s*(?:#{1,6}\s*|[-*+]\s*)?\[?unreleased\]?(?=\s|$|[:(])', re.I | re.M)


def run(*args, **kwargs):
    return subprocess.run([str(a) for a in args], check=True, **kwargs)


def normalize(data):
    return data.decode('utf-8-sig').replace('\r\n', '\n').replace('\r', '\n')


def check_notes(data, label):
    text = normalize(data)
    if not text.strip() or not re.search(r'^##\s+\d', text, re.M):
        raise ValueError(f'{label}: missing release changelog')
    if UNRELEASED.search(text):
        raise ValueError(f'{label}: Unreleased label is forbidden in release packages')
    return text


def digest(path):
    if path.is_dir():
        result = hashlib.sha256()
        for item in sorted(path.rglob('*')):
            result.update(item.relative_to(path).as_posix().encode() + b'\0')
            if item.is_symlink():
                result.update(b'link:' + str(item.readlink()).encode())
            elif item.is_file():
                result.update(bytes.fromhex(digest(item)))
            result.update(b'\0')
        return result.hexdigest()
    with path.open('rb') as file:
        return hashlib.file_digest(file, 'sha256').hexdigest()


def dotnet_string(file):
    length = 0
    for shift in range(0, 35, 7):
        byte = file.read(1)
        if not byte:
            raise ValueError('Truncated bundle string')
        value = byte[0]
        length |= (value & 127) << shift
        if value < 128:
            if length > 65536:
                raise ValueError('Invalid bundle path length')
            data = file.read(length)
            if len(data) != length:
                raise ValueError('Truncated bundle path')
            return data.decode('utf-8')
    raise ValueError('Invalid bundle string')


def bundled_assemblies(path):
    """Read v6 single-file entries, including compressed assemblies, on any host OS."""
    data = path.read_bytes()
    marker = data.find(MARKER)
    if marker < 8:
        raise ValueError(f'{path.name}: missing .NET bundle manifest')
    offset = struct.unpack_from('<q', data, marker - 8)[0]
    if not 0 < offset < len(data):
        raise ValueError('Invalid bundle header offset')
    with path.open('rb') as file:
        file.seek(offset)
        major, minor, count = struct.unpack('<IIi', file.read(12))
        if (major, minor) != (6, 0) or not 0 < count < 100000:
            raise ValueError(f'Unsupported bundle manifest {major}.{minor}')
        dotnet_string(file)
        file.read(40)  # deps/runtimeconfig locations and flags
        result = {}
        for _ in range(count):
            start, size, compressed = struct.unpack('<qqq', file.read(24))
            kind = file.read(1)
            name = dotnet_string(file)
            if name not in ('Burntime.Game.dll', 'Burntime.dll'):
                continue
            stored = compressed or size
            if kind != b'\x01' or name in result or min(start, size, compressed) < 0 or start + stored > offset:
                raise ValueError('Invalid or duplicate game assembly entry')
            body = data[start:start + stored]
            if compressed:
                body = zlib.decompress(body, -15)
            if len(body) != size:
                raise ValueError('Invalid bundled assembly length')
            result[name] = body
        if set(result) != {'Burntime.Game.dll', 'Burntime.dll'}:
            raise ValueError('Bundle must contain exactly one game and main assembly')
        return result


def resource_reader(assembly, scratch):
    project = ROOT / 'scripts/release-resource-reader/ReleaseResourceReader.csproj'
    output = ROOT / 'artifacts/release-check/reader'
    # MSBuild incremental compilation also invalidates an outdated reader.
    run('dotnet', 'build', project, '-c', 'Release', '-o', output,
        '--nologo', '-v', 'quiet', stdout=subprocess.DEVNULL)
    result = scratch / 'resource.json'
    run('dotnet', output / 'ReleaseResourceReader.dll', assembly, result)
    return json.loads(result.read_text())


def inspect_payload(root, scratch):
    apps = list(root.rglob('Burntime.app')) if root.name != 'Burntime.app' else [root]
    if len(apps) > 1:
        raise ValueError('Ambiguous package: multiple Burntime.app bundles')
    app = apps[0] if apps else None
    info = {}
    if app:
        contents = app / 'Contents'
        info = plistlib.loads(((contents if contents.is_dir() else app) / 'Info.plist').read_bytes())
        folder = contents / 'MacOS' if contents.is_dir() else app
    else:
        folder = root
    games = list(folder.rglob('Burntime.Game.dll'))
    mains = list(folder.rglob('Burntime.dll'))
    if games:
        if len(games) != 1 or len(mains) != 1:
            raise ValueError('Ambiguous or missing loose game/main assemblies')
        game, main = games[0], mains[0]
        # Refuse a decoy loose DLL next to the actual single-file application.
        for candidate in (folder / 'Burntime', folder / 'Burntime.exe'):
            if candidate.is_file() and MARKER in candidate.read_bytes():
                raise ValueError('Ambiguous loose assemblies alongside a single-file app')
    else:
        executables = [p for p in folder.rglob('*') if p.is_file() and p.name in ('Burntime', 'Burntime.exe')]
        if len(executables) != 1:
            raise ValueError('Missing or ambiguous Burntime executable')
        assemblies = bundled_assemblies(executables[0])
        game, main = scratch / 'Burntime.Game.dll', scratch / 'Burntime.dll'
        game.write_bytes(assemblies['Burntime.Game.dll'])
        main.write_bytes(assemblies['Burntime.dll'])
    game_info = resource_reader(game, scratch)
    if game_info['name'] != 'Burntime.Game' or not game_info['changelog']:
        raise ValueError('Burntime.Changelog resource is missing from game assembly')
    main_info = resource_reader(main, scratch)
    if main_info['name'] != 'Burntime':
        raise ValueError('Invalid main assembly')
    return base64.b64decode(game_info['changelog'], validate=True), {
        'version': info.get('CFBundleShortVersionString') or main_info['informationalVersion'] or main_info['version'],
        'build': info.get('CFBundleVersion') or main_info['version'],
        'bundle_id': info.get('CFBundleIdentifier'),
        'assembly_informational_version': main_info['informationalVersion'],
    }


def safe_member(name):
    path = PurePosixPath(name.replace('\\', '/'))
    if path.is_absolute() or '..' in path.parts or ':' in name:
        raise ValueError('Unsafe archive member path')
    return path


@contextmanager
def unpack(package, scratch):
    if package.is_dir():
        yield package
    elif package.suffix in ('.zip', '.ipa'):
        target = scratch / 'unpacked'
        target.mkdir()
        with zipfile.ZipFile(package) as archive:
            for item in archive.infolist():
                member = safe_member(item.filename)
                if '__MACOSX' in member.parts:
                    continue
                # No need for game/resource directory symlinks to inspect metadata.
                if (item.external_attr >> 16) & 0o170000 == 0o120000:
                    continue
                archive.extract(item, target)
        yield target
    elif package.name.endswith('.tar.gz'):
        target = scratch / 'unpacked'
        target.mkdir()
        with tarfile.open(package) as archive:
            for item in archive:
                safe_member(item.name)
                if item.isfile():
                    destination = target / item.name
                    destination.parent.mkdir(parents=True, exist_ok=True)
                    with archive.extractfile(item) as source, destination.open('wb') as output:
                        shutil.copyfileobj(source, output)
        yield target
    elif package.suffix == '.pkg':
        target = scratch / 'expanded'
        run('pkgutil', '--expand-full', package, target, stdout=subprocess.DEVNULL)
        yield target
    elif package.suffix == '.dmg':
        target = scratch / 'mount'
        target.mkdir()
        run('hdiutil', 'attach', '-nobrowse', '-readonly', '-mountpoint', target, package,
            stdout=subprocess.DEVNULL)
        try:
            yield target
        finally:
            run('hdiutil', 'detach', target, '-quiet')
    else:
        raise ValueError('Supported packages: IPA, PKG, DMG, ZIP, tar.gz, .app or publish directory')


def validate_package(package, source, summary):
    package = package.resolve(strict=True)
    expected = check_notes(source.read_bytes(), 'source changelog')
    before = digest(package)
    with tempfile.TemporaryDirectory(prefix='burntime-release-check-') as temp:
        scratch = Path(temp)
        with unpack(package, scratch) as root:
            notes, metadata = inspect_payload(root, scratch)
        actual = check_notes(notes, 'embedded changelog')
        if actual != expected:
            raise ValueError('Embedded changelog differs from source; rebuild the package')
    if digest(package) != before:
        raise ValueError('Package changed during validation')
    commit = subprocess.check_output(['git', '-C', str(ROOT), 'rev-parse', 'HEAD'], text=True).strip()
    report = {
        'package': str(package), 'package_sha256': before,
        'checkout_commit': commit, **metadata,
        'changelog_sha256': hashlib.sha256(actual.encode()).hexdigest(),
        'checks': ['source has no Unreleased label', 'embedded resource extracted without running game',
                   'embedded notes have no Unreleased label', 'embedded notes match source',
                   'package unchanged during validation'],
        'changelog': actual,
    }
    summary.parent.mkdir(parents=True, exist_ok=True)
    summary.write_text(json.dumps(report, indent=2) + '\n')
    print(f"PASS: {package.name} — {metadata['version']} ({metadata['build']})")
    print(f'Release summary: {summary}')
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--source', type=Path, default=SOURCE)
    parser.add_argument('--package', type=Path)
    parser.add_argument('--summary', type=Path)
    args = parser.parse_args()
    try:
        if args.package:
            summary = args.summary or Path(str(args.package) + '.release-check.json')
            resolved_summary = summary.resolve()
            if resolved_summary in (args.package.resolve(), args.source.resolve()):
                raise ValueError('Summary must not overwrite the package or source changelog')
            if args.package.is_dir() and resolved_summary.is_relative_to(args.package.resolve()):
                raise ValueError('Summary must be outside the package directory')
            # A failed recheck must not leave a previous PASS report behind.
            if summary.exists():
                summary.unlink()
            validate_package(args.package, args.source, summary)
        else:
            check_notes(args.source.read_bytes(), 'source changelog')
            print('PASS: source release changelog')
        return 0
    except (ValueError, OSError, subprocess.CalledProcessError, zipfile.BadZipFile,
            tarfile.TarError, struct.error, zlib.error) as error:
        print(f'Release check FAILED: {error}', file=sys.stderr)
        return 1


if __name__ == '__main__':
    sys.exit(main())
