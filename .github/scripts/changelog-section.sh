#!/usr/bin/env bash
# Prints the CHANGELOG.md section of one version: its title (the text after the dash in "## [1.0.0] — Title") with
# --title, else its body (everything up to the next "## " heading). Fails, with an error annotation, when the version
# has no section or the section is empty, so a release cannot go out without release notes.
#   bash .github/scripts/changelog-section.sh [--title] <version> [CHANGELOG.md]
set -euo pipefail
mode=body
if [[ "${1-}" == --title ]]; then mode=title; shift; fi
version="${1:?usage: changelog-section.sh [--title] <version> [CHANGELOG.md]}"
file="${2:-CHANGELOG.md}"
heading=$(grep -nF "## [$version]" "$file" | grep -E '^[0-9]+:## ' | head -n 1 || true)
if [[ -z "$heading" ]]; then
  echo "::error file=$file::$file has no section for $version (a heading like '## [$version] — Title')." >&2
  exit 1
fi
if [[ "$mode" == title ]]; then
  sed -E 's/^[0-9]+:## \[[^]]*\][[:space:]]*(—|–|-)?[[:space:]]*//' <<< "$heading"
  exit 0
fi
start=${heading%%:*}
body=$(tail -n "+$((start + 1))" "$file" | awk '/^## /{exit} {print}' | sed -e '/./,$!d')
if [[ -z "${body//[[:space:]]/}" ]]; then
  echo "::error file=$file::The $version section of $file is empty." >&2
  exit 1
fi
printf '%s\n' "$body"
