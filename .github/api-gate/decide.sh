#!/usr/bin/env bash
# The report job's decision (tools/ApiGate/README.md, "Reporting"): prints "success" or "failure", a tab, and a short
# reason. It prints success only when every one of these holds, and failure for anything else, including a missing or
# unreadable file:
#   - the judge job finished with result "success" (not failure, cancelled or skipped);
#   - verdict.txt says pass;
#   - binding.txt names this candidate and this trusted commit (the verdict is about this run's inputs);
#   - the trust record on the default branch now is the one the judge read, and so is the approvals branch head (a
#     verdict that is stale because the judge or the approvals changed since is not reported as a pass).
#   decide.sh <judge result> <verdict dir> <candidate> <trusted commit> <current trust record blob> <current approvals head>
set -uo pipefail
result="$1"; dir="$2"; candidate="$3"; trusted="$4"; current_trust="$5"; current_approvals="$6"
fail() { printf 'failure\t%s\n' "$1"; exit 0; }
field() { sed -nE "s/^$1 (.+)\$/\\1/p" "$dir/binding.txt" 2>/dev/null | head -1; }

[[ "$result" == success ]] || fail "The judge did not finish (${result:-no result}); nothing was judged"
[[ -f "$dir/verdict.txt" && -f "$dir/binding.txt" ]] || fail "The judge left no verdict"
[[ "$(field candidate)" == "$candidate" && -n "$candidate" ]] || fail "The verdict is about another candidate"
[[ "$(field trusted)" == "$trusted" && -n "$trusted" ]] || fail "The verdict was made on another trusted commit"
verdict=$(head -1 "$dir/verdict.txt")
if [[ "$verdict" != pass ]]; then
  reason=$(sed -n 2p "$dir/verdict.txt" | cut -c1-120)
  fail "${reason:-The judge refused the candidate}"
fi
[[ "$(field trust-record)" == "$current_trust" && -n "$current_trust" ]] || fail "Stale: the trust record changed since this was judged; re-run the gate"
[[ "$(field approvals)" == "$current_approvals" && -n "$current_approvals" ]] || fail "Stale: the approvals changed since this was judged; re-run the gate"
printf 'success\t%s\n' "No unapproved API difference"
