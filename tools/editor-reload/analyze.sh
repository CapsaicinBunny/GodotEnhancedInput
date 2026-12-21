#!/usr/bin/env bash
# analyze.sh <run dir>: one line per session from its logs.
d="$1"
for log in "$d"/*.pre.log; do
  l=$(basename "$log" .pre.log); full="$d/$l.log"; pl="$d/$l.probe.log"
  reloads=$(grep -c "reload seen" "$pl" 2>/dev/null); notseen=$(grep -c "reload NOT-SEEN" "$pl" 2>/dev/null)
  slow=$(grep -c "taking longer than expected" "$log"); failed=$(grep -c "Failed to unload assemblies" "$log")
  ser=$(grep -c "Failed to serialize delegate" "$log"); dnull=$(grep -c 'delegate_handle.value == nullptr' "$log")
  disc=$(grep -c "Attempt to disconnect a nonexistent" "$log"); recovered=$(grep -c "succeeded after failures" "$log")
  gaveup=$(grep -c "Giving up on assembly reloading" "$log"); nre=$(grep -c "System.NullReferenceException" "$log")
  dk=$(grep -o "docks=[0-9]*" "$pl" | cut -d= -f2 | sort -u | tr '\n' ',')
  o1=$(grep -o "orphans=[0-9]*" "$pl" | head -1 | cut -d= -f2); o2=$(grep -o "orphans=[0-9]*" "$pl" | tail -1 | cut -d= -f2)
  ia=$(grep -o "inspectors_alive=[0-9]*" "$pl" | cut -d= -f2 | sort -n | tail -1); isl=$(grep -o "inspectors_scriptless=[0-9]*" "$pl" | cut -d= -f2 | sort -n | tail -1)
  ia_gt1=$(grep -o "inspectors_alive=[0-9]*" "$pl" | cut -d= -f2 | awk '$1>1' | wc -l)
  gb=$(grep -o "gen_buttons=[0-9-]*" "$pl" | cut -d= -f2 | sort -u | tr '\n' ',')
  pls=$(grep -o "plugins=[0-9]*" "$pl" | cut -d= -f2 | sort -u | tr '\n' ',')
  ts="$d/$l.ts.log"; unload_ms=""
  [[ -f "$ts" ]] && unload_ms=$(awk '/Unloading assembly load context/{t=$1} /unloaded successfully|Failed to unload assemblies\. Possible/{if(t!=""){printf "%s%d", sep, $1-t; sep=","; t=""}}' "$ts")
  fatal=$(grep -m1 -A1 "FATAL" "$full" | tr '\n' ' ' | cut -c1-160)
  echo "$l reloads=$reloads notseen=$notseen unload_slow=$slow unload_failed=$failed recovered=$recovered gave_up=$gaveup nre=$nre docks=$dk delegate_unserializable=$ser delegate_null=$dnull disconnect_fail=$disc orphans=$o1->$o2 inspectors_alive_max=$ia checks_with_2plus_inspectors=$ia_gt1 scriptless_max=$isl gen_buttons=$gb plugins=$pls ${unload_ms:+unload_ms=$unload_ms }${fatal:+FATAL=$fatal}"
done
