#!/usr/bin/env bash
# Reads the log of a headless editor run (godot -e --headless --verbose --quit-after N) and fails on anything new:
# an exception or script error while the plugin loads, runs or unloads, or an object or resource still held at exit.
set -u
log="${1:?usage: check-editor-log.sh editor.log}"
status=0

if grep -nE "Unhandled [Ee]xception|SCRIPT ERROR|^[[:space:]]*(System|Godot)\.[A-Za-z.]*Exception" "$log"; then
  echo "::error::The editor reported an exception or a script error (lines above)."
  status=1
fi

if grep -nE "Resource still in use: |^Leaked instance: |leaked at exit|still in use at exit" "$log"; then
  echo "::error::Objects or resources still held when the editor closed (lines above)."
  status=1
fi

if ! grep -q "dotnet\|\.NET: GodotPlugins initialized" "$log"; then
  echo "::error::The log shows no .NET start: was this the .NET editor?"
  status=1
fi

[ "$status" -eq 0 ] && echo "Editor log: no new errors or leaks."
exit "$status"
