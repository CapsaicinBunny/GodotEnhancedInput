#!/usr/bin/env bash
# Checks one committed benchmark baseline folder before it is used or committed: every file is listed in SHA256SUMS
# with its checksum, nothing listed is missing, and provenance.txt agrees with the measured.txt it describes. Prints
# each problem and exits 1 on any, so a damaged or edited baseline is never compared with.
#   bash .github/scripts/benchmark-baseline-verify.sh <baseline folder>
set -euo pipefail
dir="${1:?usage: benchmark-baseline-verify.sh <baseline folder>}"
sha256() { if command -v sha256sum > /dev/null; then sha256sum "$@"; else shasum -a 256 "$@"; fi; }
problems=()
for f in SHA256SUMS provenance.txt measured.txt; do
  [[ -s "$dir/$f" ]] || problems+=("$f is missing")
done
if (( ${#problems[@]} == 0 )); then
  listed=$(cut -c67- "$dir/SHA256SUMS" | LC_ALL=C sort)
  present=$(cd "$dir" && find . -type f ! -name SHA256SUMS | sed 's|^\./||' | LC_ALL=C sort)
  while IFS= read -r f; do [[ -n "$f" ]] && problems+=("$f is not listed in SHA256SUMS"); done < <(LC_ALL=C comm -13 <(echo "$listed") <(echo "$present"))
  while IFS= read -r f; do [[ -n "$f" ]] && problems+=("$f is listed in SHA256SUMS but missing"); done < <(LC_ALL=C comm -23 <(echo "$listed") <(echo "$present"))
  while IFS= read -r line; do
    want="${line:0:64}" f="${line:66}"
    [[ -f "$dir/$f" ]] || continue
    got=$(cd "$dir" && sha256 "$f" | cut -c1-64)
    [[ "$got" == "$want" ]] || problems+=("$f does not match its checksum")
  done < "$dir/SHA256SUMS"
  for key in sha tree suite schema configuration engine fixtures os cpu dotnet godot-sdk; do
    stored=$(sed -n "s/^$key=//p" "$dir/measured.txt" | sed -n 1p)
    recorded=$(sed -n "s/^measured-$key=//p" "$dir/provenance.txt" | sed -n 1p)
    [[ "${stored:-(none)}" == "$recorded" ]] || problems+=("provenance.txt says $key=$recorded, measured.txt $key=${stored:-(none)}")
  done
  grep -q '^format=1$' "$dir/provenance.txt" || problems+=("provenance.txt is not format 1")
fi
if (( ${#problems[@]} )); then
  for p in "${problems[@]}"; do echo "$dir: $p"; done
  exit 1
fi
