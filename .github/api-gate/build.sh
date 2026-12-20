#!/usr/bin/env bash
# Builds one revision of the add-on for the API gate (tools/ApiGate/README.md) without running any of its code. Run by
# the unprivileged job of api-gate.yml (no token, no secrets) for the baseline and the candidate alike; the trusted job
# lists the assemblies it makes (metadata only) and checks package.zip against its own git archive of the revision:
#   bash .github/api-gate/build.sh <trusted checkout> <repository with the revision> <commit> <out dir>
# The trusted checkout (the default branch) brings every build file: GodotEnhancedInput.csproj, its lock file, the
# consumer project template and .editorconfig. Only the revision's addons/godot_enhanced_input is taken from it, and a
# build file inside that folder (which could change how the build runs) refuses the revision.
# Both builds are made in every configuration Godot's SDK defines: Debug (the editor, TOOLS defined), ExportDebug and
# ExportRelease (exported games), because #if TOOLS makes their APIs differ.
#   <out>/source/<configuration>/GodotEnhancedInput.dll  the controlled source build (trusted project + the revision's add-on)
#   <out>/package/<configuration>/ConsumerSmoke.dll      the packaged add-on (git archive, as the release packages it) in a clean project
#   (each with the Godot assemblies it was built against beside it)
#   <out>/package.zip, <out>/package.sha256, <out>/addon-tree
set -euo pipefail
trusted=$(realpath "$1")
repo=$(realpath "$2")
commit="$3"
out=$(mkdir -p "$4" && realpath "$4")
work="${RUNNER_TEMP:-${TMPDIR:-/tmp}}/api-gate-$commit"
rm -rf "$work"
mkdir -p "$work"

git -C "$repo" cat-file -e "$commit^{commit}"
git -C "$repo" rev-parse "$commit:addons/godot_enhanced_input" > "$out/addon-tree"

# The package, exactly as release.yml makes it.
git -C "$repo" archive --format=zip --output="$out/package.zip" "$commit" addons/godot_enhanced_input
sha256sum "$out/package.zip" | cut -d' ' -f1 > "$out/package.sha256"

refuse_build_files() {
  local found
  found=$(find "$1" \( -iname '*.props' -o -iname '*.targets' -o -iname '*.csproj' -o -iname '*.sln' -o -iname '*.rsp' \
                       -o -iname 'Directory.Build.*' -o -iname 'Directory.Packages.*' -o -iname '.editorconfig' \
                       -o -iname '*.globalconfig' -o -iname 'global.json' -o -iname 'nuget.config' \) -print)
  if [[ -n "$found" ]]; then
    echo "$found"
    echo "::error::The add-on folder of $commit has build files (above); the API gate builds only with the default branch's."
    exit 1
  fi
}

# 1. The controlled source build: the trusted project with the revision's add-on.
src="$work/source"
mkdir -p "$src/addons"
cp "$trusted/GodotEnhancedInput.csproj" "$trusted/packages.lock.json" "$trusted/project.godot" "$src/"
[[ -f "$trusted/.editorconfig" ]] && cp "$trusted/.editorconfig" "$src/"
unzip -q "$out/package.zip" -d "$src"
refuse_build_files "$src/addons"

# 2. The packaged add-on in a clean consumer project (the consumer smoke test's template), as a game builds it.
pkg="$work/package"
mkdir -p "$pkg"
sdk=$(sed -nE 's/.*Sdk="Godot\.NET\.Sdk\/([^"]+)".*/\1/p' "$trusted/GodotEnhancedInput.csproj" | sed -n 1p)
sed "s/GODOT_SDK_VERSION/$sdk/" "$trusted/.github/consumer-smoke/ConsumerSmoke.csproj.template" > "$pkg/ConsumerSmoke.csproj"
cp "$trusted/.github/consumer-smoke/project.godot" "$pkg/"
unzip -q "$out/package.zip" -d "$pkg"
refuse_build_files "$pkg/addons"

# The trusted lock file is the Debug restore's (Debug alone references GodotSharpEditor). An export configuration
# restores into its own lock file, and every package in it must be one the trusted lock file pins, with the same
# version and content hash.
same_packages() {
  jq -e --slurpfile trusted "$trusted/packages.lock.json" '
    [.dependencies[] | to_entries[] | {key, resolved: .value.resolved, hash: .value.contentHash}] as $mine
    | ([$trusted[0].dependencies[] | to_entries[] | {key, resolved: .value.resolved, hash: .value.contentHash}]) as $pinned
    | ($mine | length) > 0 and all($mine[]; . as $p | any($pinned[]; . == $p))' "$1" > /dev/null
}
for configuration in Debug ExportDebug ExportRelease; do
  if [[ "$configuration" == Debug ]]; then
    dotnet build "$src/GodotEnhancedInput.csproj" -c Debug -p:RestoreLockedMode=true -p:TreatWarningsAsErrors=false -nologo -v:q
  else
    rm -f "$work/$configuration.lock.json"
    dotnet build "$src/GodotEnhancedInput.csproj" -c "$configuration" -p:NuGetLockFilePath="$work/$configuration.lock.json" \
      -p:TreatWarningsAsErrors=false -nologo -v:q
    same_packages "$work/$configuration.lock.json" \
      || { echo "::error::The $configuration restore of $commit resolved packages the trusted lock file does not pin."; exit 1; }
  fi
  dotnet build "$pkg/ConsumerSmoke.csproj" -c "$configuration" -p:TreatWarningsAsErrors=false -nologo -v:q
  dll="$src/.godot/mono/temp/bin/$configuration/GodotEnhancedInput.dll"
  pkgdll="$pkg/.godot/mono/temp/bin/$configuration/ConsumerSmoke.dll"
  [[ -f "$dll" && -f "$pkgdll" ]] || { echo "::error::The $configuration build of $commit made no assembly."; exit 1; }
  mkdir -p "$out/source/$configuration" "$out/package/$configuration"
  cp "$(dirname "$dll")"/*.dll "$out/source/$configuration/"
  cp "$(dirname "$pkgdll")"/*.dll "$out/package/$configuration/"
done
echo "Built $commit (add-on tree $(cat "$out/addon-tree"), package sha256 $(cat "$out/package.sha256"))."
