## Release delivery

Before any release build or delivery, run `python3 scripts/check-release.py`.
An Unreleased label is a release blocker, not an approval question.

Before uploading, inspect the actual final package with
`python3 scripts/check-release.py --package PACKAGE`. Review the generated summary,
including the embedded changelog, version/build, package hash, and checkout commit.
Never substitute a source-only check, an earlier unsigned package, or a previous
summary for validation of the exact file being uploaded. A changed package must
be checked again. A failing check must stop delivery; do not bypass it.

Use `packaging/apple/upload.sh` for scripted App Store delivery and
`packaging/steam/upload.sh` for Steam. For an explicitly requested Transporter GUI
delivery, use the Apple wrapper's `--verify-only` mode on the exact IPA/PKG just
before adding it to Transporter. See `packaging/apple/README.md`.
