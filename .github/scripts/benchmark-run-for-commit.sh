#!/usr/bin/env bash
# Prints the URL of a successful Runtime benchmarks run of <commit>: a run of runtime-benchmarks.yml on that commit that
# finished successfully and stored its measurements of the commit's code on Linux, Windows and macOS (the artifacts
# benchmark-runs-<os>-<the commit's tree>). The release requires one: the stress budgets (a tick of 1000 bindings
# within 5 ms, a frame of 33 events within 16 ms) and the allocation and correctness checks of the benchmarks are
# enforced there, not in the test suite.
#
# Exits 1 when there is no such run (saying how to make one), and 2 when GitHub could not be asked or answered
# something unexpected (a network failure, a rate limit, a server error): the release stops either way, and a caller
# never mistakes "could not ask" for "there is none".
#
#   bash .github/scripts/benchmark-run-for-commit.sh <owner/repo> <commit>        (needs gh and GH_TOKEN with actions: read)
set -uo pipefail
repo="${1:?usage: benchmark-run-for-commit.sh <owner/repo> <commit>}"
commit="${2:?usage: benchmark-run-for-commit.sh <owner/repo> <commit>}"
platforms=(ubuntu-latest windows-latest macos-latest)

if [[ ! "$commit" =~ ^[0-9a-f]{40}$ ]]; then
    echo "::error::Not a full commit SHA: $commit" >&2
    exit 2
fi

# The body of an answer `gh api -i` printed (after the headers), or exit 2 with its status when the call failed.
ask() {
    local answer
    if ! answer=$(gh api -i "$1" --jq "$2" 2>&1); then
        echo "::error::Could not ask GitHub for $1 (status $(sed -nE '1s/^HTTP\/[0-9.]+ ([0-9]{3}).*/\1/p' <<< "$answer")):" >&2
        printf '%s\n' "$answer" | sed -n '1p;$p' >&2
        exit 2
    fi
    if [[ ! "$answer" =~ ^HTTP/[0-9.]+\ 200 ]]; then
        echo "::error::Unexpected answer from GitHub for $1: $(head -n 1 <<< "$answer")" >&2
        exit 2
    fi
    sed '1,/^\r\{0,1\}$/d' <<< "$answer"
}

tree=$(ask "repos/$repo/git/commits/$commit" '.tree.sha') || exit 2
if [[ ! "$tree" =~ ^[0-9a-f]{40}$ ]]; then
    echo "::error::Commit $commit has no readable tree on GitHub (answer: $tree)." >&2
    exit 2
fi

runs=$(ask "repos/$repo/actions/workflows/runtime-benchmarks.yml/runs?head_sha=$commit&status=success&per_page=100" \
    '"\(.total_count)", (.workflow_runs[] | "\(.id) \(.conclusion) \(.head_sha) \(.html_url)")') || exit 2
total=$(head -n 1 <<< "$runs")
if [[ ! "$total" =~ ^[0-9]+$ ]]; then
    echo "::error::Unreadable list of Runtime benchmarks runs: $total" >&2
    exit 2
fi
if (( total > 100 )); then
    echo "::error::$total Runtime benchmarks runs of $commit: more than one page, not read." >&2
    exit 2
fi
while read -r id conclusion head url; do
    [[ -n "${id:-}" ]] || continue
    # Checked again here, whatever the query's filters did.
    [[ "$id" =~ ^[0-9]+$ && "$conclusion" == success && "$head" == "$commit" ]] || continue
    names=$(ask "repos/$repo/actions/runs/$id/artifacts?per_page=100" '"\(.total_count)", (.artifacts[].name)') || exit 2
    count=$(head -n 1 <<< "$names")
    if [[ ! "$count" =~ ^[0-9]+$ ]] || (( count > 100 )); then
        echo "::error::Unreadable artifact list of run $id: $count" >&2
        exit 2
    fi
    missing=()
    for os in "${platforms[@]}"; do
        grep -qxF "benchmark-runs-$os-$tree" <<< "$names" || missing+=("$os")
    done
    if (( ${#missing[@]} == 0 )); then
        echo "$url"
        exit 0
    fi
    echo "::notice::Runtime benchmarks run $url did not measure this commit's code on: ${missing[*]}." >&2
done < <(tail -n +2 <<< "$runs")

echo "::error::No successful Runtime benchmarks run of $commit measured its code on ${platforms[*]}. Run it on this commit and release once it has passed: gh workflow run runtime-benchmarks.yml --ref <the release tag, or main while it is at $commit>" >&2
exit 1
