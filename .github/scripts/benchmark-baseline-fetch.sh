#!/usr/bin/env bash
# Copies the stored measurements of one Runtime benchmarks run (its unexpired benchmark-runs-<os>-<tree> artifacts) into
# the committed-baseline layout, one folder per platform:
#   <out>/<tag or commit-<sha>>/<os>/run-<run id>/   the artifact's files as uploaded (measured.txt, machine.txt, runs/)
#                                                    plus provenance.txt and SHA256SUMS (benchmark-baseline-archive.sh)
# Refuses (exit 1, nothing written for that run) when the run is not a successful Runtime benchmarks run, an artifact is
# expired or its download does not match the digest GitHub recorded, the artifact list is incomplete, or the
# measured commit does not have the tree the artifact is named after. Run by archive-benchmark-baseline.yml; needs the
# GitHub CLI (GH_TOKEN with actions: read) and a full clone (fetch-depth: 0, with tags).
#   bash .github/scripts/benchmark-baseline-fetch.sh <owner/repo> <run id> <out>
set -euo pipefail
repo="${1:?usage: benchmark-baseline-fetch.sh <owner/repo> <run id> <out>}"
run_id="${2:?usage: benchmark-baseline-fetch.sh <owner/repo> <run id> <out>}"
out="${3:?usage: benchmark-baseline-fetch.sh <owner/repo> <run id> <out>}"
fail() { echo "::error::$*" >&2; exit 1; }
[[ "$run_id" =~ ^[0-9]+$ ]] || fail "The run id must be a number, not '$run_id'."
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

run=$(gh api "repos/$repo/actions/runs/$run_id") || fail "Cannot read run $run_id."
path=$(jq -r .path <<< "$run")
conclusion=$(jq -r .conclusion <<< "$run")
[[ "$path" == .github/workflows/runtime-benchmarks.yml ]] || fail "Run $run_id is a run of $path, not of runtime-benchmarks.yml."
[[ "$conclusion" == success ]] || fail "Run $run_id did not succeed ($conclusion): its measurements did not pass their gates."

# One page holds every artifact of a run (a run has at most 4 platforms × 2 artifacts plus the report); anything else is
# an incomplete list.
artifacts=$(gh api "repos/$repo/actions/runs/$run_id/artifacts?per_page=100") || fail "Cannot list the artifacts of run $run_id."
total=$(jq -r .total_count <<< "$artifacts")
listed=$(jq -r '.artifacts | length' <<< "$artifacts")
[[ "$total" =~ ^[0-9]+$ && "$total" == "$listed" ]] || fail "Run $run_id lists $listed of $total artifacts: incomplete."
mapfile -t stored < <(jq -r '.artifacts[] | select(.name | startswith("benchmark-runs-")) | "\(.id) \(.name) \(.expired) \(.digest // "") \(.created_at) \(.expires_at)"' <<< "$artifacts")
(( ${#stored[@]} )) || fail "Run $run_id has no benchmark-runs-* artifacts."

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
for line in "${stored[@]}"; do
  read -r id name expired digest created expires <<< "$line"
  [[ "$expired" == false ]] || fail "$name of run $run_id has expired."
  [[ "$digest" =~ ^sha256:[0-9a-f]{64}$ ]] || fail "$name of run $run_id has no sha256 digest to verify the download with."
  tree="${name##*-}"
  os="${name#benchmark-runs-}"; os="${os%-"$tree"}"
  [[ "$tree" =~ ^[0-9a-f]{40}$ && "$os" =~ ^[A-Za-z0-9._-]+$ ]] || fail "Unexpected artifact name '$name'."
  gh api "repos/$repo/actions/artifacts/$id/zip" > "$work/$id.zip" || fail "Cannot download $name."
  actual="sha256:$(sha256sum "$work/$id.zip" | cut -d' ' -f1)"
  [[ "$actual" == "$digest" ]] || fail "$name: the download ($actual) does not match the recorded digest ($digest)."
  mkdir -p "$work/$id"
  unzip -q "$work/$id.zip" -d "$work/$id"
  measured="$work/$id/measured.txt"
  [[ -s "$measured" ]] || fail "$name has no measured.txt."
  sha=$(sed -n 's/^sha=//p' "$measured" | sed -n 1p)
  [[ "$(sed -n 's/^tree=//p' "$measured" | sed -n 1p)" == "$tree" ]] || fail "$name: measured.txt names another tree than the artifact."
  [[ "$sha" =~ ^[0-9a-f]{40}$ ]] && git cat-file -e "$sha^{commit}" 2> /dev/null || fail "$name: measured commit '$sha' is not in this clone."
  [[ "$(git rev-parse "$sha^{tree}")" == "$tree" ]] || fail "$name: commit $sha does not have tree $tree."
  tags=$(git tag --points-at "$sha" --list 'v*' | paste -sd ' ' -)
  label=$(git tag --points-at "$sha" --list 'v*' --sort=-v:refname | sed -n 1p)
  dest="$out/${label:-commit-$sha}/$os/run-$run_id"
  [[ ! -e "$dest" ]] || fail "$dest exists already."
  mkdir -p "$dest"
  (cd "$work/$id" && cp -R . "$dest/")
  bash "$here/benchmark-baseline-archive.sh" "$dest" \
    "tag=$label" "tags=$tags" "run=$run_id" "run-url=$(jq -r .html_url <<< "$run")" "run-event=$(jq -r .event <<< "$run")" \
    "run-branch=$(jq -r .head_branch <<< "$run")" "run-commit=$(jq -r .head_sha <<< "$run")" "run-created=$(jq -r .created_at <<< "$run")" \
    "artifact=$name" "artifact-id=$id" "artifact-digest=$digest" "artifact-created=$created" "artifact-expires=$expires"
  echo "Archived $name of run $run_id as $dest"
done
