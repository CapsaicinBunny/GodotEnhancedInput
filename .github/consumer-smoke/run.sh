#!/usr/bin/env bash
# Installs a packaged add-on (the release zip) into a fresh Godot .NET project and runs a C# and a GDScript smoke test
# in it: the project builds with only the add-on's own files, the EnhancedInput autoload loads, an action triggers from
# C# and from GDScript, and a context saved by C# loads in GDScript. Run by the release and weekly workflows.
#   bash .github/consumer-smoke/run.sh <addon zip> <Godot .NET editor binary>
set -euo pipefail
zip=$(realpath "$1")
godot="$2"
here=$(cd "$(dirname "$0")" && pwd)
repo=$(cd "$here/../.." && pwd)
project="${RUNNER_TEMP:-${TMPDIR:-/tmp}}/gei-consumer-smoke"
rm -rf "$project"
mkdir -p "$project"
cp "$here/project.godot" "$here/smoke.tscn" "$here/smoke.gd" "$project/"
cp "$here/CsSmoke.cs.template" "$project/CsSmoke.cs"
sdk=$(sed -nE 's/.*Sdk="Godot\.NET\.Sdk\/([^"]+)".*/\1/p' "$repo/GodotEnhancedInput.csproj" | sed -n 1p)
sed "s/GODOT_SDK_VERSION/$sdk/" "$here/ConsumerSmoke.csproj.template" > "$project/ConsumerSmoke.csproj"
unzip -q "$zip" -d "$project"
for unexpected in addons/godot_enhanced_input_demo GodotEnhancedInput.Tests; do
  if [[ -e "$project/$unexpected" ]]; then echo "::error::The package contains $unexpected."; exit 1; fi
done

dotnet build "$project/ConsumerSmoke.csproj" -c Debug
timeout 300 "$godot" --headless --path "$project" --import
status=0
timeout 120 "$godot" --headless --path "$project" > "$project/smoke.log" 2>&1 || status=$?
cat "$project/smoke.log"
for half in csharp gdscript; do
  if ! grep -q "GEI_CONSUMER_SMOKE PASS $half" "$project/smoke.log"; then
    echo "::error::The $half smoke test in a clean project did not pass (log above)."
    status=1
  fi
done
if grep -nE "SCRIPT ERROR|Unhandled [Ee]xception" "$project/smoke.log"; then
  echo "::error::Errors in the clean project (lines above)."
  status=1
fi
[[ "$status" -eq 0 ]] && echo "Clean-project smoke test: C# and GDScript passed."
exit "$status"
