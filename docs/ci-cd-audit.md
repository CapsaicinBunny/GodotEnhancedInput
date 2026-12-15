# CI/CD audit (issue #60)

**Revision `6de79db` (main, tagged `v1.0.0-alpha.3`) · audited 2026-12-11 · nothing changed**

Scope: the five workflows in `.github/workflows`, `Harness/Compare-RuntimeBenchmarks.ps1`, `Harness/Editor/check-editor-log.sh`,
`Harness/Editor/save_check.gd`, the test project, repository settings (branch protection, Actions permissions, Pages,
releases) and the 23 Actions runs GitHub still holds. Method: read every workflow and script line by line, read the logs,
annotations, job timings and artifacts of the latest complete run of each workflow (PR #61 head `a7568ac`), query the
repository settings through the API, and check build-configuration claims against the Godot.NET.Sdk 4.8.0 sources.

Not done yet: no negative control was executed. Where a finding says a gate *would* pass a broken input, it is read
from the code, and section 5 lists the negative control that should confirm it. Benchmark run 48864162523, named in the
issue, is gone (HTTP 404; the repository holds only 23 runs), so the latest benchmark run 48874147721 stands in for it.

## Overall

The checks that exist mostly propagate failure correctly: the test runner's exit code gates each job, the bash steps run
with `-eo pipefail`, the editor's exit status survives the log check, the benchmark script checks each output file is
non-empty and throws on incomplete results, and the release workflow checks the tag against `plugin.cfg`. The gaps are
around them: **nothing is required before merge or release**, **the release pipeline is broken right now** (alpha.3
has no addon zip and its docs were never published), **performance regressions only warn**, and the benchmark
**baseline differs from the candidate in engine version**, not just in GEI code.

## 1. Inventory

| Workflow | Triggers | Jobs | Time per run (wall) | Permissions | Gates what |
| --- | --- | --- | --- | --- | --- |
| `tests.yml` Tests | PR to main; push to any branch but main | 3 (ubuntu, windows, macos) | 1.5–2.3 min per OS | repo default (read) | 1,543 non-explicit tests + the 27-trace differential corpus, Debug only |
| `editor-smoke.yml` Editor smoke | PR to main; push to **any** branch or tag; manual | 1 (ubuntu) | ~1 min | repo default (read) | Godot 4.8 .NET editor import/open/quit, log scan, saved property layout |
| `runtime-benchmarks.yml` | PR to main, path-filtered; manual | 3 (ubuntu, windows, macos) | 11–12 min per OS | read | Missed same-tick updates, numeric steady-state allocation; timing only warns |
| `docs.yml` Documentation | PR to main; manual; after "Release addon" completes | build (PR) / archive → deploy | ~1.7 min (PR) | read; deploy: pages, id-token | DocFX build and four page-existence checks |
| `release.yml` Release addon | push of `v*` tag; manual (main only) | 1 | <1 min | contents: write | Version/tag consistency, `-c Release` compile |

Per PR push today: Tests and Editor smoke run twice (once for `push`, once for `pull_request`), so one commit makes
6 workflow runs and 11 jobs when addon code changed (head `cb09a20`: Tests ×2, Editor smoke ×2, Documentation,
Runtime benchmarks). Job time per push: about 12 min of tests, 2 min of editor smoke, 2 min of docs and 35 min of
benchmarks. That is the "before" figure for the issue's cost criterion.

Test discovery (from the latest run's log, identical on all three OSes): 1,565 total, 1,543 passed, 22 skipped. The 22
are exactly the 22 `[Fact(Explicit = true)]` tests, so no test is skipped by accident today; nothing checks that number.

## 2. Guarantee map

| Claimed guarantee | Where it runs | Platforms · config | Fails the run? |
| --- | --- | --- | --- |
| Unit and integration tests | Tests › Test | 3 OS · Debug (TOOLS) | Yes (MTP exit code) |
| C# / GDScript parity (`GdscriptParityTests`) | Tests › Test | 3 OS · Debug | Yes |
| Public API snapshot (`PublicApiTests`) | Tests › Test | 3 OS · Debug, so `#if TOOLS` types are in the snapshot | Yes, unless `GEI_WRITE_API=1` is set, which rewrites it and passes |
| Phase 3 differential corpus, 24 seeds + 3 migrations | Tests › Compare the full differential baseline | 3 OS · Debug | Yes; also checks the archive's entry set |
| Golden traces (`Harness/Golden`) | Tests › Test | 3 OS · Debug | Yes |
| Property-based trace fuzzing (`PropertyTraceTests`, explicit) | **Nowhere** | — | — |
| Trace replay (`TraceHarnessTests` explicit case), handle-lifetime spikes | **Nowhere** | — | — |
| Zero missed same-tick input | Benchmarks › Summarize | 3 OS · Debug + `Optimize=true` | Yes, but only on PRs touching the filtered paths |
| No allocation in warmed numeric steady state | Benchmarks › Summarize, and `Numeric_Steady` asserts < 256 B | 3 OS · Debug + Optimize | Yes (both candidate runs > 0 B) · path-filtered |
| No timing regression | Benchmarks › Summarize | 3 OS | **No**: `::warning::` only |
| Editor loads the plugin, quits cleanly, no leaks | Editor smoke | ubuntu · Debug · Godot 4.8-stable | Yes for exit code; log scan has gaps (F8) |
| Saved resources keep their property layout | Editor smoke › save_check.gd | ubuntu | Yes, but passes with zero files (F8) |
| Runtime (exported game) build compiles | Release › Build | ubuntu · `-c Release` | Only at release time, and not the ExportRelease configuration (F7) |
| Packaged addon installs and works in a clean project | **Nowhere** | — | — |
| Docs build and API reference exist | Documentation › build | ubuntu | Yes; no link check, warnings pass |
| Release is built from a verified commit | **Nowhere** | — | — |

## 3. Findings

### P0: correctness gates and the release pipeline

**F1. Nothing is required: `main` has no branch protection and no rulesets.** `GET branches/main/protection` returns
404 "Branch not protected" and `GET rulesets` returns `[]`. `tests.yml`'s header says "main is protected and only
reached via PR … The PR run is the gate", which is not true: anyone with write access can push to main directly, and
a push to main runs no tests (`branches-ignore: [main]`). A PR can also merge with red or pending checks, and without
"require branches to be up to date" the PR's merge-ref result goes stale as main moves. Fix: a ruleset on main that
requires a PR and one aggregate status check (see F9), plus "up to date before merging" or a merge queue.

**F2. Releases are not gated on any verification.** `release.yml` runs no tests, no editor smoke, and does not check
that CI passed for the commit. A `v*` tag pushed from any branch, or a manual run on main, publishes whatever is at
that commit. Fix: run the release from a workflow that first calls the test, editor and package checks
(`workflow_call`) on the exact tag commit, or check the commit's combined status through the API and refuse otherwise.

**F3. `v1.0.0-alpha.3` is published without its addon zip, and its docs were never deployed.** The release was drafted
by hand (created 20:16:21Z, published 20:28:59Z), which created the tag; the tag push then ran "Release addon"
(run 48869250638), which failed at `gh release create` with "a release with the same tag name already exists". The
release has zero assets (alpha.1 and alpha.2 have their zips). Documentation's `workflow_run` job then skipped because
the release run failed (run 48869379923), so the last Pages deployment is still alpha.2 (`4d95fd6`, 2026-12-09).
Fix now: upload the zip to the existing release (or delete the release, keep the tag, and re-run the workflow), then
run Documentation by hand on main. Fix the workflow: if the release exists, `gh release upload` to it instead of
failing; document that releases are made only by the workflow.

**F4. Performance regressions do not fail anything.** The latest benchmark run (48874147721) is green with 6–10
"exceeded the slower baseline by over 10 % in both candidate runs" warnings per OS, among them `numeric steady`
median on ubuntu and `latency [steady motion]` median and P95 on windows and macOS. Warnings are annotations only; the
step summary lists them, but the check is green. The issue requires that a green workflow not imply no regression.
Fix: a separate "performance" status that is neutral/failed when warnings exist, with documented, noise-aware
thresholds and an explicit override (label or dispatch input) for accepted regressions.

**F5. The benchmark baseline is not the same environment as the candidate.** The baseline commit `9a7b04b` builds
against Godot.NET.Sdk **4.8.0-rc.2** and 2dog **4.8.0.228-rc2**; the candidate uses 4.8.0 stable and 2dog 4.8.0.233,
so every comparison folds the engine and SDK change into "GEI change". Only `ArchitectureBaselineTests.cs` and
`LatencyTests.cs` are copied into the baseline worktree; `PerformanceTests.cs` (the Numeric, Structured, XR and
Skeleton fixtures) is the baseline's own copy. It differs from HEAD only by two new non-explicit tests today, but
nothing checks that the measured fixtures match. Both sides are built `-c Debug -p:Optimize=true`, so `TOOLS` code is
compiled in: the numbers are for an editor-configuration build, not an exported game. The issue's "pin a verified
stable-engine baseline" is the fix: rebuild the Phase 3 baseline against 4.8.0 stable (same packages as candidate),
copy every measured fixture file, record package versions in `environment.txt`, and consider ExportRelease builds.

**F6. The benchmark comparator can silently drop results.** In `Compare-RuntimeBenchmarks.ps1` a line that does not
match the expected pattern is skipped (`continue`, line 19), so a value of `NaN`, `∞`, a negative number or a changed
unit disappears without error. If it disappears from all four runs, the workload vanishes from the table; the only
completeness checks are "at least one same-tick result", "exactly four wall-clock cases" and "`numeric steady`
exists". The regression rule tests only `baseline-1 > 0`, not `baseline-2`. The script has no tests. Fix: an
expected-workload manifest per mode, fail on any unparsed result line, validate finite non-negative numbers, and add
Pester tests with malformed, empty, missing-run, NaN/Infinity and zero-baseline fixtures (issue §A).

**F7. The runtime (exported) build is never compiled or tested.** Godot.NET.Sdk 4.8.0 defines only
`Debug;ExportDebug;ExportRelease`. `release.yml` builds `-c Release`, which drops `TOOLS` but keeps
`GodotApiConfiguration=Debug`: it is not what an exported game compiles. 45 addon files use `#if TOOLS` / `#if DEBUG`,
and the tests run only in Debug (TOOLS on), so non-editor code paths are untested. Fix: build `ExportDebug` and
`ExportRelease` on every PR (seconds), and add a clean consumer-project job that extracts the release zip into an
empty Godot project and runs a C# and a GDScript smoke scene (issue §A, §E).

**F8. The editor smoke has likely false negatives.** (Confirm each with a negative control.)
- `check-editor-log.sh` fails on `SCRIPT ERROR`, unhandled exceptions and leaks, but not on Godot's own `ERROR:` lines,
  which is how an addon that fails to load or enable is reported.
- The ".NET started" check passes on any line that contains `dotnet` (`grep -q "dotnet\|…"`), which an editor log
  can contain for reasons other than the .NET runtime starting.
- `save_check.gd` prints `PASS (0 files)` and exits 0 if the demo folder is missing or empty.
- The import step's output is not scanned.
Fix: an allow-list of known `ERROR:` lines instead of a deny-list, match the exact .NET init line, require a minimum
file count, and keep the editor log as an artifact on success too (it is ~kilobytes).

### P1: orchestration, reliability, supply chain

**F9. Duplicate runs and no single gate.** Tests and Editor smoke run for both `push` and `pull_request` on every PR
commit; Editor smoke also runs on every tag push and on pushes to main (run 48869250640 on the alpha.3 tag). Fix:
`push` only for main (post-merge verification) and tags; `pull_request` for branches; one `ci` aggregate job that
`needs` the others and succeeds only if each succeeded or was legitimately skipped, so a path filter can never leave a
required check pending.

**F10. Tests never run on main.** After a merge the merged commit is never tested, so a semantic conflict between two
PRs reaches main untested, and the commit a release is tagged from has no green Tests run of its own. Fix: run the
fast suite on push to main (cheap, ~2 min) or use a merge queue.

**F11. No timeouts on Tests, Documentation or Release.** They default to 360 minutes. Tests hosts a real Godot engine, and
a hang there would hold three runners for six hours. Fix: `timeout-minutes` on every job, 15 for Tests.

**F12. Reproducibility and supply chain.**
- Actions are pinned by tag (`@v4`), not SHA; the repository allows all actions with `sha_pinning_required: false`.
- Every run warns "Node.js 20 is deprecated" for `checkout@v4`, `setup-dotnet@v4`, `upload-artifact@v4`.
- `dotnet-version: '10.0.x'` floats; `xunit.v3 3.*` and `FluentAssertions 6.*` float; there is no
  `packages.lock.json`, so the NuGet cache key (hash of csproj files) does not change when a floating version resolves
  differently, and `restore-keys` restores older stores.
- The Godot editor zip is downloaded on every Editor smoke run without checksum verification.
- No Dependabot (or Renovate) configuration.
Fix: SHA-pin actions with version comments and let Dependabot update them; pin the SDK with a root `global.json`;
pin test packages and enable lock files; verify the Godot download's SHA-512 against the release's `SHA512-SUMS.txt`
and cache it by version.

**F13. Docs publication.**
- `workflow_dispatch: branches: [main]` has no effect (manual dispatch has no branch filter); the `archive` job's `if`
  does the gating.
- Release-triggered and manually dispatched publishes use different concurrency groups (`docs-release` vs
  `docs-refs/heads/main`), so they can deploy in either order.
- Publication depends on Release succeeding, so a failed release silently leaves the site behind (F3).
- `version-site.mjs publish` rebuilds every tag with today's floating .NET SDK.
- The PR build checks four files exist; there is no link check and DocFX warnings pass.
Fix: one concurrency group for both deploy paths, link checking (`docfx build --warningsAsErrors` or a link checker)
on PRs, and a post-release check that `versions.json` on Pages lists the new tag.

**F14. Explicit tests never run in CI.** Property-based fuzzing (`PropertyTraceTests`), the trace replay case and the
handle-lifetime spikes run nowhere; the architecture baselines run only in the path-filtered benchmark job. Fix: a
scheduled (nightly or weekly) full-verification workflow that runs them, with the fuzz seed in the job summary.

**F15. Little evidence is kept.** No test result files (TRX/JUnit) or job summary for Tests, no record of the tested
SHA beyond the run header, the editor log only on failure, and no minimum-test-count check (a discovery bug that
drops to 100 tests stays green). Fix: `--report-trx`, upload results, write a summary with the SHA, counts per OS and
skipped names, and fail if the count drops below a checked-in floor.

**F16. Release robustness.** No retry path (F3), no checksum file, no archive-content check (LICENSE present,
`plugin.cfg` version, no stray files), no artifact attestation. Fix: `sha256sum` asset, a content check step,
`actions/attest-build-provenance`.

### P2: smaller items

- Tests and Editor smoke have no `permissions:` block; they inherit the repository default (read), which is correct
  today but implicit. Declare `contents: read`.
- The benchmark path filter misses `GodotEnhancedInput.csproj`, `Directory.Build.props`, the test csproj and
  `global.json`, so an engine or package bump skips benchmarks.
- Tests with a `GEI_WRITE_*` mode (`WriteDemoResources_WhenRequested` and others) pass without doing anything when the variable is unset, inflating the
  pass count. Harmless, but a write variable set in CI by mistake would turn the API snapshot test into a pass.
- Benchmark artifacts are about 100 KB per OS with the default 90-day retention: cheap; keep them.
- Run 47899725918 (Documentation, queued since 2026-12-07) is the orphaned backend record the issue sends to support.

## 4. What works and should be kept

- `fail-fast: false` matrices; MTP's process exit code as the gate; `--no-build` after one build.
- The differential corpus runs on all three OSes on every PR and checks the archive's entry list, so a dropped trace
  fails.
- ABBA ordering (baseline, candidate, candidate, baseline) on the same runner, one process per workload, separate
  fresh-process and fixed-tier passes, raw outputs uploaded `if: always()`.
- The editor step keeps the editor's exit status separate from the log check and reports a timeout as 124.
- Release: version/tag consistency check, `git archive` with `export-ignore`, `persist-credentials: false`,
  `--verify-tag` on tag runs, prerelease flag from the version.

## 5. Negative controls to run next (issue §A)

Each in a throwaway branch, expected to turn the named check red:

| Break | Expected to fail |
| --- | --- |
| Assert false in one unit test | Tests (3 OS) |
| Edit one event in a corpus trace inside the current corpus archive (`alpha6-7c0e6f1-v4.zip`); delete one entry | Tests › differential |
| Remove a public member | Tests › PublicApi snapshot |
| `--filter-method` typo in the differential step | Tests (MTP exit 8, zero tests) |
| Throw in the plugin's `_EnterTree`; make `plugin.cfg` point to a missing script | Editor smoke (F8 predicts the second passes) |
| Rename the demo folder | Editor smoke › save check (F8 predicts it passes) |
| Add a property line to a demo `.tres` | Editor smoke › save check |
| Emit `NaN µs per tick` from one benchmark; drop one workload | Benchmarks (F6 predicts both pass) |
| Allocate in `numeric steady` | Benchmarks |
| Tag `v9.9.9` with `plugin.cfg` at another version | Release |

## 6. Changes made with this audit

### When each workflow runs

| Workflow | Before | After |
| --- | --- | --- |
| CI (new: Lint + Tests + "CI passed") | — | every push to a PR into main (once); each commit on main (F10); by hand |
| Lint (new), Tests | Tests: every branch push **and** every PR push (twice per PR commit) | called by CI, Release and Weekly; by hand |
| Editor smoke | every push to any branch or tag, and every PR push | PR opened / reopened / marked ready for review; called by Release and Weekly; by hand |
| Runtime benchmarks | every PR push touching the runtime | PR opened / reopened / marked ready for review, touching the runtime; by hand; started by Weekly when a baseline is missing |
| Documentation | every PR push (build), after each Release run (publish), by hand | `v*` tag push (publish); PR touching `docs/**` when ready (check build); by hand |
| Release addon | tag push or by hand; no verification | the same triggers; publishes only after verification (F2) |
| Weekly verification (new) | — | Mondays 05:00 UTC; by hand |
| Clean up Actions (new) | — | by hand only |
| Draft guard (new) | — | whenever CI starts for a pull request into main |

**Clean up Actions** (`cleanup-actions.yml`, script `.github/scripts/Remove-ActionsRuns.ps1`) deletes finished
workflow runs with their logs and artifacts. By default it deletes every finished run except those holding stored
benchmark results (unexpired `benchmark-runs-*`, which later benchmark runs compare with) and those of tagged releases
(run on a tag, or on a commit a tag points to). It never deletes an unfinished run or itself. Options: dry run, older
than N days, only some workflow files, only one result (e.g. cancelled), turn off either keep rule, also delete
caches, and a deletion limit per run for the API rate limit. The job summary lists counts per decision and every run
deleted or kept. Dry-run against the repository on 2026-12-11: 19 of 23 runs would be deleted, the three alpha.3
release runs kept, and the stuck queued run 47899725918 left alone (unfinished; the issue sends it to support).

Per push to an open pull request: 1 workflow run (CI) of 6 jobs (Lint ×2, Tests ×3, CI passed), down from 6 runs
and 11 jobs (about 51 job-minutes down to about 9). Editor smoke and the benchmarks run once per pull request when it is ready, and
again only by hand. Drafts run Lint and Tests only. Trade-off: benchmark and editor results are for the commit the pull
request was readied at; run them by hand after later significant pushes.

### Benchmark baselines: main and the latest release, from stored results

The fixed Phase 3 baseline (`9a7b04b`, built on Godot 4.8.0-rc.2, F5) is gone. A run now measures only one revision,
twice (the pull request's merge result, the branch run from, or a `ref` input), and compares it with **stored**
measurements of two baselines instead of measuring them again:

- **main**: the pull request's base commit (`origin/main` by hand): what this change does.
- **the latest release tag** (highest `v*` version): what changed since the last release. Not compared when it is the
  same code as main.

Every run stores its own two runs as `benchmark-runs-<os>-<git tree hash>` (90 days) when its gates pass, and finds a
baseline by the exact tree of the baseline commit (`GET /actions/artifacts?name=…`). A pull request merged without main
moving leaves main's results behind with no extra run. For main only, when the exact code was never measured, the newest
stored measurement of an older main commit (an ancestor) is used and marked **stale**. When a baseline has no stored
results, the workflow warns, the report lists it under "Baselines without stored results" with the command to measure
it once (`gh workflow run runtime-benchmarks.yml --ref main`, or `… --ref main -f ref=v1.0.0-alpha.3` for a tag; the
input lets tags older than this workflow be measured), and nothing is compared for it.

Compute: about 7-8 minutes per runner (2 runs) instead of about 12 (4 runs, two of them the baseline). Trade-off: the
paired same-runner design is gone. The baseline was measured in an earlier session, possibly on a different CPU model
(GitHub's hosted runners vary), so differences of 10-20 % can be hardware, not code. Every report shows each stored
measurement's run, date, CPU, .NET SDK, Godot.NET.Sdk and a hash of the measurement fixtures, and flags any that differ
from this run. A stored baseline is compared only when its environment matches this run exactly (measurement schema,
configuration, engine, OS, architecture, CPU, cores, .NET SDK, Godot.NET.Sdk and fixtures hash); otherwise it is
skipped and the mismatching keys are listed. For a decision, run `controlled-benchmarks.yml` by hand: a same-runner
ABBA comparison against the latest earlier release tag (or a given commit). It is not part of the release gate.

The comparator now takes the stored side's gates as already checked (missed updates are checked for this run only),
compares workloads only both sides have (new or removed workloads are listed, not failed), and checks this run's gates
alone with `-CandidateOnly` even when no baseline is stored. Tested on the data of run 48874147721 laid out as the
workflow does, covering an exact match, a stale main, a different CPU, a missing release on two platforms, and no
stored baseline at all. The artifact lookups were run against the repository's API.

### Benchmark reporting (issue §D)

- The three platform jobs no longer write nine separate summaries. A **Report (all platforms)** job merges them into
  one job summary: a per-platform status table, a cross-platform table of median change per workload (🟥/🟩/⬜ with
  text percentages, not colour alone), collapsible cross-platform tables for isolated latency, p99 and tiering
  disabled, the biggest regressions and improvements with absolute times, failures, and every measurement per platform.
- It also builds `benchmark-report.html`, uploaded unzipped (`upload-artifact` v7, `archive: false`) so it opens in the
  browser from the run's artifact list; the summary links to it. Tabs: Overview (platform cards, a cross-platform dot
  chart of median change with one marker shape per platform, hotspot tables, correctness gates) and one tab per
  platform with sub-tabs per mode (shared process, isolated latency, tiering disabled): diverging bar charts of median,
  p95 and p99 change with run-range whiskers, ±5 % noise band and ±10 % threshold lines, scaling curves (bindings,
  users), and a table of every run's value. Tabs are CSS and charts are SVG drawn by the script: no JavaScript and no
  external files, so it works wherever the artifact is opened. GitHub job summaries cannot hold tabs or scripts;
  Mermaid's charts were not used because their rendering in job summaries is not documented.
- `Compare-RuntimeBenchmarks.ps1` writes `results.json` per mode (schema 1, every run's values), runs all three modes
  even when one fails, and now **fails on any unreadable result line** (F6: `NaN`, `∞`, another unit). Verified on the
  run 48874147721 data: all 522 real result lines parse; an injected `NaN` line fails with "Unreadable result line".
  The regression rule now requires both baselines to be positive.
- With two baselines, the summary has a cross-platform table per baseline, and each platform tab has two rows of
  sub-tabs, "Against main" and "Against v…", each with the three modes. The Overview adds a "Stored baselines" table
  (run, commit, exact or stale, and the hardware or code notes above).

### One required check, and a ruleset to require it (F1, F10)

`ci.yml` runs Lint and Tests as reusable workflows in one run and ends with **CI passed**, which succeeds only if both
did (a skipped or cancelled check fails it). Require that one check on main: `.github/rulesets/main.json` is a
ruleset that requires a pull request, "CI passed" on an up-to-date branch, and no force pushes or deletion of main.
Applying it is a repository setting, done by the owner:
`gh api -X POST repos/CapsaicinBunny/GodotEnhancedInput/rulesets --input .github/rulesets/main.json`.

### Pull requests stay drafts until an admin marks them ready

Every pull request starts as a draft, and only a repository admin takes it out of draft. GitHub has no setting for
either, so `draft-guard.yml` enforces it on the pull requests themselves and changes no other workflow. When a pull
request is opened ready, reopened ready or marked ready by someone without admin permission (collaborators with write
access included), it is converted back to a draft, with a comment saying why. Who made it ready: the last "ready for
review" in its timeline, or the author when it was opened ready. It runs as a `workflow_run` whenever CI starts for a
pull request (a write token from main, also for forks) and never checks out or runs the pull request's code; the one
zizmor finding this raises is ignored in the file with that reason. It first used `pull_request_target`, which GitHub
blocks by default in public repositories since 2 December 2026 (every run ended in "startup failure").

Converting a pull request to a draft may not be allowed with `GITHUB_TOKEN`. When it is refused, the pull request is
closed instead, with a comment asking to open it again as a draft, so it is never left ready for review. To convert
rather than close, add the `DRAFT_GUARD_TOKEN` secret: a fine-grained token with Pull requests: read and write on this
repository only. Dependabot's pull requests are left alone: GitHub cannot open them as drafts, and the guard gets a
read-only token for them.

### Release gate (F2, F7, F16)

`release.yml` now publishes only after, on the exact commit: the version checks, Lint, Tests (3 OS), Editor smoke, and
a package job that checks the zip's contents (required files, nothing outside `addons/godot_enhanced_input`, no build
output, `plugin.cfg` version) and installs it in a fresh Godot .NET project (`.github/consumer-smoke/run.sh`): the
project builds with only the add-on's files, the autoload loads, an action triggers from C# and from GDScript, and a
context saved by C# loads in GDScript. The release gets the zip, `<zip>.sha256` and a signed build provenance
attestation (`gh attestation verify <zip> --repo CapsaicinBunny/GodotEnhancedInput`). Run locally against Godot
4.8-stable with a zip of HEAD: both halves pass; a negative control (C# binds Enter instead of Space) fails it. The
content check was run on the real zip, a wrong version and a zip with extra files.

### Test results and a minimum count (F15)

Tests run with `--minimum-expected-tests 1500` (exit 9 below it, checked locally) and write CTRF and JUnit reports
(artifact `test-results-<os>`, 14 days). Each Tests job's summary has its counts, failed tests and the explicit tests
not run; CI passed adds a table for every platform; the Linux job lists the phase-in analyzer hits. The local run:
1,555 tests, 1,533 passed, 22 explicit not run.

### Dependencies (F12)

`.github/dependabot.yml`: weekly grouped updates for the SHA-pinned actions and for NuGet, with a 7-day cooldown;
Godot (Godot.NET.Sdk, GodotSharp, 2dog) is excluded as a deliberate upgrade, FluentAssertions stays below 8 (licence).
`xunit.v3` and `FluentAssertions` are pinned (3.2.2, 6.12.2, what `3.*`/`6.*` resolved to), both projects have
`packages.lock.json` (no runtime-specific entries, so one file serves every OS), Tests restore with `--locked-mode`,
and the NuGet cache keys hash the lock files. The Godot editor download (`.github/actions/setup-godot`) is cached per
version and checked against a pinned SHA-512 (the release's own SUMS file only catches corruption).

### Editor smoke checks (F8)

`check-editor-log.sh` now fails on any Godot `ERROR:` / `USER ERROR:` line not matched by
`Harness/Editor/editor-log-allowed.txt` (empty: a clean run printed none on Linux CI or locally on Windows), and on a
missing `.NET: GodotPlugins initialized` line (no longer any line containing "dotnet"). `save_check.gd` fails below 10
files (the demo has 15). Each verified with a negative control. The editor log is uploaded on every run.

### Weekly verification (F14)

`weekly.yml`: Tests and Editor smoke on main; the rotating-seed fuzz test with 2,000 traces per platform and a
different seed range per platform and day (about 5 minutes; 200 took 31 s locally); main's zip in a clean project;
and starts Runtime benchmarks for main or the latest tag when their stored results are missing on a platform or expire
within 14 days.

### Further savings and safeguards

- **Docs-only pull requests skip Tests** (every changed file under `docs/` or a Markdown file, except
  `docs/gdscript.md`, which `GdscriptParityTests` reads). A `changes` job in `ci.yml` decides; "CI passed" accepts the
  skip only for that reason, so the required check still reports. Lint always runs.
- **macOS tests run when a pull request is opened, reopened or marked ready**, on main, in a merge queue and by hand;
  later pushes to a pull request test on Linux and Windows, and drafts never run macOS. `ci.yml` also accepts
  `merge_group`, so a merge queue can be turned on later without changing it (not added to the ruleset: for one
  maintainer, "up to date before merging" does the same job).
- **Benchmark suites**: pull requests run the fast suite (shared process and isolated latency); runs by hand default
  to the full suite, adding the tiering-disabled pass. A mode the stored baseline lacks is shown as not measured, not
  as a failure, and a platform's gates are checked for its own suite.
- **Optional self-hosted benchmark runner**: set the repository variable `BENCHMARK_RUNNER_LABEL` and every benchmark
  run also measures on that machine (stored and compared like the hosted platforms, so its comparisons are always on
  the same hardware); the weekly job keeps its baselines too. A pull request from a fork never runs on it.
- **Docs publish builds only new tags**: each release keeps its built site as `docs-site-<tag>.tar.gz`, later
  publishes reuse it, and "rebuild all" (by hand) builds every tag again. Checked locally: with every tag stored,
  publish builds none and still writes each version's menu.
- **Release notes from `CHANGELOG.md`**: the release fails early without a `## [<version>]` section; the release is
  titled and described from it, with GitHub's list of merged pull requests after
  (`.github/scripts/changelog-section.sh`, tested on the real changelog and a missing version).
- **Pre-commit hook** (`.githooks/pre-commit`, opt in with `git config core.hooksPath .githooks`): staged C# files
  through `dotnet format`, staged workflows through actionlint when installed. Tested with a temporary index.
- **Exact .NET SDK in CI** (`.github/actions/setup-dotnet`, 10.0.405): installs it and writes a `global.json` above the
  workspace and the temp folder, so every build in the job, other revisions' included, uses it; the step fails if not.
  Local builds are unaffected.
- **Retention**: raw benchmark data 30 days (stored baselines keep 90), test reports and editor logs 14.

### Lint (new)

`.github/workflows/lint.yml`, configured in `.editorconfig`, nothing to install:
- **Workflows**: actionlint (with shellcheck) and zizmor, pinned and checksum-verified. Run locally on every workflow:
  both clean after fixing what zizmor found (a checkout keeping its token, a `GITHUB_ENV` write, Dependabot without a
  cooldown); its `self-repository` advice is turned off in `.github/zizmor.yml`.
- **Format**: `dotnet format whitespace --folder --verify-no-changes` (2 s, no restore). `.editorconfig` was tuned to the code's existing style
  (compact initializers and one-line blocks kept), which brought the differences from 1,711 to 93; those 93 were fixed
  in 13 files (whitespace and line breaks only, one real misindent in `InputPrompts.cs`). CSharpier was measured too:
  it would reformat almost every one of the 426 files.
- **Analyzers**: a bug-finding rule set for the plugin (culture-sensitive formatting and comparison, equality,
  exceptions, compiler-accepted mistakes, dispose patterns), built with warnings as errors. CA1305 (72 hits), CA1310
  (26) and CA2231 (1, fixing it adds public `==`/`!=`) are phase-in: reported in annotations and the job summary,
  not failing. The analyzer gate runs in the Tests build (every platform), so the code is built once per platform. Every other rule, and every compiler warning, now fails the build; checked with a negative control
  (`throw new System.Exception` fails with CA2201). CA2213 and CA1001 are left off: 233 hits, all Godot objects the
  scene tree frees.
- **Export builds**: the plugin also compiles in ExportDebug and ExportRelease (F7, compile only).

### Other fixes

- `release.yml`: if the release already exists, it uploads the zip to it instead of failing (F3); timeout added.
- `docs.yml`: runs on the tag itself, one non-cancelling concurrency group for both triggers, checks the pushed tag
  is in `versions.json` and the API page exists (F13).
- Every workflow touched: actions pinned to commit SHAs at their current majors (removes the Node 20 deprecation
  warnings), explicit `permissions: contents: read`, and timeouts on every job (F11, F12 in part).

Still open: applying the ruleset (F1, the owner's step above), F4 (a failing or neutral performance status), and the
trace replay and handle-lifetime explicit tests (need a trace file, or are evidence kept on purpose). Repairing the published alpha.3 release (F3) still needs the zip uploaded once by hand
(`git archive` of the tag, then `gh release upload`): re-running the failed run would use the old workflow file. Its
docs appear once Documentation is run by hand on main after this change is merged.

## 7. Suggested order of work (from the audit)

1. Repair alpha.3 (zip + docs) and make `release.yml` idempotent (F3).
2. Ruleset on main with one required aggregate check; de-duplicate triggers; run the fast suite on main (F1, F9, F10).
3. ExportDebug/ExportRelease builds and the clean consumer-project package test; gate the release on them (F2, F7).
4. Negative controls (section 5); fix the editor log check and save check (F8).
5. Comparator manifest, validation and Pester tests; stable-engine baseline; performance status that is not green
   with warnings (F4–F6). Coordinate with #59 before its final measurement pass.
6. Pinning, lock files, Godot checksum, Dependabot, timeouts, docs concurrency and link check (F11–F13).
7. Nightly full verification, test result artifacts and summaries (F14, F15), then the reporting work in §D.
