#!/usr/bin/env bash
# The export gate of run.sh, in a file of its own so that its negative control can run it with exporters that fail.
#   source .github/consumer-smoke/export-gate.sh
#   export_game <log> <exported binary> <export command...>
# Runs the export command with its output in <log>. The export passes only if the command exits with status 0, the
# binary exists and is executable, and the log has no "ERROR:" line. Otherwise the log is printed, an error annotation
# names the exit status, and the function returns 1. A Godot export that fails can still leave a binary behind, so the
# exit status is never discarded.
export_game() {
  local log="$1" binary="$2"
  shift 2
  local status=0
  "$@" > "$log" 2>&1 || status=$?
  if [[ "$status" -ne 0 || ! -x "$binary" ]] || grep -q "^ERROR:" "$log"; then
    cat "$log"
    echo "::error::The clean project did not export cleanly (export exit status $status; log above)."
    return 1
  fi
}

# The negative control: exporters that fail in each way the gate checks must not pass it. The first exits with an error
# but leaves an executable and a clean log, which the gate passed while it discarded the exit status. Returns 1, with an
# error annotation, if the gate passes any of them. Its output (the expected failures) is not shown.
export_gate_negative_control() {
  local folder="$1"
  mkdir -p "$folder"
  local binary="$folder/control.x86_64"
  local -a exporters=(
    'printf "#!/bin/sh\n" > "$1"; chmod +x "$1"; echo "Export finished."; exit 1'
    'rm -f "$1"; echo "Export finished."; exit 0'
    'printf "#!/bin/sh\n" > "$1"; chmod +x "$1"; echo "ERROR: Cannot export."; exit 0'
  )
  local exporter
  for exporter in "${exporters[@]}"; do
    rm -f "$binary"
    if export_game "$folder/control.log" "$binary" bash -c "$exporter" _ "$binary" > /dev/null; then
      echo "::error::The export gate passed an exporter that failed (negative control: $exporter)."
      return 1
    fi
  done
  rm -f "$binary"
  printf '#!/bin/sh\n' > "$binary"
  chmod +x "$binary"
  if ! export_game "$folder/control.log" "$binary" true > /dev/null; then
    echo "::error::The export gate refused an export that worked (control)."
    return 1
  fi
  echo "Export gate controls: a failing exporter fails the gate (exit status, missing binary, ERROR line); a working one passes."
}
