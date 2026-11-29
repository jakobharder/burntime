# Apple release delivery

Use the same clean release checkout for packaging, signing, validation, and upload.
The changelog is embedded in the game assembly; editing the Markdown after building
cannot fix an existing package.

Before local iOS/Mac packaging, the release check rejects an `Unreleased` label.
After packaging and signing, it reads `Burntime.Changelog` from the actual game
assembly, including desktop single-file bundles. It never starts the game. Missing,
ambiguous, unfinished, or different embedded notes stop the process.

## Validate and deliver

For either a signed iOS IPA or an exported Mac App Store PKG:

```sh
bash packaging/apple/upload.sh --verify-only /absolute/path/to/Burntime.ipa
```

Review the adjacent `.release-check.json`: it contains the full embedded notes,
package SHA-256, actual version/build metadata, validation results, and checkout
commit. `checkout_commit` identifies the checkout used for comparison; it is not
an assertion that an older package was built from that commit.

With an existing App Store Connect API key configured for Transporter:

```sh
APPLE_API_KEY=KEY_ID APPLE_API_ISSUER=ISSUER_ID \
  bash packaging/apple/upload.sh /absolute/path/to/Burntime.ipa
```

The same command accepts `Burntime.pkg`. It validates that exact file again
immediately before calling Transporter. `APPLE_TRANSPORTER` can override the
installed Transporter executable path. The private API key remains in Transporter's
standard key location; the script does not create credentials or print key contents.

If using the signed-in Transporter GUI instead, run `--verify-only` immediately
before adding the exact file and review its summary. Revalidate after any rebuild,
re-sign, export, or replacement. The repository cannot intercept an arbitrary
manual GUI upload; all scripted App Store deliveries must use this wrapper.

For a standalone inspection (also supports DMG, ZIP, tar.gz, `.app`, and publish
folders):

```sh
python3 scripts/check-release.py --package /absolute/path/to/package
```

IPA/ZIP/tar.gz and single-file executables can be inspected across platforms.
PKG/DMG inspection requires macOS (`pkgutil`/`hdiutil`). All checks require Python
3.11+ and the repository's .NET SDK. No extra Python or NuGet packages are needed.

Source-only preflight and the package-validator regression tests:

```sh
python3 scripts/check-release.py
python3 -m unittest discover -s tests/release -p 'test_*.py'
```
