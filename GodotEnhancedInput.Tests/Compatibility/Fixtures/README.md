# Compatibility fixtures

One folder per release, written by that release's own code (`tools/compat/capture-fixtures.sh v<version>`; the
release workflow uploads it as the `compat-fixtures-<version>` artifact). Every test run loads every file here with
the current code (ReleasedCompatibilityTests, SavedJsonFormatTests).

The promise starts at 1.0.0-rc.1: files saved by pre-release versions (alphas, betas) are not kept compatible, so
there are no folders before rc.1. Until then the same tests run on what the current code saves.
