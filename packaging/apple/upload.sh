#!/usr/bin/env bash
# Validate the exact signed file immediately before handing it to Transporter.
set -euo pipefail
repo_root="$(cd "$(dirname "$0")/../.." && pwd)"
verify_only=false
if [[ "${1:-}" == --verify-only ]]; then
  verify_only=true
  shift
fi
[[ $# -eq 1 ]] || { echo "Usage: $0 [--verify-only] SIGNED_IPA_OR_PKG" >&2; exit 2; }
package="$(cd "$(dirname "$1")" && pwd)/$(basename "$1")"
case "$package" in
  *.ipa|*.pkg) ;;
  *) echo "Expected a signed App Store IPA or PKG" >&2; exit 2 ;;
esac
python3 "$repo_root/scripts/check-release.py" --package "$package"
if [[ "$verify_only" == true ]]; then
  echo "Validation only; no upload was attempted."
  exit 0
fi
# These identify existing App Store Connect API credentials; the private key
# stays in Transporter's standard private_keys location. Never log key contents.
: "${APPLE_API_KEY:?Set the existing App Store Connect API key ID}"
: "${APPLE_API_ISSUER:?Set the existing App Store Connect API issuer ID}"
transporter="${APPLE_TRANSPORTER:-/Applications/Transporter.app/Contents/itms/bin/iTMSTransporter}"
[[ -x "$transporter" ]] || { echo "Set APPLE_TRANSPORTER to iTMSTransporter" >&2; exit 1; }
exec "$transporter" -m upload -assetFile "$package" \
  -apiKey "$APPLE_API_KEY" -apiIssuer "$APPLE_API_ISSUER"
