#!/usr/bin/env bash
# Issue 180: one editor session. run-session.sh <label> "<steps>" [headless|xvfb]
# Env: GODOT (binary), ADDON (add-on folder), DEMO (demo folder), OUT (log root), EDITOR_TIMEOUT (s)
set -uo pipefail
label="$1"; steps="$2"; mode="${3:-headless}"
here=$(cd "$(dirname "$0")" && pwd)
godot="${GODOT:?}"; addon="${ADDON:-}"; demo="${DEMO:-}"
out="${OUT:-/home/user/e180/runs}"; mkdir -p "$out"
proj=$(mktemp -d /tmp/e180proj.XXXX)
cp -r "$here/${TEMPLATE:-template}/." "$proj/"
mkdir -p "$proj/addons"
[[ -n "$addon" ]] && cp -r "$addon" "$proj/addons/godot_enhanced_input"
[[ -n "$demo" ]] && cp -r "$demo" "$proj/addons/godot_enhanced_input_demo"
rm -rf "$proj/addons/godot_enhanced_input/.godot"
log="$out/$label.log"; plog="$out/$label.probe.log"
if ! dotnet build "$proj/E180Reload.csproj" -c Debug -nologo -v:q > "$out/$label.build.log" 2>&1; then
  echo "$label BUILD-FAILED"; tail -20 "$out/$label.build.log"; exit 2
fi
timeout 300 "$godot" --headless --path "$proj" --import > "$out/$label.import.log" 2>&1 || true
args=(-e --path "$proj" --verbose)
wrap=()
if [[ "$mode" == headless ]]; then args+=(--headless); else wrap=(xvfb-run -a -s "-screen 0 1920x1080x24"); args+=(--rendering-driver opengl3); fi
start=$(date +%s)
GEI_STEPS="$steps" GEI_PROBE_LOG="$plog" timeout --signal=KILL "${EDITOR_TIMEOUT:-900}" "${wrap[@]}" "$godot" "${args[@]}" 2>&1 | python3 -u "$(dirname "$0")/stamp.py" "$log" "$out/$label.ts.log"
status=${PIPESTATUS[0]}
# Godot writes a file opened for WRITE to "<name><NNN>.tmp" and renames it on close, so a killed or aborted editor leaves the .tmp.
if [[ ! -f "$plog" ]]; then tmp=$(ls -t "$plog"*.tmp "$plog"-* 2>/dev/null | head -1); [[ -n "$tmp" ]] && mv "$tmp" "$plog"; fi
dur=$(( $(date +%s) - start ))
pre="$out/$label.pre.log"; awk '/PROBE t=[0-9]* done/{exit} {print}' "$log" > "$pre"
fatal=$(grep -m1 -oE 'FATAL: Condition "[^"]+" is true' "$log" | head -1)
fatal_at=$(grep -A1 -m1 'FATAL:' "$log" | grep -oE 'at: [^ ]+ \([^)]+\)' | head -1)
c_handle=$(grep -c "Handle is not initialized" "$pre")
c_ode=$(grep -v "^PROBE" "$pre" | grep -c "ObjectDisposedException")
c_deleg=$(grep -c "delegate_handle" "$pre")
c_disc=$(grep -c "Attempt to disconnect a nonexistent connection" "$pre")
c_unh=$(grep -cE "Unhandled exception|System\.[A-Za-z]+Exception" "$pre")
c_err=$(grep -c "^ERROR:" "$pre"); grep "^ERROR:\|^WARNING:" "$pre" | sed -E "s/[@0-9]+//g" | sort | uniq -c | sort -rn > "$out/$label.errors.txt"
c_leak=$(grep -cE "Leaked instance" "$log"); orphan_exit=$(grep -c "^Orphan node\|ObjectDB instances leaked" "$log")
done_=$(grep -c "PROBE t=[0-9]* done" "$plog" 2>/dev/null)
notfound=$(grep -c "NOT-FOUND\|NO-DOCK\|NO-BUTTON" "$plog" 2>/dev/null)
steps_done=$(grep -c "PROBE t=[0-9]* step " "$plog" 2>/dev/null)
result=ok
[[ $status -eq 137 ]] && result=HANG-or-KILLED
[[ -n "$fatal" ]] && result="ABORT"
[[ $status -ne 0 && $result == ok ]] && result="EXIT-$status"
[[ "$done_" -eq 0 && $result == ok ]] && result="UNFINISHED"
[[ "${notfound:-0}" -gt 0 && $result == ok ]] && result="STEP-NOT-RUN"
echo "$label mode=$mode result=$result exit=$status dur=${dur}s steps=$steps_done fatal=\"$fatal\" $fatal_at handle=$c_handle ode=$c_ode delegate=$c_deleg disconnect=$c_disc exc=$c_unh errors=$c_err leaks=$c_leak" | tee -a "$out/summary.txt"
rm -rf "$proj"
