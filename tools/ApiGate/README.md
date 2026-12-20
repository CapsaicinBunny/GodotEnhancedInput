# API gate

The API compatibility gate compares the add-on a pull request (or `main`) would ship with an approved baseline. The
first baseline is the alpha 6 release, `v1.0.0-alpha.6`, commit `d187059954071cda2b77fd002eaea14e74cc0404`. A
difference passes only with an approval record that the owner signed for exactly that baseline, that candidate commit
and that difference. A pull request can't approve its own compatibility changes. The workflow, this checker, its
policy and the owner's public keys always come from the default branch, and the approvals are signed with a key only
the owner holds.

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

`.github/workflows/api-gate.yml` runs when CI is requested for a pull request or a push to `main`. It has three jobs:

1. **build** (no token, no secrets) builds the baseline and the candidate in two ways. One is the controlled source
   build: the default branch's `GodotEnhancedInput.csproj`, its lock file and `.editorconfig`, with only the
   revision's `addons/godot_enhanced_input`. The other is the packaged add-on (`git archive`) built in a clean project
   from the consumer smoke template. A build file inside the add-on folder refuses the revision. Nothing compiled is
   run.
2. **judge** (read-only) does the trusted comparison:
   - It checks the trust record.
   - It remakes each package with `git archive` and checks it against what build compiled.
   - It lists every assembly with the default branch's checker.
   - It checks that the packaged candidate's API equals the source build's.
   - It compares the candidate with the baseline and looks for an approval on the approvals branch (`api-approvals`).
3. **report** (`statuses: write` only) posts the verdict as the `API gate` commit status on the candidate.

The difference lists one line per change, as `File: - Type :: member` or `File: + Type :: member`. A whole type and
a changed type header (base type, modifiers, tier, uid) are lines of their own. `policy.txt` says which listings
block. Today all five do.

## Records

Both kinds of record are signed with `ssh-keygen -Y sign` and verified against `.github/api-gate/allowed_signers` from
the default branch. The candidate's copy of that file is never used.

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

Lines after these may only be notes (`note ...`). To approve, sign the record and push both files to the
`api-approvals` branch, then re-run the API gate:

```
ssh-keygen -Y sign -f ~/.ssh/<key> -n gei-api-approval record.txt
cp record.txt <name>.approval && cp record.txt.sig <name>.approval.sig
```

A new push to the pull request changes the candidate, so the approval no longer applies. When an approved head merges
into `main`, the merge commit is accepted on that approval, because the head is its parent and the difference is the
same.

**Trust record** (namespace `gei-api-trust`, `.github/api-gate/trust.txt` and `trust.txt.sig`). It pins the
baseline commit, the baseline's add-on tree and the hashes of the judge: the git tree of `tools/ApiGate`, the
workflow, the policy and the allowed signers. If any of these changes on `main` without a new trust record signed by
the owner, the gate fails closed. A pull request that changes them needs a new trust record signed with a key already
on `main`. Moving the baseline forward after an approved API change is a new trust record too:

```
dotnet run --project tools/ApiGate -- trust-record --root . --repository CapsaicinBunny/GodotEnhancedInput \
  --baseline <commit> --baseline-addon-tree $(git rev-parse <commit>:addons/godot_enhanced_input) \
  --checker-tree $(git rev-parse HEAD:tools/ApiGate) > .github/api-gate/trust.txt
ssh-keygen -Y sign -f ~/.ssh/<key> -n gei-api-trust .github/api-gate/trust.txt
```

## Owner setup (once)

1. Add the public key to `.github/api-gate/allowed_signers`, as
   `gei-owner namespaces="gei-api-approval,gei-api-trust" ssh-ed25519 AAAA...`, and sign `trust.txt` with it.
2. Create the `api-approvals` branch and limit who can push to it (a ruleset).
3. Add the `API gate` status to the required checks on `main`, and protect `v*` tags from being moved or deleted.
4. See "Limits" about who can post that status.

## Limits

- A workflow in a branch of this repository could post a status named `API gate` with its own token. Requiring the
  status from a specific GitHub App closes that gap, and needs a GitHub App that the owner creates.
- Compiling runs Roslyn and Godot's source generators (pinned by the default branch's lock file) over the candidate's
  source. Nothing the candidate wrote runs, but the gate trusts the compiler.
- What the C# and Godot metadata can't express isn't compared. That covers behavior, the JSON formats' runtime
  version numbers, and values computed by engine calls inside an initializer, which show only as the calls made.
  `ReleasedCompatibilityTests` and the behavior suites still cover those.
