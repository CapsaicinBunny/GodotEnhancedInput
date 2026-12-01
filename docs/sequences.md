# Sequences and macros

A **sequence** is a macro: a graph of steps a player performs, such as presses, chords, stick motions, waits and
conditions. Markers along the way raise events, fire actions or play haptics. When the player reaches the end, the
macro's action fires.

```
Start → Press A → ⚡ play_flares → Wait 3 s → ┬ Press X              ┬ → End
                                             └ Left stick ⟲ 270°   ┘
```

## The Graph tab

The dock's **Graph** tab shows an action as nodes.

- **Action node:** at the top, named after the action. It holds:
  - its **events**, shared by every binding (see below);
  - its own triggers and modifiers;
  - **+ Binding**;
  - the output.
- **Binding nodes:** below the action node, one per binding, in a frame named after its mapping context. Wires run
  down from the bottom of the action node into the top of each binding.
- **Binding titles:** each binding is titled with its input's name ("W", "Left Stick", "Mouse Left"), or its macro
  type ("Sequence macro", "Motion macro", "Chord macro", "Charge macro"). An icon shows the device, the same icon as in
  the input menu.
- **What a binding node stacks**, top to bottom:
  - its **input** (`keys:w`, `pad:left_stick`, or **Macro** when it has none);
  - a **Triggers** group and a **Modifiers** group, each with **+** to add one;
  - its **macro steps**, numbered in order, each with its timing ("within 0.5 s"):
    - an **input step** is a box holding what is pressed or moved, its own Triggers group (for a trigger step) and the
      modifiers on its value;
    - **conditions** are orange blocks, **timers** red, **events** yellow;
    - steps marked **or** are alternatives to the step above them; the first one done wins.

  **+ Step** adds a step. The first step makes the binding a macro.
- **Events:** events live on the action node, and every binding shares them.
  - **When an event runs:**
    - when a macro's Event step names it;
    - at a moment of the action: started, triggered, completed or canceled;
    - at a moment of one of its macros: a step done, the macro done, or the macro **failed** (a step came too late,
      or Cancel When held).
  - **What it does:** raises a named event, fires an action, plays a haptic effect, or sets an output variable (a
    player setting that conditions and rules read).
  - **In the graph:** a macro's Event step wires up to the action's event it raises.
  - **In your game:** you get the event through the `SequenceEvent` signal, or through `SequenceEventRaised` with
    `Moment`, `Reason` (why a macro failed) and `Step`.
- **Editing:**
  - Click any block to edit it in the panel on the right, instead of the Inspector.
  - A step's panel has **Earlier**, **Later**, **Or…** (add an alternative) and **Remove step**.
  - A trigger's or modifier's panel has **Change…** and **Remove**.
  - Delete removes a selected binding.
  - The binding panel shows its prompt glyphs. **Glyphs…** opens its glyph selection in the Mappings tab.
- **Staying in sync:** the graph is drawn from the same resources as the Mappings tab, and redrawn after every change
  on either side, undo included.
- **The binding panel:** it shows the same fields as the Mappings tab. **Input** opens the same searchable input menu.
- **From the Mappings tab:** a modifier or trigger card, or the **Graph** button, opens the graph with that block
  selected.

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
| `TriggerNode` | [Triggers](triggers.md) firing on an input or an action's value: hold A for 1 s, double-tap X, pulse while held, a throttle past 80 %, a flick, your own triggers. Several triggers combine as on a binding: explicit, implicit, blockers. They start afresh each time the step is reached, so an input already held then doesn't fire a press. | `Source`, `Input`, `Action`, `Triggers` |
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
- **Set variable:** sets a player setting (`Variable` = `Value`), which Setting conditions and rules can read.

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
