#!/usr/bin/env bash
# #169: the add-on's signals and script calls in the official Godot .NET player (game/Driver.cs says what it plays).
# Builds the game with the add-on copied in as a game installs it, runs it headless, and reports for every run whether
# any listener lost or misheard a signal, and any engine error, abort, crash or hang (in play or at shutdown).
#   bash tools/signal-lifetime/run.sh <Godot .NET binary> [runs per mode] [output folder]
# Environment:
#   ADDON    the add-on folder to build the game with (default: this repository's addons/godot_enhanced_input)
#   MODES    "gc:frames:players ..." (default below)
#   EXPORT   debug or release: export the game with Godot's official export templates (installed for this Godot) and
#            run the exported game instead of the project in the player
set -uo pipefail
godot="$1"
runs="${2:-3}"
here=$(cd "$(dirname "$0")" && pwd)
repo=$(cd "$here/../.." && pwd)
out="${3:-${TMPDIR:-/tmp}/gei-signal-lifetime-logs}"
addon="${ADDON:-$repo/addons/godot_enhanced_input}"
modes="${MODES:-alloc:6000:4 collect:6000:4}"
project="${SIGNAL_LIFETIME_PROJECT:-${TMPDIR:-/tmp}/gei-signal-lifetime-game}"

rm -rf "$project"
mkdir -p "$project/addons" "$out"
cp "$here/game/"*.cs "$here/game/"*.gd "$here/game/"*.tscn "$here/game/project.godot" "$project/"
cp -r "$addon" "$project/addons/godot_enhanced_input"
rm -rf "$project/addons/godot_enhanced_input/.godot"
sdk=$(sed -nE 's/.*Sdk="Godot\.NET\.Sdk\/([^"]+)".*/\1/p' "$repo/GodotEnhancedInput.csproj" | sed -n 1p)
sed "s/GODOT_SDK_VERSION/$sdk/" "$here/game/SignalLifetimeGame.csproj" > "$project/SignalLifetimeGame.csproj"
if ! dotnet build "$project/SignalLifetimeGame.csproj" -c Debug > "$out/build.log" 2>&1; then
  cat "$out/build.log"; echo "::error::The signal-lifetime game does not build."; exit 1
fi
timeout 600 "$godot" --headless --path "$project" --import > "$out/import.log" 2>&1 || true
run=("$godot" --headless --path "$project")
if [[ -n "${EXPORT:-}" ]]; then
  # An exported game, as a player gets it: the official template, the game's assemblies published next to it.
  cat > "$project/export_presets.cfg" <<'PRESET'
[preset.0]
name="Linux"
platform="Linux"
runnable=true
export_filter="all_resources"
include_filter=""
exclude_filter=""
export_path="export/game.x86_64"

[preset.0.options]
binary_format/architecture="x86_64"
dotnet/include_scripts_content=false
dotnet/include_debug_symbols=true
dotnet/embed_build_outputs=false
PRESET
  mkdir -p "$project/export"
  # Godot's .NET export publishes the game through its solution, named after the project's assembly.
  (cd "$project" && dotnet new sln --format sln -n SignalLifetimeGame > /dev/null && dotnet sln SignalLifetimeGame.sln add SignalLifetimeGame.csproj > /dev/null)
  timeout 900 "$godot" --headless --path "$project" "--export-$EXPORT" Linux "$project/export/game.x86_64" > "$out/export.log" 2>&1 || true
  if [[ ! -x "$project/export/game.x86_64" ]]; then
    cat "$out/export.log"; echo "::error::The signal-lifetime game does not export ($EXPORT)."; exit 1
  fi
  run=("$project/export/game.x86_64" --headless)
fi

failed=0
for spec in $modes; do
  IFS=: read -r gc frames players <<< "$spec"
  for n in $(seq 1 "$runs"); do
    log="$out/$gc-$players-$n.log"
    status=0
    start=$(date +%s.%N)
    timeout 900 "${run[@]}" -- "$gc" "$frames" "$players" > "$log" 2>&1 || status=$?
    end=$(date +%s.%N)
    done_line=$(grep -m1 '^GAME DONE' "$log")
    handle=$(grep -c 'Handle is not initialized' "$log")
    released=$(grep -c 'is_released()' "$log")
    errors=$(grep -cE '^(ERROR|USER ERROR|SCRIPT ERROR):' "$log")
    exceptions=$(grep -cE 'Unhandled [Ee]xception|System\.[A-Za-z]*Exception' "$log")
    result=pass
    if [[ -z "$done_line" ]]; then result="FAIL: did not finish (exit $status)"
    elif [[ "$status" -eq 124 ]]; then result="FAIL: hung at shutdown (finished, then timed out)"
    elif [[ "$status" -ne 0 ]]; then result="FAIL: exit $status"
    elif ! grep -qE ' lost=0 reordered=0 wrong=0 badValues=0 ' <<< "$done_line"; then result="FAIL: a listener lost or misheard a signal"
    elif [[ $((handle + released + errors + exceptions)) -ne 0 ]]; then result="FAIL: engine errors in the log"
    fi
    summary=$(sed -E 's/^GAME DONE //' <<< "${done_line:-unfinished}")
    printf '%s players=%s run=%s exit=%s wallS=%.1f handleErrors=%s isReleased=%s errors=%s exceptions=%s %s | %s\n' \
      "$gc" "$players" "$n" "$status" "$(echo "$end - $start" | bc)" "$handle" "$released" "$errors" "$exceptions" "$summary" "$result" | tee -a "$out/summary.txt"
    if [[ "$result" != pass ]]; then
      failed=$((failed + 1))
      grep -E '^GAME signal' "$log" | grep -v ' ok$'
      grep -m5 -E 'ERROR|Exception|Handle' "$log"
    fi
  done
done
if [[ "$failed" -ne 0 ]]; then
  echo "::error::$failed signal-lifetime run(s) failed (summary above; logs in $out)."
  exit 1
fi
echo "Signal lifetime: every run finished cleanly, and every listener heard every signal."
