#!/usr/bin/env bash
# Installs a packaged add-on (the release zip) into a fresh Godot .NET project and runs a C# and a GDScript smoke test
# in it: the project builds with only the add-on's own files, the EnhancedInput autoload loads, an action triggers from
# C# and from GDScript, a context saved by C# loads in GDScript, and resources a released version saved (the newest
# compatibility fixtures) load. Run by the release and weekly workflows.
#   bash .github/consumer-smoke/run.sh <addon zip> <Godot .NET editor binary> [<export templates folder>]
# With an export templates folder (holding version.txt and linux_release.x86_64, as in Godot's .tpz), the project is
# also exported as a Linux release build and the same smoke test runs in the exported game, as a shipped game runs.
set -euo pipefail
zip=$(realpath "$1")
godot="$2"
templates="${3:-}"
here=$(cd "$(dirname "$0")" && pwd)
repo=$(cd "$here/../.." && pwd)
project="${RUNNER_TEMP:-${TMPDIR:-/tmp}}/gei-consumer-smoke"
rm -rf "$project"
mkdir -p "$project"
cp "$here/project.godot" "$here/smoke.tscn" "$here/smoke.gd" "$here/export_presets.cfg" "$project/"
# The resources the newest captured release saved at run time (scripts by path), loaded by smoke.gd; before any
# release is captured (rc.1), the committed current-format fixtures. Newest by version, a pre-release before its
# release (1.0.0-rc.2 < 1.0.0): "-" becomes "~", which sort -V puts first.
all="$repo/GodotEnhancedInput.Tests/Compatibility/Fixtures"
newest=$(find "$all" -mindepth 1 -maxdepth 1 -type d -name '[0-9]*' -printf '%f\n' | sed 's/-/~/g' | sort -V | sed 's/~/-/g' | tail -1)
fixtures="$all/${newest:-current-format}"
if ! compgen -G "$fixtures/resources/*.tres" > /dev/null; then
  echo "::error::No compatibility fixtures in $fixtures."
  exit 1
fi
mkdir -p "$project/fixtures"
cp "$fixtures"/resources/*.tres "$project/fixtures/"
echo "Loading the fixtures of $(basename "$fixtures")."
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
[[ "$status" -eq 0 && -n "$templates" ]] || exit "$status"

# The exported game: the templates go where this Godot looks for them, then a Linux release export runs headless.
version=$(tr -d '[:space:]' < "$templates/version.txt")
data="${XDG_DATA_HOME:-$HOME/.local/share}/godot/export_templates/$version"
mkdir -p "$data"
cp "$templates/version.txt" "$templates/linux_release.x86_64" "$data/"
mkdir -p "$project/export"
# A .NET export publishes the project through its solution, which a project made in the editor has.
dotnet new sln --name ConsumerSmoke --output "$project" --format sln > /dev/null
dotnet sln "$project/ConsumerSmoke.sln" add "$project/ConsumerSmoke.csproj" > /dev/null
# The export must exit with status 0, leave the binary and log no ERROR line (export-gate.sh); its negative control first
# shows that a failing exporter cannot pass.
source "$here/export-gate.sh"
export_gate_negative_control "$project/export-control"
export_game "$project/export.log" "$project/export/smoke.x86_64" \
  timeout 600 "$godot" --headless --path "$project" --export-release "Linux" "$project/export/smoke.x86_64" || exit 1
status=0
timeout 120 "$project/export/smoke.x86_64" --headless > "$project/exported.log" 2>&1 || status=$?
cat "$project/exported.log"
for half in csharp gdscript; do
  if ! grep -q "GEI_CONSUMER_SMOKE PASS $half" "$project/exported.log"; then
    echo "::error::The $half smoke test in the exported game did not pass (log above)."
    status=1
  fi
done
if grep -nE "SCRIPT ERROR|Unhandled [Ee]xception|^ERROR:" "$project/exported.log"; then
  echo "::error::Errors in the exported game (lines above)."
  status=1
fi
[[ "$status" -eq 0 ]] && echo "Exported game: C# and GDScript passed."
exit "$status"
