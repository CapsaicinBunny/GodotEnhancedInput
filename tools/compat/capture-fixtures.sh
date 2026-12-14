#!/usr/bin/env bash
# Captures the compatibility fixtures of a released version: what that version's own code saves.
#
#   tools/compat/capture-fixtures.sh <git ref> [<name>]
#
# Checks <git ref> (a release tag, say v1.0.0-rc.1) out into a temporary worktree, copies the capture code
# (GodotEnhancedInput.Tests/Compatibility/SavedSchema.cs and FixtureCapture.cs) from this checkout into it, builds that
# version's test project, runs FixtureCapture.Capture there, and writes the result to
# GodotEnhancedInput.Tests/Compatibility/Fixtures/<name> (the ref without a leading "v" by default). Commit the folder:
# every test run then loads each file in it with the current code (ReleasedCompatibilityTests, SavedJsonFormatTests).
#
# The release workflow runs this for the tag it publishes; run it by hand to add an older version.
set -euo pipefail

ref="${1:?usage: capture-fixtures.sh <git ref> [<name>]}"
name="${2:-${ref#v}}"
repo="$(git rev-parse --show-toplevel)"
out="$repo/GodotEnhancedInput.Tests/Compatibility/Fixtures/$name"
work="$(mktemp -d)"
trap 'git -C "$repo" worktree remove --force "$work/src" >/dev/null 2>&1 || true; rm -rf "$work"' EXIT

git -C "$repo" worktree add --detach "$work/src" "$ref" >/dev/null
mkdir -p "$work/src/GodotEnhancedInput.Tests/Compatibility"
cp "$repo/GodotEnhancedInput.Tests/Compatibility/SavedSchema.cs" "$repo/GodotEnhancedInput.Tests/Compatibility/FixtureCapture.cs" \
   "$work/src/GodotEnhancedInput.Tests/Compatibility/"
# Only the capture runs there; the version's own fixtures folder (if any) is not needed.
rm -rf "$work/src/GodotEnhancedInput.Tests/Compatibility/Fixtures"

# A captured version is never written over: its folder is immutable once committed (a new capture of the same version
# would silently replace what the tests check). Remove it by hand, in its own reviewed commit, to capture it again.
if [ -e "$out" ]; then
  echo "error: $out already exists; captured fixtures are never overwritten" >&2
  exit 1
fi
dotnet build "$work/src/GodotEnhancedInput.Tests/GodotEnhancedInput.Tests.csproj" -c Debug -v quiet -nologo
mkdir -p "$out"
GEI_CAPTURE_DIR="$out" timeout 600 dotnet run --project "$work/src/GodotEnhancedInput.Tests/GodotEnhancedInput.Tests.csproj" \
    -c Debug --no-build -- --filter-class GodotEnhancedInput.Tests.Compatibility.FixtureCapture

# The files are kept as Godot wrote them; Godot's import cache and the .uid files it may add are not.
find "$out" \( -name '*.import' -o -name '*.uid' \) -delete
{
  echo "version: $name"
  echo "ref: $ref"
  echo "commit: $(git -C "$repo" rev-parse "$ref^{commit}")"
  echo "captured: $(date -u +%Y-%m-%dT%H:%M:%SZ)"
  echo "capture code: $(git -C "$repo" rev-parse HEAD) (SavedSchema.cs, FixtureCapture.cs)"
  echo "godot: $(grep -m1 -o 'Godot.NET.Sdk/[0-9.]*' "$work/src/GodotEnhancedInput.csproj" || echo unknown)"
} > "$out/source.txt"
# Checksums of every file, so a later change to a committed fixture fails the tests (ReleasedCompatibilityTests).
(cd "$out" && find . -type f ! -name SHA256SUMS -print0 | LC_ALL=C sort -z | xargs -0 sha256sum > SHA256SUMS)
echo "Fixtures of $ref written to $out"
