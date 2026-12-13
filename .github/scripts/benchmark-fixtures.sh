#!/usr/bin/env bash
# Copies the current benchmark fixtures (ArchitectureBaselineTests.cs, LatencyTests.cs) into an older checkout, so both
# revisions are measured with the same code, and makes them build there: each member the fixtures call that has been
# renamed since gets the name that revision has. Prints the fixtures hash (with the checkout's PerformanceTests.cs),
# taken before any rename, so results of an older revision stay comparable with the current code.
#   bash .github/scripts/benchmark-fixtures.sh <older checkout>
set -euo pipefail
target="${1:?usage: benchmark-fixtures.sh <older checkout>}"
pipeline="$target/GodotEnhancedInput.Tests/Pipeline"
fixtures=("$pipeline/ArchitectureBaselineTests.cs" "$pipeline/LatencyTests.cs")
for fixture in ArchitectureBaselineTests.cs LatencyTests.cs; do
  cp "GodotEnhancedInput.Tests/Pipeline/$fixture" "$pipeline/$fixture"
done
cat "${fixtures[@]}" "$pipeline/PerformanceTests.cs" | git hash-object --stdin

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
