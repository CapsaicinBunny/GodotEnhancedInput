# Resource ownership and live edits

Actions, contexts, bindings, sources, modifiers and triggers are Godot resources. A game builds them in the editor or in
code, and every user that reads them shares the same objects. This page says who owns what, and what happens when a
resource that is in use is edited.

## The rule

**An edit to a resource in use takes effect at the next tick, exactly as if the resource had been built that way.**

You do not need to tell anything about the edit. Set a property, replace a list, or add to a list in place; the next
tick reads the new value. On that first tick the edit may raise its own transition. An action whose new settings no
longer actuate it completes (`InputEndReason.BindingChanged`). One whose value changed meaning (a new pointer space,
say) starts again. From the tick after that, input reads exactly as it would on a freshly built resource.

An edit does not disturb what it did not touch. Editing one binding leaves every other held action held, with no
event.

Make edits on the main thread, between ticks or from an action callback. Resources are not safe to edit from another
thread.

## Who owns what

| Resource | Shared by | Holds per-user state? | Seen without a refresh |
|---|---|---|---|
| `EnhancedInputAction` | every context and user that names it | no: phase, value and history live in each user | every saved property |
| `EnhancedInputMappingContext` | every user it is pushed on | no: priority and options are per push | its `Bindings` list, replaced or edited in place; its other properties |
| `ActionBinding` | the contexts and layouts it is in | no | every property, including `Modifiers` and `Triggers` replaced or edited in place, `Groups` and `Controllers` |
| `InputSource` | the bindings that use it | no | every field, including keys moved in place (what it reads and what a higher context consumes) |
| `InputModifier`, `InputTrigger` (built-in) | the bindings and actions that list them | no: their memory is per user and binding (`Memory`, `GetCustom<T>`) | every saved property |
| `InputCondition`, `InputSequence`, a `TriggerGroup`'s `Triggers`, a `Curve` | the stages that use them | no | **not yet checked**: call `user.RefreshBindings()` after editing one in place |

A stage's memory belongs to the user, not to the resource. When you change a setting that its memory depends on, the
memory gathered so far is kept and read with the new setting. A shake trigger's window, for example, also applies to the
swings it has already counted. A resource built with the new setting would not have that history, so the two can differ
until the history runs out.

`RefreshBindings()` and `context.NotifyBindingsChanged()` still work. They are needed only for the last row of the table.
Elsewhere they rebuild the same plan.

## How this is checked

`GodotEnhancedInput.Tests/Pipeline/LiveEditTests.cs` generates the check from Godot's own list of saved properties:

- **Every saved property** of an action, a binding, a context and each kind of source is edited once on a context
  that is already active (live) and once before the context is added (fresh). The edit depends on the property type:
  toggle a bool, step an enum, move a key, replace or append to a list. The same input script is then played through
  both. It covers keys, a lower context that reads the same keys, two pads, sticks, mouse buttons and chords. The two
  traces must match, from the phase and value of each action down to the events its callbacks were told.
- If the edited property makes no difference the script can see, it must be listed in the test's `Inert` table with a
  reason. A new saved property fails the test until the script sees its effect or the table lists it. A listed
  property that the script does see also fails, and so does one that no longer exists.
- **Every saved property of every built-in modifier and trigger** is checked the same way, on a binding that reads keys
  and axes. Many stage properties need input that this script does not make, such as a chord's other action, so there
  only a stale edit fails. The rest are reported.
- An edit to another binding, its source, its triggers, the context's list, or another action's consumption leaves a
  held action held, with no event (`AnEditElsewhere_LeavesAHeldActionHeld`).
- Edits to a context's list that keep its length are seen too (`ContextListEditTests`): a binding replaced in place
  (`context.Bindings[0] = other`), bindings reordered, and a binding inserted and then edited, for every user of the
  context. A reorder leaves a held action held. The runtime notices these by comparing the list's hash with the one it
  compiled (Godot's array hash, which follows each binding's identity and position). Edits through a handed-out list
  (the context's `Bindings`, a binding's `Modifiers` or `Triggers`) are compared once a tick, at its start, so one made
  from a callback during a tick takes effect at the next tick. Adding or removing a context binding from a callback is
  still seen before the next input event of the same tick.
- The cost of that check: about 1 µs a tick per 100 bindings whose lists were handed out (Godot gives no cheaper way to
  see an array change). A binding built from a saved resource and never read through `Modifiers` or `Triggers` costs
  nothing.

`ThePage_ClaimsLiveEditsOnlyForWhatTheseTestsEdit` checks this page against the code: every resource and property the table names exists, a row may say edits are seen without a refresh only for types these tests edit, every type they edit has such a row, and every test the page names exists.

To cover a new resource type, add it to the test's `Subjects`. To cover a new kind of property value, add a case to
`EditsFor`.
