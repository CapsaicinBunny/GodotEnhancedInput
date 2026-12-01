# Sequences and macros

A **sequence** is a macro: a graph of steps a player performs, such as presses, chords, stick motions, waits and
conditions. Markers along the way raise events, fire actions or play haptics. When the player reaches the end, the
macro's action fires.

```
Start → Press A → ⚡ play_flares → Wait 3 s → ┬ Press X              ┬ → End
                                             └ Left stick ⟲ 270°   ┘
```

## The Graph tab

The dock's **Graph** tab shows an action as nodes, in the style of a node-based effects editor.

- **Master node:** one per action, named after it (`move · Axis2D`). It has one port per binding, then the action's
  own modifiers and triggers as blocks, then the output. **+ Binding** adds a binding in a context, as a new node.
- **Binding nodes:** each port is fed by one vertical node per binding, stacking from top to bottom:
  - the **input** (`keys:w/s/a/d`, `pad:left_stick`, or none for a pure macro);
  - its **modifiers**, in the order they run;
  - its **triggers**;
  - its **macro**: the steps the player performs, numbered in order, each with its timing ("within 0.5 s"). Steps
    marked **or** are alternatives to the step above them; the first one done wins.

  **+ Modifier**, **+ Trigger** and **+ Step** add to the binding. The first step makes the binding a macro.
- **Context frames:** binding nodes sit in a frame named after their mapping context.
- **Editing:**
  - Click a block to edit it in the panel on the right, instead of the Inspector.
  - A step's panel has **Earlier**, **Later**, **Or…** (add an alternative) and **Remove step**.
  - A modifier's or trigger's panel has **Earlier**, **Later**, **Change…** and **Remove**.
  - Delete removes a selected binding.
- **Staying in sync:** the graph is drawn from the same resources as the Mappings tab, and redrawn after every change
  on either side, undo included.
- **From the Mappings tab:** clicking a modifier or trigger card, or the **Graph** button, opens the graph with that
  block selected.

A macro whose steps merge, skip or loop can't be shown as a list. Its node offers **As graph**, a free graph of the
steps (below), and **◂ action** returns.

## Making a macro

1. **Open the Graph tab.** In the Enhanced Input dock, either:
   - pick an action, then use **+ Step** on one of its bindings, or **+ Binding** for a new one;
   - use **New macro…** (a new binding with no input);
   - select a mapping in the Mappings tab and press **Macro**.

   The steps stack inside the binding's node. **As graph** edits them as a free graph instead, as the steps below
   describe.

   A macro is a mapping with no input that carries a `SequenceTrigger`. Its action fires when the sequence is performed.
2. **Add steps.** The list holds the steps, every trigger (as a trigger step), and every modifier (as a modifier node
   for the selected step's value). Open it with any of these; each opens the same searchable list as *Add trigger*:
   - **Add step…** in the toolbar;
   - a right-click on the graph;
   - dragging a connection from a step into empty space, which also links the new step.
3. **Connect the steps.** After each step come the steps it connects to. If several steps follow one step, they are
   alternatives: the first one done wins.
4. **Set each step up** in the panel on the right:
   - its input, with **Listen** to capture a key, button or stick;
   - its window: how soon and how late it may come after the step before;
   - **Only**: a condition it must meet, set with the same condition builder as triggers use.
5. **Record:** press **Record**, perform the combination, then press **Stop**.
   - Presses become Press steps, and stick directions become Motion steps.
   - Each step gets a window around the timing you used.
   - Undo puts the old steps back.
6. **Test:** press **Test**, then perform the macro with the keyboard or a gamepad.
   - The steps it waits for light up.
   - The status line says when it fired, which event markers were passed, or why it broke (too late, or cancelled).
   - Esc stops the test.

A combo's card in the mapping editor has **Convert to sequence**, which turns a `ComboTrigger` into the equivalent graph.

## Steps

| Step | Waits for / does | Settings |
|---|---|---|
| `PressNode` | An input (a key, a button, an axis pushed past half) or another action becoming triggered. It can wait for the press, the release, or a hold of a set time. The press must be fresh: an input already held when the step is reached doesn't count. | `Source`, `Input`, `Action`, `Moment`, `HoldSeconds` |
| `TriggerNode` | Any [trigger](triggers.md) firing on an input or an action's value: hold A for 1 s, double-tap X, pulse while held, a throttle past 80 %, a flick, your own triggers. The trigger starts afresh each time the step is reached, so an input already held then doesn't fire a press. | `Source`, `Input`, `Action`, `Trigger` |
| `ChordNode` | Several inputs or actions pressed together, in any order, all within `WindowSeconds` of each other. | `Inputs`, `Actions`, `WindowSeconds` |
| `MotionNode` | A stick or 2D action motion (see below). Directions are as on screen: up is (0, −1). Letting the stick return to the middle, or turning back the other way, restarts a turn. | `Source`, `Input`, `Action`, `Kind`, `Direction`, `SectorDegrees`, `Sense`, `Degrees`, `MinRadius`, `ChargeSeconds`, `FlickSeconds` |
| `WaitNode` | A time to pass. | `Seconds` |
| `ConditionNode` | Until a [condition](conditions.md) holds. | `Condition` |
| `EventNode` | Passes straight on, and does one of three things (see below). | `Kind`, `EventName`, `Action`, `Haptic`, `Strength` |
| `StartNode`, `EndNode` | Where the sequence begins, and where it is complete. At the end, the macro's action fires and the sequence starts over. | — |

**Motion kinds:**
- **Direction:** the stick points into a sector.
- **Quarter circle** and **half circle:** a turn that ends at `Direction`.
- **Rotation:** a turn of at least `Degrees`, clockwise or counter-clockwise, ending anywhere.
- **Flick:** from rest to full travel quickly.
- **Charge:** held in a direction for `ChargeSeconds`.

**Event kinds:**
- **Event:** raises a named event: the `SequenceEvent(action, name)` signal and the `SequenceEventRaised` C# event on
  the player.
- **Fire action:** fires another action. The game sees it on the next frame.
- **Haptic:** plays a `HapticEffect`.

## Modifiers on a step's value

Press, Motion and Trigger steps have a second input port, **value**. Modifier nodes wire into it, and change only what
that step reads. Any [modifier](modifiers.md) works, such as a deadzone on a stick before a rotation, an inverted
axis, or a scale.

- **Chains:** modifier nodes chain left to right. The one furthest from the step runs first.
- **Adding one:** drag from a value port into empty space, or pick a modifier from **Add step…** while a step is
  selected.
- **Skipped modifiers:** a modifier that can't apply to the step's kind of value is skipped.

In code, call `sequence.LinkValue(modifierNode.Id, step.Id)`. `ModifiersOf(step.Id)` lists the chain.

Every step except Start, End, Wait and Event has a **window**: `MinSeconds` and `MaxSeconds` after the step before it
was done.
- An input before the window opens is ignored.
- If the window closes before the step is done, the run breaks and starts over.
- Before the first input, nothing times out.

**Only** is a condition the step must meet to count. **Cancel When**, on the sequence itself, starts the run over
while it holds.

## In code

```csharp
var flares = InputSequence.Chain(
    PressNode.Of(InputSource.ForKey(Key.A)),
    EventNode.Named("play_flares"),
    WaitNode.For(3f),
    new PressNode { Input = InputSource.ForJoyButton(JoyButton.X), MaxSeconds = 0.5f });
gameplay.Add(special, InputSource.Nothing(), new SequenceTrigger { Sequence = flares });

player.SequenceEventRaised += e => { if (e.Name == "play_flares") PlayFlares(); };
```

- `InputSequence.Add` adds a node with a fresh id.
- `Link(from, to)` connects two nodes. Several links out of one node make alternatives.
- `LayOut()` places the nodes left to right.
- `SequenceBuilder.FromCombo(combo)` converts a combo, and `FromRecording(presses)` builds a sequence from recorded presses.

Each player's progress is its own, and the resource is shared. Runs are evaluated at every step of a frame, so presses
within one frame are seen in order. They allocate nothing per frame.

## Validation

| Rule | Severity | When |
|---|---|---|
| `missing-sequence` | Error | A Sequence trigger has no sequence. |
| `sequence-no-end` | Error | There is no start node, or no end is reachable from it. |
| `sequence-unreachable-node` | Warning | No connection leads to a step. |
| `sequence-missing-input` | Error | A press or motion step has no input or action, or a chord has nothing in it. |
| `sequence-empty-event` | Error | A marker has no event name, action or effect. |
| `sequence-window-swapped` | Warning | A step's window opens after it closes. |

A step that waits for an action that no checked context binds is reported as `unbound-trigger-action`. Conditions in
steps are checked as [conditions](conditions.md#validation).
