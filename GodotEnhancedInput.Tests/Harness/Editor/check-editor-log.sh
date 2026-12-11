#!/usr/bin/env bash
# Reads the log of a headless editor run (godot -e --headless --verbose --quit-after N) and fails on anything new:
# an exception or script error while the plugin loads, runs or unloads, any Godot ERROR: line not in
# editor-log-allowed.txt (beside this script), an object or resource still held at exit, or no .NET start.
set -u
log="${1:?usage: check-editor-log.sh editor.log}"
here=$(cd "$(dirname "$0")" && pwd)
status=0

if grep -nE "Unhandled [Ee]xception|SCRIPT ERROR|^[[:space:]]*(System|Godot)\.[A-Za-z.]*Exception" "$log"; then
  echo "::error::The editor reported an exception or a script error (lines above)."
  status=1
fi

# Godot's own errors (an add-on script that fails to load, a missing resource) are "ERROR:" lines. Known, harmless ones
# are listed as extended regular expressions, one per line, in editor-log-allowed.txt; everything else fails.
allowed=$(grep -vE '^[[:space:]]*(#|$)' "$here/editor-log-allowed.txt" 2> /dev/null || true)
if [[ -n "$allowed" ]]; then
  errors=$(grep -nE "^(ERROR|USER ERROR):" "$log" | grep -vE -f <(printf '%s\n' "$allowed") || true)
else
  errors=$(grep -nE "^(ERROR|USER ERROR):" "$log" || true)
fi
if [[ -n "$errors" ]]; then
  echo "$errors"
  echo "::error::The editor printed errors (lines above). Fix them, or list a known harmless one in GodotEnhancedInput.Tests/Harness/Editor/editor-log-allowed.txt."
  status=1
fi

if grep -nE "Resource still in use: |^Leaked instance: |leaked at exit|still in use at exit" "$log"; then
  echo "::error::Objects or resources still held when the editor closed (lines above)."
  status=1
fi

if ! grep -q "^\.NET: GodotPlugins initialized" "$log"; then
  echo "::error::The log has no '.NET: GodotPlugins initialized' line: the .NET runtime did not start (was this the .NET editor?)."
  status=1
fi

[ "$status" -eq 0 ] && echo "Editor log: no new errors or leaks."
exit "$status"
