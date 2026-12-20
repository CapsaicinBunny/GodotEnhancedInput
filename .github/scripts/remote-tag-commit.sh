#!/usr/bin/env bash
# Prints the commit a tag on GitHub points to, following annotated tags, or nothing when the tag does not exist.
# Any other outcome (a network failure, a rate limit, a server error, an unexpected answer) exits 2, so a caller never
# mistakes "could not ask" for "the tag is absent". The release uses it to check that the tag did not move after the
# version check.
#
#   bash .github/scripts/remote-tag-commit.sh <owner/repo> <tag>        (needs gh and GH_TOKEN)
set -uo pipefail
repo="${1:?usage: remote-tag-commit.sh <owner/repo> <tag>}"
tag="${2:?usage: remote-tag-commit.sh <owner/repo> <tag>}"

# The HTTP status of the answer `gh api -i` printed, or nothing when there was no answer at all.
status_of() { sed -nE '1s/^HTTP\/[0-9.]+ ([0-9]{3}).*/\1/p' <<< "$1"; }

# git/ref/tags/<tag> matches the tag's exact name; commits/<tag> would also resolve a branch of that name, and answers
# 422 rather than 404 for a missing one.
if ! answer=$(gh api -i "repos/$repo/git/ref/tags/$tag" --jq '.object.type + " " + .object.sha' 2>&1); then
    if [[ "$(status_of "$answer")" == 404 ]]; then
        exit 0
    fi
    echo "::error::Could not look up tag $tag on GitHub (no 404, so not known to be absent):" >&2
    printf '%s\n' "$answer" | sed -n '1p;$p' >&2
    exit 2
fi
read -r type sha <<< "$(tail -n 1 <<< "$answer")"
# An annotated tag points to a tag object; follow it (and any tag of a tag) to the commit.
for _ in 1 2 3 4 5; do
    if [[ "$type" == commit && "$sha" =~ ^[0-9a-f]{40}$ ]]; then
        echo "$sha"
        exit 0
    fi
    if [[ "$type" != tag || ! "$sha" =~ ^[0-9a-f]{40}$ ]]; then
        break
    fi
    if ! answer=$(gh api "repos/$repo/git/tags/$sha" --jq '.object.type + " " + .object.sha' 2>&1); then
        echo "::error::Could not read the annotated tag object $sha of $tag: $answer" >&2
        exit 2
    fi
    read -r type sha <<< "$answer"
done
echo "::error::Tag $tag did not resolve to a commit (last answer: $type $sha)." >&2
exit 2
