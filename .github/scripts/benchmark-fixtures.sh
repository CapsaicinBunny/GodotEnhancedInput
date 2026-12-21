#!/usr/bin/env bash
# Copies the current benchmark fixtures (ArchitectureBaselineTests.cs, LatencyTests.cs, PerformanceTests.cs,
# WorkloadBenchmarks.cs) into an older checkout, so both revisions are measured with the same code, and makes them build
# there: each member the fixtures call that has been renamed since gets the name that revision has. Prints the fixtures hash, taken before any
# rename: the same hash the current code's own measurements record, so a stored measurement of an older revision
# compares with one of the current code (runtime-benchmarks.yml checks the hashes match). PerformanceTests.cs used to
# stay the checkout's own, which made every older revision's hash differ and its stored results never comparable.
#   bash .github/scripts/benchmark-fixtures.sh <older checkout>
set -euo pipefail
target="${1:?usage: benchmark-fixtures.sh <older checkout>}"
pipeline="$target/GodotEnhancedInput.Tests/Pipeline"
fixtures=("$pipeline/ArchitectureBaselineTests.cs" "$pipeline/LatencyTests.cs" "$pipeline/PerformanceTests.cs" "$pipeline/WorkloadBenchmarks.cs")
for fixture in ArchitectureBaselineTests.cs LatencyTests.cs PerformanceTests.cs WorkloadBenchmarks.cs; do
  cp "GodotEnhancedInput.Tests/Pipeline/$fixture" "$pipeline/$fixture"
done
cat "${fixtures[@]}" | git hash-object --stdin

# Renamed members the fixtures call: "current older" per line, where older does the same thing under its old name.
# Add a line whenever a rename touches a member these fixtures use.
renames='
ForceRemoveContext RemoveContext
'
while read -r current older; do
  [[ -n "$current" ]] || continue
  if ! grep -rqw -- "$current" "$target/addons/godot_enhanced_input"; then
    echo "The measured revision has $older, not $current: renaming it in the copied fixtures." >&2
    perl -pi -e "s/\\b\\Q$current\\E\\b/$older/g" "${fixtures[@]}"
  fi
done <<< "$renames"
