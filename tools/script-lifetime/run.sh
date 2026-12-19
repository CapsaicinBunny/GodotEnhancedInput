#!/usr/bin/env bash
# The official-player gameplay regression for the add-on's workaround for godotengine/godot#109711 (README.md).
# Builds a small game with the add-on exactly as shipped (nothing in the game loads or holds a script), runs ordinary
# gameplay workloads in the official Godot .NET binary, headless, and fails if any run does not finish cleanly.
#   bash tools/script-lifetime/run.sh <Godot .NET binary> [runs per workload] [output folder]
# Environment:
#   ADDON      the add-on folder to build the game with (default: this repository's addons/godot_enhanced_input)
#   WORKLOADS  "workload:gc:operations ..." (default below)
#   EXPECT_RETENTION=0  for a comparison run of a version without the workaround: its absence is not a failure
set -uo pipefail
godot="$1"
runs="${2:-2}"
here=$(cd "$(dirname "$0")" && pwd)
repo=$(cd "$here/../.." && pwd)
out="${3:-${RUNNER_TEMP:-${TMPDIR:-/tmp}}/gei-script-lifetime-logs}"
addon="${ADDON:-$repo/addons/godot_enhanced_input}"
workloads="${WORKLOADS:-profiles:alloc:20000 users:alloc:20000 mixed:alloc:20000 scenes:alloc:3000 users:collect:3000}"
expect_retention="${EXPECT_RETENTION:-1}"
project="${SCRIPT_LIFETIME_PROJECT:-${RUNNER_TEMP:-${TMPDIR:-/tmp}}/gei-script-lifetime-game}"

rm -rf "$project"
mkdir -p "$project/addons" "$out"
cp "$here/game/"*.cs "$here/game/Level.tscn" "$here/game/project.godot" "$project/"
cp -r "$addon" "$project/addons/godot_enhanced_input"
rm -rf "$project/addons/godot_enhanced_input/.godot"
sdk=$(sed -nE 's/.*Sdk="Godot\.NET\.Sdk\/([^"]+)".*/\1/p' "$repo/GodotEnhancedInput.csproj" | sed -n 1p)
sed "s/GODOT_SDK_VERSION/$sdk/" "$here/game/ScriptLifetimeGame.csproj" > "$project/ScriptLifetimeGame.csproj"
if ! dotnet build "$project/ScriptLifetimeGame.csproj" -c Debug > "$out/build.log" 2>&1; then
  cat "$out/build.log"; echo "::error::The script-lifetime game does not build."; exit 1
fi
timeout 600 "$godot" --headless --path "$project" --import > "$out/import.log" 2>&1 || true

signature='Condition "script.is_null()" is true'
failed=0
for spec in $workloads; do
  IFS=: read -r workload gc operations <<< "$spec"
  for n in $(seq 1 "$runs"); do
    log="$out/$workload-$gc-$n.log"
    status=0
    timeout 900 "$godot" --headless --path "$project" -- "$workload" "$gc" "$operations" > "$log" 2>&1 || status=$?
    result=pass
    if grep -qF "$signature" "$log"; then
      result="FAIL: the script.is_null() abort (godotengine/godot#109711) reached the game"
    elif [[ "$status" -ne 0 ]]; then
      result="FAIL: exit $status (124: timed out)"
    elif ! grep -q "^GAME DONE workload=$workload " "$log"; then
      result="FAIL: the game did not finish its workload"
    elif grep -nE "Unhandled [Ee]xception|SCRIPT ERROR|^FATAL|Handle is not initialized" "$log" > /dev/null; then
      result="FAIL: errors in the log"
    elif [[ "$expect_retention" == 1 ]] && ! grep -qE "^GAME DONE .*retention=present holds=[1-9][0-9]* held=[1-9]" "$log"; then
      result="FAIL: the add-on's script retention was not active"
    fi
    progress=$(grep -o 'GAME progress [0-9]*' "$log" | tail -1 | cut -d' ' -f3)
    finished=$(grep -o '^GAME DONE .*elapsedMs=[0-9]*' "$log" | grep -o 'elapsedMs=[0-9]*')
    echo "$workload $gc run=$n exit=$status progress=${progress:-0} ${finished:-unfinished} $result" | tee -a "$out/summary.txt"
    if [[ "$result" != pass ]]; then
      failed=$((failed + 1))
      tail -n 30 "$log"
    fi
  done
done
grep -h -m1 '^GAME start' "$(ls "$out"/*-1.log | head -1)" | sed 's/^/First run: /'
if [[ "$failed" -ne 0 ]]; then
  echo "::error::$failed script-lifetime run(s) failed (summary above; logs in $out)."
  exit 1
fi
echo "Script lifetime: every run of every workload finished cleanly."
