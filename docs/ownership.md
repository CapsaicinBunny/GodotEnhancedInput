# Resource ownership and live edits

Actions, contexts, bindings, sources, modifiers and triggers are Godot resources. A game builds them in the editor or in
code, and every user that reads them shares the same objects. This page says who owns what, and what happens when a
resource that is in use is edited.

## The rule

**The user applies supported resource edits as input evaluation continues.**

The table below identifies edits that take effect automatically and edits that
need a binding refresh. On the first evaluation with the new value, the edit
may raise its own transition. An action whose new settings no longer actuate
it completes (`InputEndReason.BindingChanged`). An action whose value changes
meaning, such as from a new pointer space, starts again.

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
| `InputSource` | the bindings that use it | no | every field, including keys moved in place (what it reads and what a higher context consumes), and a composite's `Parts` edited in place |
| `InputModifier`, `InputTrigger` (built-in) | the bindings and actions that list them | no: their memory is per user and binding (`Memory`, `GetCustom<T>`) | every saved property |
| `InputCondition`, `InputSequence`, a `TriggerGroup`'s `Triggers`, a `Curve` | the stages that use them | no | Requires a refresh. Call `user.RefreshBindings()` after editing one in place. |

A stage's memory belongs to the user, not to the resource. When you change a setting that its memory depends on, the
memory gathered so far is kept and read with the new setting. A shake trigger's window, for example, also applies to the
swings it has already counted. A resource built with the new setting would not have that history, so the two can differ
until the history runs out.

`RefreshBindings()` and `context.NotifyBindingsChanged()` still work. They are needed only for the last row of the table.
Elsewhere they rebuild the same plan.

## When an edit is seen

- **A property set** (a binding's `Source`, a source's `Key`, a binding's `Modifiers` list replaced) is counted on the
  resource that changed. A user compiles its bindings again only when a resource it compiled changed, so an edit to a
  binding or source no user reads costs nothing. Such an edit made from a callback during a tick is seen from the next
  step of that tick.
- **A list edited in place through a reference you were handed, or kept after assigning it** (a context's `Bindings`, a
  binding's `Modifiers` or `Triggers`, a composite's `Parts`) raises nothing, because Godot arrays do not. Each user compares every such list
  with a copy taken when it compiled, once a tick at its start, item by item and in order (`Array.RecursiveEqual`, one
  native pass). The comparison is exact: a binding replaced by another at the same place, or two bindings swapped, is
  seen. An in-place list edit made from a callback during a tick takes effect at the next tick.
- Lists that were never handed out or assigned from outside cannot be edited this way and are not compared. A list handed out after the
  bindings were compiled is compared item by item with what was compiled the first time, then watched like the rest.
- Copies are kept across compiles, so a context switch (which compiles every binding again) copies only lists the user
  was not watching yet. Before each compile the same exact comparison runs once; if any list no longer matches its
  copy, only the lists that changed are copied afresh. Only the lists the user's current bindings read are compared:
  the lists of a context taken out leave the comparison (an edit to one changes nothing the user does), and their
  copies are kept, until they outnumber the lists in use (and there are more than 64), for a context switched back in,
  which compares each with its copy first and copies it again if it was edited meanwhile.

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
  only a stale edit fails; an edit the script cannot see is not counted as evidence either way.
- An edit to another binding, its source, its triggers, the context's list, or another action's consumption leaves a
  held action held, with no event (`AnEditElsewhere_LeavesAHeldActionHeld`).
- Edits to a context's list that keep its length (`ContextListEditTests`): a binding replaced in place
  (`context.Bindings[0] = other`), bindings reordered, and a binding inserted and then edited, for every user of the
  context. A reorder leaves a held action held.
- `LiveEditHandOffTests`: a modifier or trigger list assigned to a binding and then edited through the caller's
  reference (an item added, a same-count replacement, a list assigned to two bindings, a list a GDScript object
  assigned and kept).
- `LiveEditScopeTests`: a composite's parts moved, replaced or added in place, lists handed out before the bindings
  were compiled, a binding shared by several users, and edits that no user reads or that belong to another context.
  Kept copies: a list edited (or replaced item for item) while its context was out is seen when the context comes
  back, switching a context in and out compiles once per switch, and after many lists leave the plan the rest are
  still watched.
- `ThePage_ClaimsLiveEditsOnlyForWhatTheseTestsEdit` checks this page against the code: every resource and property
  the table names exists, a row may say edits are seen without a refresh only for types these tests edit, every type
  they edit has such a row, and every test the page names exists.

To cover a new resource type, add it to the test's `Subjects`. To cover a new kind of property value, add a case to
`EditsFor`.
