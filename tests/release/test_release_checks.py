"""Exercise real embedded resources, archives, and .NET single-file packages."""
import importlib.util
import json
import os
import tarfile
from pathlib import Path
import platform
import plistlib
import shutil
import subprocess
import tempfile
import unittest
import zipfile

ROOT = Path(__file__).resolve().parents[2]
spec = importlib.util.spec_from_file_location('release_check', ROOT / 'scripts/check-release.py')
check = importlib.util.module_from_spec(spec)
spec.loader.exec_module(check)
NOTES = b'# Test Changelog\n\n## 1.3\n\n### Changes\n\n- Delivered feature with enough space for test variants\n'


class ReleaseChecks(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.temporary = tempfile.TemporaryDirectory()
        cls.addClassCleanup(cls.temporary.cleanup)
        cls.root = Path(cls.temporary.name)
        game = cls.root / 'game'
        app = cls.root / 'app'
        game.mkdir()
        app.mkdir()
        (game / 'Game.csproj').write_text('''<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>
<TargetFramework>net10.0</TargetFramework><AssemblyName>Burntime.Game</AssemblyName>
</PropertyGroup><ItemGroup><EmbeddedResource Include="notes.md" LogicalName="Burntime.Changelog" />
</ItemGroup></Project>''')
        (game / 'notes.md').write_bytes(NOTES)
        (game / 'Game.cs').write_text('public class Game {}')
        (app / 'App.csproj').write_text('''<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>
<TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><AssemblyName>Burntime</AssemblyName>
<Version>1.3.3</Version></PropertyGroup><ItemGroup><ProjectReference Include="../game/Game.csproj" />
</ItemGroup></Project>''')
        # Inspection must never run package code, even when the host OS matches.
        (app / 'Program.cs').write_text('throw new System.Exception("PACKAGE MUST NOT EXECUTE");')
        cls.loose = cls.root / 'loose'
        check.run('dotnet', 'publish', app / 'App.csproj', '-c', 'Release', '-o', cls.loose,
                  '--nologo', '-v', 'quiet')
        rid = ('osx' if platform.system() == 'Darwin' else 'linux') + '-' + (
            'arm64' if platform.machine().lower() in ('arm64', 'aarch64') else 'x64')
        cls.bundles = []
        for compressed in ('false', 'true'):
            target = cls.root / ('bundle-' + compressed)
            check.run('dotnet', 'publish', app / 'App.csproj', '-c', 'Release', '-o', target,
                      '-r', rid, '--self-contained', 'true', '-p:PublishSingleFile=true',
                      '-p:EnableCompressionInSingleFile=' + compressed,
                      '--nologo', '-v', 'quiet')
            cls.bundles.append(target)

    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.work = Path(self.temp.name)
        self.source = self.work / 'Changelog.md'
        self.source.write_bytes(NOTES)
        self.summary = self.work / 'summary.json'

    def loose_package(self, notes=NOTES):
        target = self.work / 'package'
        target.mkdir()
        shutil.copyfile(self.loose / 'Burntime.dll', target / 'Burntime.dll')
        data = (self.loose / 'Burntime.Game.dll').read_bytes()
        self.assertIn(NOTES, data)
        self.assertLessEqual(len(notes), len(NOTES))
        (target / 'Burntime.Game.dll').write_bytes(data.replace(NOTES, notes.ljust(len(NOTES), b' ')))
        return target

    def test_source_rejects_unreleased_markers(self):
        for label in ('### Unreleased', '## [Unreleased]', '### UNRELEASED', '- [unreleased] feature'):
            with self.subTest(label=label), self.assertRaisesRegex(ValueError, 'Unreleased'):
                check.check_notes(b'## 1.3\n' + label.encode(), 'source')

    def test_stale_and_unreleased_embedded_notes_are_rejected(self):
        for name, notes, error in [
            ('unreleased', b'## 1.3\n\n### Unreleased\n\n- feature\n', 'Unreleased'),
            ('stale', NOTES.replace(b'Delivered', b'Different'), 'differs from source'),
        ]:
            with self.subTest(name=name):
                target = self.loose_package(notes)
                with self.assertRaisesRegex(ValueError, error):
                    check.validate_package(target, self.source, self.summary)
                self.assertFalse(self.summary.exists())
                shutil.rmtree(target)

    def test_missing_resource_and_plaintext_decoy_do_not_pass(self):
        target = self.loose_package()
        game = target / 'Burntime.Game.dll'
        game.write_bytes(game.read_bytes().replace(b'Burntime.Changelog', b'Burntime.OtherlogX'))
        (target / 'Changelog.md').write_bytes(NOTES)
        with self.assertRaisesRegex(ValueError, 'resource is missing'):
            check.validate_package(target, self.source, self.summary)

    def test_actual_ipa_is_inspected_and_summary_records_metadata_and_hash(self):
        target = self.loose_package()
        package = self.work / 'release.ipa'
        with zipfile.ZipFile(package, 'w') as archive:
            for file in target.iterdir():
                archive.write(file, 'Payload/Burntime.app/' + file.name)
            archive.writestr('Payload/Burntime.app/Info.plist', plistlib.dumps({
                'CFBundleShortVersionString': '1.3.3', 'CFBundleVersion': '731',
                'CFBundleIdentifier': 'org.burntime'}))
            archive.writestr('__MACOSX/Payload/Burntime.app/._Info.plist', b'AppleDouble')
        report = check.validate_package(package, self.source, self.summary)
        self.assertEqual('731', report['build'])
        self.assertEqual('1.3.3', report['version'])
        self.assertEqual(check.digest(package), report['package_sha256'])
        self.assertEqual(NOTES.decode(), report['changelog'])
        self.assertEqual(40, len(report['checkout_commit']))

    def test_compressed_and_uncompressed_single_file_bundles(self):
        for folder in self.bundles:
            with self.subTest(folder=folder.name):
                package = self.work / (folder.name + '.zip')
                with zipfile.ZipFile(package, 'w') as archive:
                    archive.write(folder / 'Burntime', 'Burntime')
                report = check.validate_package(package, self.source, self.summary)
                self.assertEqual(NOTES.decode(), report['changelog'])

    def test_loose_decoy_beside_real_single_file_bundle_is_rejected(self):
        target = self.loose_package()
        shutil.copyfile(self.bundles[0] / 'Burntime', target / 'Burntime')
        with self.assertRaisesRegex(ValueError, 'Ambiguous loose assemblies'):
            check.validate_package(target, self.source, self.summary)

    def test_zip_traversal_is_rejected(self):
        package = self.work / 'unsafe.zip'
        with zipfile.ZipFile(package, 'w') as archive:
            archive.writestr('../outside', b'no')
        with self.assertRaisesRegex(ValueError, 'Unsafe archive'):
            check.validate_package(package, self.source, self.summary)

    def test_apple_upload_stops_before_transporter_for_bad_embedded_notes(self):
        target = self.loose_package(b'## 1.3\n\n### Unreleased\n\n- feature\n')
        package = self.work / 'bad.ipa'
        with zipfile.ZipFile(package, 'w') as archive:
            for file in target.iterdir():
                archive.write(file, 'Payload/Burntime.app/' + file.name)
            archive.writestr('Payload/Burntime.app/Info.plist', plistlib.dumps({
                'CFBundleShortVersionString': '1.3.3', 'CFBundleVersion': '729'}))
        called = self.work / 'transporter-was-called'
        fake = self.work / 'transporter'
        fake.write_text('#!/bin/sh\ntouch "' + str(called) + '"\n')
        fake.chmod(0o755)
        result = subprocess.run(['bash', str(ROOT / 'packaging/apple/upload.sh'), str(package)],
                                env={**os.environ, 'APPLE_TRANSPORTER': str(fake),
                                     'APPLE_API_KEY': 'test', 'APPLE_API_ISSUER': 'test'},
                                capture_output=True, text=True)
        self.assertNotEqual(0, result.returncode)
        self.assertIn('Unreleased', result.stderr)
        self.assertFalse(called.exists())

    def test_steam_stops_before_staging_for_bad_embedded_notes(self):
        target = self.loose_package(b'## 1.3\n\n### Unreleased\n\n- feature\n')
        windows = self.work / 'windows.zip'
        with zipfile.ZipFile(windows, 'w') as archive:
            for file in target.iterdir():
                archive.write(file, file.name)
        linux = self.work / 'linux.tar.gz'
        with tarfile.open(linux, 'w:gz') as archive:
            for file in target.iterdir():
                archive.add(file, arcname=file.name)
        builder = self.work / 'builder'
        builder.mkdir()
        result = subprocess.run(['bash', str(ROOT / 'packaging/steam/upload.sh'),
                                 '--prepare-only', '--skip-macos', str(builder), str(windows), str(linux)],
                                env={**os.environ, 'STEAM_WINDOWS_DEPOT_ID': '1',
                                     'STEAM_MACOS_DEPOT_ID': '2', 'STEAM_LINUX_DEPOT_ID': '3'},
                                capture_output=True, text=True)
        self.assertNotEqual(0, result.returncode)
        self.assertIn('Unreleased', result.stderr)
        self.assertFalse((builder / 'content').exists())

    def test_summary_cannot_overwrite_source_or_package(self):
        package = self.work / 'untouched.ipa'
        package.write_bytes(b'original package')
        for summary in (self.source, package):
            with self.subTest(summary=summary.name):
                before = summary.read_bytes()
                result = subprocess.run(['python3', str(ROOT / 'scripts/check-release.py'),
                                         '--source', str(self.source), '--package', str(package),
                                         '--summary', str(summary)], capture_output=True)
                self.assertNotEqual(0, result.returncode)
                self.assertEqual(before, summary.read_bytes())

    def test_failed_cli_recheck_removes_old_pass_summary(self):
        self.summary.write_text('{"checks": ["old PASS"]}')
        result = subprocess.run(['python3', str(ROOT / 'scripts/check-release.py'),
                                 '--source', str(self.source), '--package', str(self.work / 'missing.ipa'),
                                 '--summary', str(self.summary)], capture_output=True)
        self.assertNotEqual(0, result.returncode)
        self.assertFalse(self.summary.exists())


if __name__ == '__main__':
    unittest.main()
