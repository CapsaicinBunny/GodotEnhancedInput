#!/usr/bin/env bash
# Reads the log of a headless editor run (godot -e --headless --verbose --quit-after N) and fails on anything new:
# an exception or script error while the plugin loads, runs or unloads, or an object or resource still held at exit.
# One is known and only warned about: the InputSource.cs script, held at exit by the empty typed Parts array every
# source makes until the .NET garbage collector frees it (making it lazily changed saved files, so it stays for now).
set -u
log="${1:?usage: check-editor-log.sh editor.log}"
status=0

if grep -nE "Unhandled [Ee]xception|SCRIPT ERROR|^[[:space:]]*(System|Godot)\.[A-Za-z.]*Exception" "$log"; then
  echo "::error::The editor reported an exception or a script error (lines above)."
  status=1
fi

known='res://addons/godot_enhanced_input/Resources/InputSource.cs (CSharpScript)'
in_use=$(grep -E "Resource still in use: " "$log" || true)
other_in_use=$(printf '%s\n' "$in_use" | grep -v -F "$known" | grep -E "." || true)
if [ -n "$other_in_use" ]; then
  printf '%s\n' "$other_in_use"
  echo "::error::Resources still in use at exit, other than the known InputSource.cs (lines above)."
  status=1
fi
if printf '%s\n' "$in_use" | grep -q -F "$known"; then
  echo "::warning::Known: InputSource.cs is still in use at exit (the empty Parts array of each source)."
fi

# Leaked objects: the known one is the InputSource.cs script itself; any other type fails.
other_leaks=$(grep -E "^Leaked instance: " "$log" | grep -vE "^Leaked instance: CSharpScript:" || true)
script_leaks=$(grep -cE "^Leaked instance: CSharpScript:" "$log" || true)
known_count=$(printf '%s\n' "$in_use" | grep -c -F "$known" || true)
if [ -n "$other_leaks" ] || [ "${script_leaks:-0}" -gt "${known_count:-0}" ]; then
  grep -E "^Leaked instance: " "$log"
  echo "::error::Objects leaked at exit, other than the known InputSource.cs script (lines above)."
  status=1
fi

if ! grep -q "dotnet\|\.NET: GodotPlugins initialized" "$log"; then
  echo "::error::The log shows no .NET start: was this the .NET editor?"
  status=1
fi

[ "$status" -eq 0 ] && echo "Editor log: no new errors or leaks."
exit "$status"
