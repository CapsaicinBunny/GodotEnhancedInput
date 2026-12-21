#!/usr/bin/env bash
# Prints why a stored benchmark measurement cannot be compared with this run's, one "<key>: <stored> != <this run>"
# line per difference, and nothing when they compare. Both files are measured.txt as runtime-benchmarks.yml writes it.
# A key missing on either side counts as a difference, so an older or hand-made measurement never compares by default.
#   schema         layout of the stored results
#   configuration  build: Debug-Optimize is the only one measured (a run built without optimization is refused, #117)
#   engine         the 2dog engine package (the Godot build the tests run in)
#   os arch cpu cores   the runner
#   dotnet godot-sdk    the .NET SDK and Godot.NET.Sdk
#   fixtures       hash of the measurement code (ArchitectureBaselineTests.cs, LatencyTests.cs, PerformanceTests.cs, WorkloadBenchmarks.cs)
# The measurement mode (shared process, isolated latency, tiering disabled) is compared per mode by the workflow: a mode
# the stored run did not measure is reported as not measured, never compared with another mode.
#   bash .github/scripts/benchmark-compatibility.sh <stored measured.txt> <this run's measured.txt>
set -euo pipefail
stored="${1:?usage: benchmark-compatibility.sh <stored measured.txt> <this measured.txt>}"
here="${2:?usage: benchmark-compatibility.sh <stored measured.txt> <this measured.txt>}"
for key in schema configuration engine os arch cpu cores dotnet godot-sdk fixtures; do
  a=$(sed -n "s/^$key=//p" "$stored" | sed -n 1p)
  b=$(sed -n "s/^$key=//p" "$here" | sed -n 1p)
  if [[ -z "$a" || -z "$b" || "$a" != "$b" ]]; then
    printf '%s: %s != %s\n' "$key" "${a:-(none)}" "${b:-(none)}"
  fi
done
