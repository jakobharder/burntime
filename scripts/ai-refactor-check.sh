#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
# Reviewed 2026-11-29: repeated runs at 19c4c1eb and an isolated v1.3.2 build
# produced identical reports after removing timing diagnostics.
expected_modern_hash="4411ce43149f3c1636f8aebcb39b0a122290812daf81e44e0f2be966acb8e2d1"
expected_dos_hash="982516646c2328f3e861a8a21377788e0ea7b0eb34ee0cd73e7e7dd0e772065b"
# Daily deaths now release camps immediately. Albert dies on turn 98 and no
# longer collects items on turn 99. Verified against two repeat runs.
expected_amiga_hash="dca7f162261460b2a458f1c824f21f33f0a404964bb9553a46012357252e15d2"
report_hash() {
  # Machine speed can change both timing values and whether diagnostic lines
  # appear. Keep gameplay state, decisions and repeated-attack observations.
  sed -E \
    -e '/^Turn processing performance$/,/^$/d' \
    -e '/ took [0-9]+ ms\.$/d' \
    -e '/slow AI turn [0-9]+ ms:/d' \
    -e '/slow decision planning [0-9]+ ms:/d' \
    -e '/Trading\.AddCandidates took [0-9]+ ms:/d' \
    "$1" | shasum -a 256 | awk '{print $1}'
}

check_profile() {
  local profile="$1"
  local rules="$2"
  local expected="$3"
  local report="$4"

  bash "$repo_root/scripts/ai-simulate.sh" \
    --turns 100 \
    --difficulty hard \
    --rules "$rules" \
    --ai "$profile" \
    --seed 123 \
    --report "$report"

  local actual
  actual="$(report_hash "$report")"
  if [[ "$actual" != "$expected" ]]; then
    echo "$profile AI behavior changed." >&2
    echo "Expected report hash: $expected" >&2
    echo "Actual report hash:   $actual" >&2
    exit 1
  fi
  echo "$profile AI behavior baseline matched: $actual"
}

if [[ "${BASH_SOURCE[0]}" == "$0" ]]; then
  modern_report="$(mktemp "${TMPDIR:-/tmp}/burntime-ai-modern.XXXXXX")"
  dos_report="$(mktemp "${TMPDIR:-/tmp}/burntime-ai-dos.XXXXXX")"
  amiga_report="$(mktemp "${TMPDIR:-/tmp}/burntime-ai-amiga.XXXXXX")"
  trap 'rm -f "$modern_report" "$dos_report" "$amiga_report"' EXIT

  check_profile modern extended "$expected_modern_hash" "$modern_report"
  check_profile dos dos "$expected_dos_hash" "$dos_report"
  check_profile amiga amiga "$expected_amiga_hash" "$amiga_report"
fi
