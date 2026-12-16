# Alpha 6 recovery, Step 8: closure report

Step 8 (advanced testing and verification) on `recovery/alpha-6`, from `ff5c9b0a` (Step 7 closed) under the owner's
Step 8 implementation terms. Nothing is pushed: the remote branch is still at `ff5c9b0a`, and the commits below
fast-forward it. Evidence tables are in [`alpha6-step8-audit/`](alpha6-step8-audit/).

## 1. Head and commits

Final head: the commit that adds this report, after `5c888188`. Production code changed only in W1, W2 and W3 (four
files under `addons/`). Every other commit changes tests or documentation.

| Commit | What | Provenance |
|---|---|---|
| `f55e4f79` | **W3**: every evaluation window (binding, action, structured, priming) closes in a `finally`. | New (D5). |
| `a79275ca` | **W1**: saved JSON is written with `"\n"` line breaks on every OS. No fixture regenerated. | New (D3). |
| `5c574350` | **W2**: a read-only save target is replaced without leaving a `.old` file, or is refused untouched (`FileNoPermission`). | New (D4). |
| `eebfe4b5` | Scenario and regression tests (12 files). | PR 99, with `5b41b670`'s adaptations; `InputSourcePathFuzzTests` from `12e15df2`. |
| `2ba4397d` | Mutation-killer tests (`Mutation/`, `ModeTests`). | PR 99. |
| `2fb8ff74` | API tier rules the snapshots cannot see. The two known-mistake lists are empty because the head fixed both. | PR 99. |
| `d0bc4867` | Assertion strengthening of older tests. | PR 99: `347c2f6b`, `8368dcca` (except `ContextHandleTests`), `e88df59d`, `29cf8843`, `0c253e5c`. |
| `7de015ac` | **A**: positive controls for six negative-only input tests; the demo's binding count. | New. |
| `21be1d1d` | **R2**: the `KnownDefects/` category (#153 to #158); six suspected bugs that are fixed become ordinary tests. | New; suspects from PR 99. |
| `c63251a3`, `cbcff91c` | **B, C, D**: the trace harness expansion (section 3). | New. |
| `d215c3e6` | **E**: gameplay scenarios, a lifecycle bound, known defect #159. | New. |
| `ce54988c` | Killers for the mutation sample's survivors; three more classes in the parity check (D8). | New; one test from archived PR 100 (`539edd36`). |
| `c4e29c3e` | **D10**: two players cannot share one keyboard (documented; #160). | New. |
| `5c407508`, `5c888188` | The trace replay tool uses each trace's own properties; the test README. | New. |

**Windows fixes.** At `ff5c9b0a` the suite failed 4 times on Windows: W1 twice, W2 once and W3 once (order-dependent).
All four now pass. Each fix has regression tests that fail without it: CRLF input still reads and is written back with
LF; a line break inside a saved string is kept; a read-only target is replaced cleanly, or kept read-only when the
replacement fails; exceptions that are not refused, out of each kind of stage, leave no evaluation window open.

## 2. Recovered, rejected and consolidated tests (D1, D8)

- **Recovered:** PR 99's approved tests, file by file. The original `ApiTiers` test in `ApiCleanupCoverageTests` is
  kept beside the moved one, because the moved version drops four of its checks.
- **Not applied:** PR 99's six consolidation commits. Equivalence was not mutation-verified, so the existing tests stay.
- **Rejected (D1):** the World harness, the reference model, the alpha fixtures, PR 100's production changes and
  PR 101's diagnostic numbering. `DiagnosticCodeTests` needs that unapproved API.
- **Replaced:** `GdscriptSuspectedBugTests` became the individual review in section 5.
- **Recovered with D8:** `Types_NameEveryGameplayClassAGameHolds` (archived PR 100). It found four gameplay classes
  outside the parity check:
  - `InputUserOptions` and `InputUserSettings` have every form, and now join the check.
  - `RebindCapture` joins too: its `Result` maps to `is_applied`, as its `[ScriptBind]` says.
  - `TouchLayoutRoot` is left out as **awaiting an owner decision**: `Apply`, `Capture`, `Controls` and
    `HandleEditEvent` have no script form (`[IgnoreMember]`), so a GDScript game cannot capture an edited layout.
- **Deferred (D8):** `TheDocs_NameEveryCSharpOnlyMember`.

## 3. Scenarios, properties and the corpus

**Trace harness (B, C, D).**
- New operations: pad reconnection, device transfer, binding selection, a binding fault and consuming a buffered
  activation. Pad buttons and axes belong to their pad's user.
- A second, "rich" scenario adds the following. Each has an independent property:
  - consuming contexts above independent ones;
  - a mouse button; two pads on one action;
  - a fault-injecting modifier, keyed per user;
  - a buffered action.
- The properties:
  1. Independent actions ignore consuming contexts.
  2. A plain press starts its action once.
  3. A pad's button reaches only that pad's user.
  4. Context priority takes Space from jump.
  5. A faulted binding gives nothing.
  6. A buffered press is consumed once.
  7. Recording replays the same (D), compared per action because no contract fixes event order across actions within
     one step.
- Each property fails on a hand-made violation.
- Seeds: 12 fixed rich seeds. The rotating runs (D11, run locally, 200 seeds each) pass for the standard and the rich
  scenario.
- **Pinned corpus:** `Harness/Regressions`, eight traces, each with a note saying what it pins. The pinned test now
  fails if the folder is missing or empty. The opt-in `ReplayTraceFile` tool replays all eight clean.
- The harness found one bug in its own buffer oracle, fixed in `cbcff91c`. It found no plugin defect.

**Gameplay scenarios (E).**
- Keys, pad and mouse in one tick.
- 256 actions active at once.
- A user closed during dispatch, on Started and on Triggered.
- Long frames full of input.
- Contexts, chords, hand-back, callbacks and a reassigned pad together.
- A failing pose owner hands over while an independent key action goes on.
- A lifecycle bound: 200 create and close cycles leave no Godot objects and under 1 MB of managed memory. It catches a
  planted leak.

## 4. Mutation (section 8.6)

**Archive.** Of the 299 archived specs, 136 have archived results. Of the 163 without results:
- 135 are applicable at the head;
- 13 are ambiguous (their anchor matches more than once or has moved);
- 15 are obsolete.

Per-spec classes are in `alpha6-step8-audit/mutation-archive-classes.tsv`.

**Sample run** on `d215c3e6`: 54 mutants, fast pass then the full suite for every survivor
(`mutation-sample.tsv`).

| Group | Mutants | Result |
|---|---|---|
| Never run before (sample of the 135) | 43 | 35 killed; 1 detected by timeout (C01: replay never advances); **7 genuine survivors** |
| PR 99 killer targets (the 3 ambiguous anchors not run) | 9 | 9 killed: the recovered killers work |
| Planted parity bugs | 2 | P01 killed; **P02 survived** |

**Survivors.** All eight were genuine gaps, not equivalent mutants. Each now has a test in
`Mutation/DeviceSchemeMutationTests`, checked to fail with its mutant applied:

| Mutant | What survived |
|---|---|
| D02 | A player given pads also used other pads. |
| D07 | A returning pad matched by model despite a serial. |
| D12 | `PreviousIndex` was not −1 when a pad came back where it was. |
| D21 | Two shared routes could both poll the InputMap. |
| H14 | An aimed effect outlived the pad leaving a standalone player. |
| S02 | A toggled action cut by a scheme switch ended with the wrong reason. |
| S08 | `AutoSwitchModes = false` was ignored. |
| P02 | A GDScript pose's `angular_velocity` was read from the wrong key. |

**Not reachable:** P16 and P17 stay equivalent because `ActionState.Reset()` has no caller (D13, #161). No
performance-only or integrity mutants were in the sample.

## 5. Known defects and the issue inventory

**Known-defect category (D2).** `KnownDefects/` is explicit-only. Each test names its issue and the approved contract
it holds to, and all eight fail today, as they should:

| Issue | Defect |
|---|---|
| #153 | Freeing the host neither ends the backend's attachment nor disconnects its devices (2 tests). |
| #154 | Under `RespectGui`, an event the backend takes still reaches a user. |
| #155 | Adding a connected device again raises a second connection. |
| #156 | An injection into an action in no context is not replayed. |
| #157 | Step 7 residual: polled InputMap press. |
| #158 | Step 7 residual: the live stream throws out of process. |
| #159 | A `BufferTrigger` press outlives its window within a long frame (found by scenario E). |

**Filed in Step 8:** #153 to #161, labelled `bug` or `enhancement`, with no milestones. #160 and #161 record D10 and D13
for Beta 1.

**Reviewed, not defects:** `RebindCaptured` on a refused capture (documented), `@1:x` (valid grammar),
`AsOptionIndex` (internal; `AsInt` is strict and covered), and auto-switched schemes on replay (a documented
limitation).

**Owner corrections applied:**
- #128: recursion is bounded; the nested macro double step stays in Beta 1.
- #133: both parts are corrected.
- #135: recovered.
- #136: the mechanism is removed; `WakeFrameClaimDependents` has no reference left.
- #131: corrected locally; CI verification is separate.
- #112: the unsafe replacement is corrected; durability is deferred.
- #152: see section 7.

No issue was closed, and no milestone or PR was changed.

## 6. Parity and PascalCase (D9)

- At the head, `ScriptSurface.txt` lists 130 script-reachable PascalCase methods: 89 virtual and 41 native.
  None is unclassified.
- PR 101's figure of 419 predates the Step 4 classification. Its test, run against the head, reaches 11 methods. The
  only one that escapes is `CouchCoop.Leave`, in the `samples/couch_coop` sample rather than the plugin.
- No new unintended exposure. PR 101's test is not recovered.
- Planted parity bug P02 showed that pose dictionaries were not round-tripped with an angular velocity; that is now
  covered.

## 7. Results

| Check | Windows (local) |
|---|---|
| Full suite | 6,250 cases: **0 failed**, 6,218 passed, 32 skipped (24 explicit and 8 known defects). At `ff5c9b0a`: 6,044 cases, 4 failed. |
| Explicit runs | Pre-cutover corpus (all 27 v4 traces) passes. Rotating standard and rich seeds pass. Known defects: 8 of 8 reproduce. `ReplayTraceFile`: 8 of 8 pinned traces. |
| Strict builds | Plugin Debug, ExportDebug and ExportRelease: 0 errors (warnings only from the phase-in rules CA1305, CA1310, CA2231). Strict test build: 0 warnings, 0 errors. |
| Bindings | Generator `--check --strict` passes; generator tests 34 of 34. |
| API | Snapshots, script surface, engine reachability and the generated manifest pass in the suite. None of these files changed. |
| Saved formats | Saved-schema and compatibility fixtures pass. Fixture trees are byte-identical to `ff5c9b0a` (section 9). |
| Formatting and docs | Formatting clean. The docs site builds; the CI page checks pass; `toc.yml` is current. The three docfx warnings are in pages Step 8 did not touch. |

- **Linux: not run.** The WSL Ubuntu here has no .NET SDK, and installing one needs the owner's approval.
- **macOS: not run** (no machine). Both are open gates (section 8).

**Benchmark (D7):** one dispatch, run 49725471835, candidate `ff5c9b0a` against baseline `95d80fa5`. It completed with
no hard-gate failure.

| Per-user host tick (median µs), tiered compilation off | 1 user | 4 users | 8 users |
|---|---|---|---|
| Ubuntu | 174 → 184 (+6%) | 763 → 807 (+6%) | 1,615 → 1,740 (+8%) |
| Windows | 213 → 227 (+6%) | 898 → 960 (+7%) | 1,984 → 2,159 (+9%) |
| macOS | 125 → 143 (+14%) | 635 → 656 (+3%) | 1,617 → 1,790 (+11%) |

- Allocation is unchanged: 3,777, 15,089 and 30,178 B per tick.
- With tiering on, Windows warned for 1 and 8 users, but its candidate ranges are wide (for example 1 user:
  200–300 µs), and macOS is noisy.
- **#152 conclusion:** Step 7 costs about +6 to +9% per user on Ubuntu and Windows. macOS shows +3 to +14%, but it is
  noisy. The earlier local +25 to 35% is not confirmed.
- The live-edit cost (`dd216c78`: event-to-Started 3 → 25 µs) stays accepted as provisional (D6) and is a Beta 1
  priority.

## 8. Release blockers and open decisions

**Gates still open:**
1. The full suite on Linux. It needs either the .NET SDK in WSL (owner's approval) or the CI run after the push.
2. The full suite on macOS: CI after the push.
3. Release verification not run in Step 8: #119 (live editor on three OSes), #120, #112 (durability), #116,
   #117 and #131 (CI).

**Owner decisions:**
1. Script forms for `TouchLayoutRoot`.
2. `IntegrateModifier` without `PerSecond`.
3. A backend removing itself inside `HandleEvent`.
4. Cross-action event order within one step.
5. Two players on one keyboard (#160).
6. API decisions before the freeze: #105, #118, #134.

**Known defects deferred:** #153 to #159, all reproduced. None of them breaks the input model in normal play.

**WIP branch.** `claude/project-thread-pz0m72` (`f56cdebe`, the previous thread's work) does not compile. It is
untouched: only its approved tests were taken (section 2). Deleting or keeping it is the owner's call.

## 9. Integrity

- No historical baseline, golden or fixture changed. These tree hashes equal `ff5c9b0a`'s:
  - `Harness/Baselines`: `de01bba0`
  - `Harness/Golden`: `1f72fe87`
  - `Compatibility/Fixtures`: `5d5d6edd`
  - `Compatibility/MalformedJson`: `701c99fa`
  - `Archive`: `37991f0f`
- The v4 corpus `alpha6-7c0e6f1-v4.zip` (27 traces) has SHA-256 `c053111d9f5e31eb3e1c993ffcef6fdd93cb7a6419d2d3daa8b33e69b2def8b1`.
- The only new data files are the eight pinned traces.
- No CI workflow changed. No public API, signal, enum value or saved format changed. No assertion was weakened, and no
  ordinary test was skipped.
- Pushed: nothing. Proposed: a fast-forward of `origin/recovery/alpha-6` from `ff5c9b0a` to this head. A git bundle and
  a patch series of the same range are kept outside the repository for review.
