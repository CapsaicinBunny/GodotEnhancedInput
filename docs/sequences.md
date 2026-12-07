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
   - The status line says when it fired, which event markers were passed, or why it broke (too late, cancelled, or a
     step's action out of turn with Strict Order).
   - Esc stops the test.

A combo of actions — jump, then dash within 0.6 s — is a macro whose steps wait for those actions' events: a Press
step on an action (Started, Triggered, Completed, Canceled, or **Any Of** several events, counted at every step they
happen in), each with its time limit, other actions that cancel it as **Cancel When** (an `ActionEventCondition`
holds at the step the action triggers), and the order settings below (`StrictOrder`, `ToleranceSeconds`,
`RestartWithLatePress`).

## Steps

| Step | Waits for / does | Settings |
|---|---|---|
| `PressNode` | An input (a key, a button, an axis pushed past half): its press, its release, or a hold of a set time. Or another action, at the moment you pick (see below). A press must be fresh: an input already held when the step is reached doesn't count. A release counts only when the input is let go: one taken away (its context removed, its device lost, the mode changed) is not a release. | `Source`, `Input`, `Action`, `Moment`, `ActionMoment`, `AnyOfEvents`, `HoldSeconds` |
| `TriggerNode` | [Triggers](triggers.md) firing on an input or an action's value: hold A for 1 s, double-tap X, pulse while held, a throttle past 80 %, a flick, your own triggers. Several triggers combine as on a binding: explicit, implicit, blockers. They start afresh each time the step is reached, so an input already held then doesn't fire a press. | `Source`, `Input`, `Action`, `Triggers` |
| `ChordNode` | Several inputs or actions pressed together, in any order, all within `WindowSeconds` of each other. An action counts while its input is held, not while it is triggered, so actions with one-shot triggers chord too. | `Inputs`, `Actions`, `WindowSeconds` |
| `MotionNode` | A stick or 2D action motion (see below). Directions are as on screen: up is (0, −1). | `Source`, `Input`, `Action`, `Kind`, `Direction`, `SectorDegrees`, `Sense`, `Degrees`, `ReverseToleranceDegrees`, `MaxJumpDegrees`, `MinRadius`, `ChargeSeconds`, `FlickSeconds`, `FlickRestRadius`, `FlickRadius`, `FlickTowardsDirection` |
| `WaitNode` | A time to pass. | `Seconds` |
| `ConditionNode` | Until a [condition](conditions.md) holds. | `Condition` |
| `EventNode` | Passes straight on, and does one of three things (see below). | `Kind`, `EventName`, `Action`, `Haptic`, `Strength` |
| `StartNode`, `EndNode` | Where the sequence begins, and where it is complete. At the end, the macro's action fires and the sequence starts over. | — |

**Motion kinds:**
- **Direction:** the stick points into a sector.
- **Quarter circle** and **half circle:** a turn that ends at `Direction`.
- **Rotation:** a turn of at least `Degrees`, clockwise or counter-clockwise, ending anywhere.
- **Flick:** from rest (`FlickRestRadius`) to full travel (`FlickRadius`) within `FlickSeconds`; with
  `FlickTowardsDirection`, only towards `Direction`, within `SectorDegrees`. Recognized exactly as by `FlickTrigger`: a
  stick already pushed when the step is reached must come back to rest first.
- **Charge:** held in a direction for `ChargeSeconds`.

**How a turn is measured** (quarter circle, half circle, rotation):
- A turn is the **net** angle while the stick is pushed past `MinRadius`: going back cancels going forward, so
  wiggling back and forth never adds up.
- It starts where the stick is furthest back. Going back more than `ReverseToleranceDegrees` (30°) from the furthest
  point starts it over from there. Returning to the middle starts it over too.
- A change of more than `MaxJumpDegrees` (60°) between two steps doesn't count: a flip across the stick is not a half
  circle, and a d-pad must pass through its diagonals (down, down-forward, forward).

**Steps on an action** (`Source` Action) wait for the `ActionMoment` you pick:

| Moment | Done when |
|---|---|
| **Input Pressed** | the action's input goes down, before its triggers (fresh) |
| **Input Released** | the action's input is genuinely let go |
| **Input Held** | the action's input is held for `HoldSeconds` |
| **Started** | the action leaves idle |
| **Triggered** | the action becomes triggered (fresh; the default) |
| **Completed** | the action completes (triggered, then idle) |
| **Canceled** | the action is canceled |
| **Any Of** | any of the events picked in `AnyOfEvents` happens: Started, Ongoing, Triggered, Completed, Canceled (none: never) |

The input moments read the action's input, so a one-shot trigger (Pressed) that stops firing while the button is
still held is not a release. The event moments count only the evaluation step they happen in, so two steps in a row
never count the same event. **Any Of** counts its events at every step they happen in: a step on Triggered there counts
an action that is still triggered when the step is reached, where the **Triggered** moment waits for a fresh trigger.

**Structured values:** Trigger and Motion steps run triggers, modifiers and motions on plain numbers. On an action of
a structured kind (a pose, a ray, a contact, a pen, a skeleton…), or on a pose or ray input, they would lose its
fields and flags, so they never count, and the validator reports `sequence-structured-value`. Wait for such an
action's input or events with a Press step, which works for every kind.

**Alternatives and markers:** several links out of one step make alternatives. All of them are waited for at once,
and the first one done wins; the others are dropped. Markers (Event steps) on the way run when their way is taken:
- a marker that every way passes through runs at once (`Press A → ⚡ flares → Wait 3 s` raises it right after A);
- a marker on one alternative waits: it runs only if a step after it wins, just before that step. In
  `A → (⚡ red → X) or (⚡ blue → Y)`, pressing X raises red, never blue;
- a marker right after the start runs when the first step is done (not while the sequence waits to begin).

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
- **Per-tick inputs:** a step's modifiers know what its input is (mouse motion is an amount per tick), so a
  delta-time scale treats it as a binding's would.

A Trigger step combines its triggers exactly as a mapping does (explicit, implicit and blocker roles; with no
explicit trigger, any non-zero value counts), so a step and the equivalent mapping fire together. A step with no
trigger at all never does.

In code, call `sequence.LinkValue(modifierNode.Id, step.Id)`. `ModifiersOf(step.Id)` lists the chain.

Every step except Start, End, Wait and Event has a **window**: `MinSeconds` and `MaxSeconds` after the step before it
was done.
- An input before the window opens is ignored.
- If the window closes before the step is done, the run breaks and starts over.
- Before the first input, nothing times out.

**Only** is a condition the step must meet to count. **Cancel When**, on the sequence itself, starts the run over
while it holds, and keeps a run from starting: a press made while it holds doesn't start the sequence, and doesn't
count as fresh once it stops holding.

### Order, early steps and late presses

Three settings on the sequence change how strictly its steps on actions (steps waiting for an action's events:
Started, Triggered, Completed, Canceled, Any Of) must come in order. All are off by default.

- **Strict Order:** the events a step on an action waits for happening out of turn start the run over, and if that
  step is a first step, that press begins the new run at once. In "A, B, C", a C before B breaks the run; in "A, B",
  pressing A, A, B counts from the second A. An action a step waited for now reads is never a stray: a Press, Trigger,
  Chord or Motion step on it, or its **Only** (so "A, then hold A for 1 s" and "A, then A + B together" work). The
  **Triggered** moment counts when the action becomes triggered, as the step itself does, so an action that stays
  triggered through the rest of a frame is not taken as a second press; the other moments count at every step they
  happen in. Off, a stray press is ignored and the run goes on. The run breaks with the reason *out of turn*
  (`SequenceBreak.OutOfTurn`).
- **Tolerance Seconds:** a step done up to this long before its turn still counts when its turn comes, so steps close
  together may come in either order (the button a moment before the last direction). One press counts for one step
  only. A step with no minimum time can come early if its **Only** condition holds both when the input arrives
  and when the step is reached. **Cancel When** clears buffered events and prevents new ones from being buffered
  while it holds. With Strict Order, a step further on (one a step waited for now leads to) that comes early is
  remembered instead of breaking the run. In a macro whose links loop back to an earlier step, every step is further
  on, so with a tolerance no stray breaks it.
- **Restart With Late Press:** when a run times out, a first step whose action fires at that same moment starts a new
  run at once, instead of the press being lost.

With any of them on, the sequence reads every step's action at each step of a frame, waited for or not.

## In code

# [C#](#tab/csharp)

```csharp
var flares = InputSequence.Chain(
    PressNode.Of(InputSource.ForKey(Key.A)),
    EventNode.Named("play_flares"),
    WaitNode.For(3f),
    new PressNode { Input = InputSource.ForJoyButton(JoyButton.X), MaxSeconds = 0.5f });
gameplay.Add(special, InputSource.Nothing(), new SequenceTrigger { Sequence = flares });

player.SequenceEventRaised += e => { if (e.Name == "play_flares") PlayFlares(); };
```

# [GDScript](#tab/gdscript)

Create the same sequence in the **Graph** tab. Add a Press step for A, an Event marker named `play_flares`, a three-second Wait and a Press step for the pad's X button with a half-second limit. Assign the sequence to a Sequence trigger, and handle its marker in the game. In PR #23, connect `user.SequenceEvent` when action signals are enabled.

---

- `InputSequence.Add` adds a node with a fresh id.
- `Link(from, to)` connects two nodes. Several links out of one node make alternatives.
- `LayOut()` places the nodes left to right.
- `SequenceBuilder.FromRecording(presses)` builds a sequence from recorded presses.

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
| `sequence-duplicate-id` | Error | Two nodes share an id: links reach only the first. |
| `sequence-dangling-link` | Error | A link or value wire names a node the sequence doesn't have, or a value wire doesn't join a modifier node to a step or another modifier. |
| `sequence-instant-cycle` | Error | Markers are linked in a loop with no step in it. |
| `sequence-value-cycle` | Error | Modifier nodes are wired in a loop. |
| `sequence-structured-value` | Error | A Trigger or Motion step reads a structured value (see above). |
| `action-event-loop` | Error | An action's events fire it again, directly or through other actions, when it starts, triggers, completes or is canceled: it would fire every frame. |
| `sequence-dead-end` | Warning | A step reached from the start can never reach an end: a run that goes that way always breaks. |
| `sequence-modifier-kind` | Warning | A wired modifier can't apply to its step's value, or the step runs no modifiers (it waits for an action's input or events). |
| `sequence-chord-duplicate` | Warning | A chord lists the same input or action twice. |
| `sequence-ambiguous-alternatives` | Warning | Two alternatives after a step wait for the same thing: the first always wins. |
| `sequence-no-steps` | Error | The sequence has only markers: a run never starts, so it never fires. |
| `sequence-no-events` | Warning | A Press step on **Any Of** has no event picked in `AnyOfEvents`: it is never done. |
| `sequence-nested-cycle` | Error | The macro contains itself through a Trigger step's Sequence trigger, directly or through other macros. The nested copy never fires (a player refuses to step a macro inside itself). Loops back to an earlier step in the macro's own graph are not this: they wait for new input. |

A step that waits for an action that no checked context binds is reported as `unbound-trigger-action`. Conditions in
steps are checked as [conditions](conditions.md#validation).
