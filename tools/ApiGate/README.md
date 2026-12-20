# API gate

The API compatibility gate compares the add-on a pull request (or `main`) would ship with an approved baseline. The
first baseline is the alpha 6 release, `v1.0.0-alpha.6`, commit `d187059954071cda2b77fd002eaea14e74cc0404`. A
difference passes only with an approval record that the owner signed for exactly that baseline, that candidate commit
and that difference. A pull request can't approve its own compatibility changes. Every job uses one trusted commit of the default branch,
whose trust record (signed by the owner) pins the workflow, this checker, its scripts, policy and keys and every file
that can change a build, and the approvals are signed with a key only the owner holds.

## What it compares

`api-gate list` reads a built assembly as metadata, with `System.Reflection.MetadataLoadContext`. Nothing in the
assembly is loaded for execution or run, so the code under review can't change what the gate reports. It writes:

- `PublicApi.{Gameplay,Extension,Tooling,Unsupported}.txt`: the C# public API by tier, in the same format as
  `GodotEnhancedInput.Tests/Api/PublicApiTests`. It reproduces alpha 6's committed listings byte for byte. In CI the
  judge checks that again on every run (Gameplay, Extension, Tooling), so a checker that stopped matching fails closed.
- `ScriptSurface.txt`: for every script class of the add-on, everything Godot registers: the script path and uid, the
  class attributes (`[Tool]`, `[GlobalClass]`, `[Icon]`), each signal with its argument types, each method Godot's
  source generators register (public or not, so the script-only snake_case forms count) with its full signature, and
  each registered property with its type, accessors, `[Export*]` attributes and default. A default is the instructions
  of its initializer in the generated `GetGodotPropertyDefaultValues`, together with the static fields and methods of
  the add-on it reads (up to three steps away). It shows as a value when it is a single constant, otherwise as a hash.
  `Defaults.txt` holds the full instructions of every default.

  For alpha 6 this matches what the running engine reported in `Api/ScriptSurface.txt` exactly, counting inherited
  members: 58 signals, 820 methods and 1,487 properties on the 149 shipped classes. It also covers the defaults of all
  741 properties in `Compatibility/SavedSchema.txt`.

The gate judges what ships: the add-on folder of the revision (`git archive`, as `release.yml` packages it). The demo
is not part of the package, so the gate's Unsupported listing has no demo types.

## How a pull request is judged

`.github/workflows/api-gate.yml` runs when CI is requested for a pull request or a push to `main` (`workflow_run`, so
the file always runs from the default branch), or by hand for a re-run. The **trusted commit** is the default-branch
commit the run started from (`github.sha`). The `resolve` job fixes it, with the candidate, for every other job, and no
job looks up the default branch by name again. The judge refuses a checkout that isn't exactly that commit, or has
local changes. The jobs:

1. **resolve** (no permissions) checks the inputs: the run is on the default branch, the candidate is a full commit
   SHA, the repository name is well formed.
2. **build** (no token, no secrets) builds the baseline and the candidate in two ways, each in Debug, ExportDebug and
   ExportRelease, with the trusted commit's build files. One is the controlled source build: the trusted `GodotEnhancedInput.csproj`, its lock file,
   `project.godot` and `.editorconfig`, with only the revision's `addons/godot_enhanced_input`. The other is the
   packaged add-on (`git archive`) built in a clean project from the trusted consumer template. A build file inside
   the add-on folder refuses the revision. The trusted lock file is Debug's restore; an export configuration restores
   into a lock file of its own, and every package in it must be pinned by the trusted one with the same version and
   content hash. Nothing compiled is run.
3. **judge** (`contents: read`) does the trusted comparison:
   - It remakes each package with `git archive` and checks it against what build compiled (hash and bytes).
   - It lists every assembly with the trusted commit's checker, and checks that it still reproduces the baseline's
     committed Gameplay, Extension and Tooling listings.
   - It checks the trusted commit's signed trust record (below), and whether the candidate's own commits change any
     file the trust record pins.
   - It checks that the packaged candidate's API equals the source build's.
   - It compares the candidate with the baseline and looks for an approval on the approvals branch (`api-approvals`).
   - It writes `verdict.txt` and `binding.txt`: the candidate, the trusted commit, the baseline, the trust record's
     blob, the approvals branch head it read and the difference's hash.
4. **report** (environment `api-gate`, `contents: read`, `statuses: write`) decides and posts (see "Reporting").

The difference lists one line per change, as `File: - Type :: member` or `File: + Type :: member`. A whole type and
a changed type header (base type, modifiers, tier, uid) are lines of their own. `policy.txt` says which listings
block. During Beta 1 all five do (a finer policy is proposed in the Beta 1 Step 1 report and isn't applied).

## Reporting

`decide.sh` reports success only when all of these hold, and failure otherwise:

- the judge job finished with result `success` (a failed, cancelled or skipped judge is a failure, whatever files it
  left);
- `verdict.txt` is exactly `pass`;
- `binding.txt` names this run's candidate and trusted commit;
- the trust record on the default branch and the approvals branch head, read again when reporting, are the ones the
  judge read. Otherwise the verdict is stale and reported as a failure that says to re-run.

Runs for the same candidate share a concurrency group: a newer run cancels an older one, and a cancelled run reports
nothing.

`report.sh` posts the result. With the gate's GitHub App configured (secrets `API_GATE_APP_ID` and
`API_GATE_APP_PRIVATE_KEY` of the `api-gate` environment, which only `main` may use), it signs a JWT as the App, takes
an installation token limited to this repository and `checks: write`, and posts a check run named `API gate`. That
check, required from that App, is the only result a ruleset should accept. Without the App it posts a commit status
named `API gate (bootstrap)` with the workflow's token. Nothing should require that status, because any workflow in a
branch of this repository could post one with the same name.

## Re-running

An approval signed after a run doesn't need a new commit:

- **Re-run all jobs** on the candidate's API gate run. It uses the same trusted commit and reads the approvals branch
  again.
- Or run the workflow by hand on the default branch (Actions, API gate, Run workflow), with the candidate's full SHA
  (and its repository, for a fork):

  ```
  gh workflow run api-gate.yml --ref main -f candidate=<full sha> [-f repository=<owner/name>]
  ```

  This uses the current default-branch commit as the trusted commit. Use it after the trust record changed, because a
  re-run of an older run is stale by then and reports failure.

## Records

Both kinds of record are signed with `ssh-keygen -Y sign` and verified against `.github/api-gate/allowed_signers` at
the trusted commit. The candidate's copy of that file is never used. Records with carriage returns, repeated or
unknown lines, or another header version are refused.

**Approval** (namespace `gei-api-approval`). The judge writes the exact text to sign into its `record.txt` artifact
and the job summary:

```
gei-api-approval 1
repository CapsaicinBunny/GodotEnhancedInput
baseline <baseline commit>
candidate <candidate commit>
diff sha256:<sha256 of diff.txt>
entries <number of differences>
```

Lines after these may only be notes (`note ...`). To approve, sign the record, push both files to the `api-approvals`
branch, then re-run the gate (see "Re-running"):

```
ssh-keygen -Y sign -f ~/.ssh/<key> -n gei-api-approval record.txt
cp record.txt <name>.approval && cp record.txt.sig <name>.approval.sig
```

A new push to the pull request changes the candidate, so the approval no longer applies. When an approved head merges
into `main`, the merge commit is accepted on that approval, because the head is its parent and the difference is the
same. A merge that changes anything more has another difference and needs its own approval.

**Trust record** (namespace `gei-api-trust`, `.github/api-gate/trust.txt` and `trust.txt.sig`). It names the
baseline commit and the baseline's add-on tree, and pins, as the sha256 of `git ls-tree -r` at the commit, every path
that can change a verdict:

- the judge: `tools/ApiGate`, `.github/workflows/api-gate.yml`, `.github/api-gate` (build, decision and report
  scripts, policy, allowed signers; the record and its signature excluded);
- the build inputs: `.github/actions/setup-dotnet`, `GodotEnhancedInput.csproj`, `packages.lock.json`,
  `project.godot`, `.editorconfig`, `.github/consumer-smoke/ConsumerSmoke.csproj.template` and
  `.github/consumer-smoke/project.godot`;
- files the .NET SDK would pick up if they appeared: `global.json`, `nuget.config` (three spellings),
  `Directory.Build.props`, `Directory.Build.targets`, `Directory.Build.rsp`, `Directory.Packages.props`. Today these
  are pinned as `missing`, so adding one is a change too.

If any of these differs from the trusted commit's record, the gate refuses to judge. A pull request whose own commits
(since it left `main`) change any of them needs a new trust record for its head, signed with a key already in the
trusted commit's allowed signers. An API approval doesn't cover a trust-root change. Moving the baseline forward after
an approved API change is a new trust record too:

```
dotnet run --project tools/ApiGate -c Release -- trust-record --repo . --commit HEAD \
  --repository CapsaicinBunny/GodotEnhancedInput --baseline <commit> > .github/api-gate/trust.txt
ssh-keygen -Y sign -f ~/.ssh/<key> -n gei-api-trust .github/api-gate/trust.txt
```

Commit the record and its signature on top of the commit it describes (they aren't part of what they pin).

## Bootstrap

`workflow_run` runs only from the default branch, so the gate can't run on GitHub before it is on `main`. The order:

1. The owner reviews the checker and the workflow.
2. The owner adds their public key to `.github/api-gate/allowed_signers` as
   `gei-owner namespaces="gei-api-approval,gei-api-trust" ssh-ed25519 AAAA...`, writes the trust record for that
   commit and signs it. Until then the gate fails closed: every run fails, nothing is approved.
3. The owner creates the GitHub App (repository permission Checks: write, nothing else, no webhook), installs it on
   this repository only, and adds `API_GATE_APP_ID` and `API_GATE_APP_PRIVATE_KEY` as secrets of an environment named
   `api-gate` whose deployment branches are `main` only. The owner creates the `api-approvals` branch and a ruleset
   so that only the owner can push to it, and protects `v*` tags from being moved or deleted.
4. A controlled first merge of the gate into `main`. Nothing requires the check yet.
5. On Actions: a pull request with no API change passes; the negative controls (an API removal, the same change with
   rewritten snapshots, a change to a trusted build file, a self-signed record) fail; an owner-signed approval
   followed by a re-run passes; a stale verdict and a cancelled run don't report success.
6. Only then add a ruleset on `main` that requires the `API gate` check from that App (by its id, not by name), with
   "require branches to be up to date before merging".

## Limits

- Compiling runs Roslyn and Godot's source generators (pinned by the trusted lock file) over the candidate's source.
  Nothing the candidate wrote runs, but the gate trusts the compiler.
- What the C# and Godot metadata can't express isn't compared. That covers behavior, the JSON formats' runtime
  version numbers, and values computed by engine calls inside an initializer, which show only as the calls made.
  `ReleasedCompatibilityTests` and the behavior suites still cover those.
- Every listing is made for Debug (the editor build, `TOOLS` defined), ExportDebug and ExportRelease, and compared per
  configuration (`Debug/PublicApi.Gameplay.txt: ...`), so a change inside or outside `#if TOOLS` is seen. Godot's
  generators emit `GetGodotPropertyDefaultValues` only with `TOOLS`, so property defaults are read from the Debug build
  only: a default that differs only in an export build is not seen. `export_presets.cfg` and the files an export
  packs aren't compared.
- The candidate's own `.gitattributes` decides what `git archive` puts in its package. That is what a release of that
  commit would ship, so it is judged as such.
- A result is current when it is posted. A check that passed stays on its commit after the trust record changes on
  `main` (for example when the baseline moves). Requiring branches to be up to date before merging (step 6) makes a
  pull request's head include the current `main`, so it is judged again under the current trust record. The same holds
  for the short window between the report job's last check and its post.
