#!/usr/bin/env bash
# Prints the release run's summary line for its captured compatibility fixtures (#179). Saved formats are kept
# compatible from 1.0.0-rc.1 on (docs/support-policy.md), so only a stable version or a release candidate (-rc.N) is
# committed to GodotEnhancedInput.Tests/Compatibility/Fixtures: version 1 or later, with no pre-release label or one
# starting "rc." (the rule SupportPolicyTests.KeptCompatible applies, which asks for those folders). Every other
# version (alpha, beta, any other label, 0.x) is uploaded for inspection only: a committed pre-release folder would
# be loaded by every later test run as if its format were supported.
#   bash .github/scripts/release-fixture-summary.sh <version>
set -euo pipefail
version="${1:?usage: release-fixture-summary.sh <version>}"
if [[ "$version" =~ ^([0-9]+)\.[0-9]+\.[0-9]+(-([0-9A-Za-z.-]+))?$ ]] && (( BASH_REMATCH[1] >= 1 )) &&
  [[ -z "${BASH_REMATCH[3]}" || "${BASH_REMATCH[3]}" == rc.* ]]; then
  echo "Compatibility fixtures of $version captured: commit the compat-fixtures-$version artifact to GodotEnhancedInput.Tests/Compatibility/Fixtures/$version."
else
  echo "Compatibility fixtures of $version captured for inspection only (artifact compat-fixtures-$version): $version is a pre-release, so do not commit them. Fixtures are committed for release candidates and stable versions only."
fi
