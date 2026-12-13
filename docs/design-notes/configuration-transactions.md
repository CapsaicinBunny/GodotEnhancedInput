# Design note: configuration transactions (v1.1+)

**Status: not built.** This note records what a later minor version needs so that nothing in 1.0 blocks it. 1.0
defines the resource ownership and mutation rules (which edits a running user picks up, and when): that is the runtime
work. This note is the API that could later sit on top.

## What it is

Editing several things at once (live tuning, mods, a rebinding screen applying a preset, custom editor tools) today
means several separate edits, each of which may make running users rebuild what they compiled. A transaction groups
them:

```csharp
// Illustrative, not implemented.
using var edit = configuration.BeginEdit();
edit.SetBindingSource(binding, newSource);
edit.SetActionTriggers(jump, triggers);
var issues = edit.Validate();          // nothing applied yet
if (issues.Count == 0) edit.Commit();  // applied together; users rebuild once
// Disposing without Commit discards every change.
```

Guarantees it would give:

- **Atomic:** a tick sees all of the edits or none of them.
- **Validated before applying:** `BindingValidator` runs on the edited configuration as it would be; a commit with
  errors is refused and nothing changes.
- **One invalidation:** running users rebuild once per commit, not once per edit.
- **Undoable:** a commit can return its inverse, for editor undo and for mods that are switched off.

## What 1.0 must already provide

| Prerequisite | Why the transaction needs it | 1.0 status |
| --- | --- | --- |
| One invalidation path for every configuration edit | A commit has to trigger exactly one rebuild, and know that it reaches every user | Defined by the mutation rules (runtime work) |
| Validation that does not need the edit applied | `Validate()` before `Commit()` | `BindingValidator.Validate(contexts)` takes contexts and changes nothing |
| Stable identity for actions, contexts and bindings | Edits are recorded and inverted by identity, not by list position | Action ids with former ids, binding addresses (`BindingAddress`) |
| No edits applied in the middle of a tick | Atomicity | Part of the mutation rules: an edit during a tick takes effect at a defined point |

## What must not change in 1.x

- Resources stay shared definitions; per-user state stays out of them, so a transaction edits definitions only.
- The order users see edits in is the order they were made, so a transaction can replay them in order on commit.
- Edits made outside a transaction keep working exactly as in 1.0: transactions are an addition, never a requirement.
