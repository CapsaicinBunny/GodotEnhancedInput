#!/usr/bin/env bash
# Watches the engine defect itself, godotengine/godot#109711, with no add-on and nothing held (README.md): the engine/
# project runs in the given Godot .NET binary and either aborts with the defect's own signature (still present) or
# finishes (not reproduced). Anything else (another crash, a timeout, a build failure) is a failure of this check.
#   bash tools/script-lifetime/monitor.sh <Godot .NET binary> [runs] [output folder]
# Exit status: 0 when every run ended in one of the two expected ways; the verdict is the last line.
set -uo pipefail
godot="$1"
runs="${2:-5}"
here=$(cd "$(dirname "$0")" && pwd)
out="${3:-${RUNNER_TEMP:-${TMPDIR:-/tmp}}/gei-script-lifetime-monitor}"
project="${SCRIPT_LIFETIME_MONITOR_PROJECT:-${RUNNER_TEMP:-${TMPDIR:-/tmp}}/gei-script-lifetime-engine}"
rm -rf "$project"
mkdir -p "$project" "$out"
cp "$here/engine/"* "$project/"
if ! dotnet build "$project/ScriptLifetimeMrp.csproj" -c Debug > "$out/build.log" 2>&1; then
  cat "$out/build.log"; echo "::error::The engine reproduction does not build."; exit 1
fi
timeout 600 "$godot" --headless --path "$project" --import > "$out/import.log" 2>&1 || true

present=0; absent=0; unexpected=0
for n in $(seq 1 "$runs"); do
  log="$out/run-$n.log"
  status=0
  timeout 900 "$godot" --headless --path "$project" -- 50000 > "$log" 2>&1 || status=$?
  # The established signature: Godot's own CRASH_COND message, raised in tie_user_managed_to_unmanaged, and the
  # process ended by it (SIGABRT 134 on Linux; on Windows the CRT abort, 3 or 132-134 as the shell reports it).
  if grep -qF 'Condition "script.is_null()" is true' "$log" && grep -q 'tie_user_managed_to_unmanaged' "$log" \
      && [[ "$status" -ne 0 && "$status" -ne 124 ]] && ! grep -q '^MRP DONE' "$log"; then
    kind=present; present=$((present + 1))
  elif [[ "$status" -eq 0 ]] && grep -q '^MRP DONE iterations=50000' "$log" && ! grep -qE '^FATAL|Unhandled [Ee]xception' "$log"; then
    kind=absent; absent=$((absent + 1))
  else
    kind=UNEXPECTED; unexpected=$((unexpected + 1)); tail -n 30 "$log"
  fi
  echo "run=$n exit=$status $kind" | tee -a "$out/summary.txt"
done
grep -h -m1 '^MRP start' "$out/run-1.log"
if [[ "$unexpected" -ne 0 ]]; then
  echo "::error::$unexpected engine-reproduction run(s) ended in an unexpected way (logs in $out): not the known defect."
  exit 1
fi
if [[ "$present" -gt 0 ]]; then
  echo "Verdict: godotengine/godot#109711 still present ($present of $runs runs aborted with its signature)."
else
  echo "::notice::Verdict: godotengine/godot#109711 not reproduced in $runs runs of this Godot. Review whether the add-on's workaround (ScriptRetention) is still needed."
fi
