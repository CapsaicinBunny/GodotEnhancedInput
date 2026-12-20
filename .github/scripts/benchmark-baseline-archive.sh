#!/usr/bin/env bash
# Seals one committed benchmark baseline: writes provenance.txt (the given key=value pairs, then the measured revision,
# environment and measurement configuration copied from the stored measured.txt) and SHA256SUMS, the checksum of every
# file in the folder, which benchmark-baseline-verify.sh checks before a baseline is used.
#   bash .github/scripts/benchmark-baseline-archive.sh <baseline folder> [key=value ...]
set -euo pipefail
dir="${1:?usage: benchmark-baseline-archive.sh <baseline folder> [key=value ...]}"
shift
fail() { echo "::error::$*" >&2; exit 1; }
[[ -s "$dir/measured.txt" ]] || fail "$dir has no measured.txt."
[[ ! -e "$dir/provenance.txt" && ! -e "$dir/SHA256SUMS" ]] || fail "$dir is sealed already."
sha256() { if command -v sha256sum > /dev/null; then sha256sum "$@"; else shasum -a 256 "$@"; fi; }
{
  echo "format=1"
  echo "archived=$(date -u +%Y-%m-%dT%H:%M:%SZ)"
  for pair in "$@"; do
    [[ "$pair" =~ ^[a-z][a-z0-9-]*= ]] || fail "Not a key=value pair: '$pair'."
    printf '%s\n' "$pair"
  done
  # What was measured, where and how (benchmark-compatibility.sh compares these).
  for key in sha tree ref date suite schema configuration engine fixtures stress os arch cpu cores dotnet godot-sdk; do
    value=$(sed -n "s/^$key=//p" "$dir/measured.txt" | sed -n 1p)
    printf 'measured-%s=%s\n' "$key" "${value:-(none)}"
  done
} > "$dir/provenance.txt"
(cd "$dir" && find . -type f ! -name SHA256SUMS | LC_ALL=C sort | sed 's|^\./||' | while IFS= read -r f; do printf '%s  %s\n' "$(sha256 "$f" | cut -c1-64)" "$f"; done) > "$dir.SHA256SUMS"
mv "$dir.SHA256SUMS" "$dir/SHA256SUMS"
