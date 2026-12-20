#!/usr/bin/env bash
# Finds the committed benchmark baseline (GodotEnhancedInput.Tests/BenchmarkBaselines) of exactly one revision on one
# platform, for runtime-benchmarks.yml when that revision has no unexpired stored artifact. Prints the folder, or nothing
# when no baseline of that tree exists for that platform: it never offers another revision or platform instead.
# Of several baselines of the tree, prefers the one measured with the given fixtures hash (the measurement code this
# run uses), then the full suite, then the newest. Every baseline of the tree is verified first: a damaged one fails the
# selection (exit 1) rather than being skipped.
#   bash .github/scripts/benchmark-baseline-select.sh <baselines root> <runner name> <tree> [fixtures hash]
set -euo pipefail
root="${1:?usage: benchmark-baseline-select.sh <root> <runner name> <tree> [fixtures hash]}"
os="${2:?usage: benchmark-baseline-select.sh <root> <runner name> <tree> [fixtures hash]}"
tree="${3:?usage: benchmark-baseline-select.sh <root> <runner name> <tree> [fixtures hash]}"
fixtures="${4-}"
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
[[ -d "$root" ]] || exit 0
best="" best_rank=""
for dir in "$root"/*/"$os"/run-*/; do
  [[ -f "$dir/measured.txt" ]] || continue
  dir="${dir%/}"
  [[ "$(sed -n 's/^tree=//p' "$dir/measured.txt" | sed -n 1p)" == "$tree" ]] || continue
  bash "$here/benchmark-baseline-verify.sh" "$dir" >&2 || { echo "::error::The committed benchmark baseline $dir is damaged." >&2; exit 1; }
  same_fixtures=0 full=0
  [[ -n "$fixtures" && "$(sed -n 's/^fixtures=//p' "$dir/measured.txt")" == "$fixtures" ]] && same_fixtures=1
  [[ "$(sed -n 's/^suite=//p' "$dir/measured.txt")" == full ]] && full=1
  rank="$same_fixtures$full$(sed -n 's/^date=//p' "$dir/measured.txt")"
  if [[ -z "$best" || "$rank" > "$best_rank" ]]; then best="$dir" best_rank="$rank"; fi
done
[[ -z "$best" ]] || printf '%s\n' "$best"
