# Conditions

A condition is a question about a player's input that is true or false right now: is Aim held, is a
gamepad in use, is the vehicle context active, has Sprint been held for half a second. Conditions are
resources of their own (`InputCondition`), separate from modifiers and triggers, so one condition can be
used by both — and later by layers, mapping contexts and combination recognition (see
[what comes next](#what-comes-next)).

They keep no state of their own: times come from the action states the player already keeps. One
condition resource can be shared by any number of bindings and players.

## Where conditions are used

- **On a binding or an action**, through a [`ConditionTrigger`](triggers.md#chords-and-conditions):
  - **Require**: fires only while the condition holds (a chord: "Shift + Space").
  - **Block**: quiet while it holds ("not while aiming").
  - **Fire**: fires while it holds, whatever its own input.

  With `CheckAt = AtPress` it is asked once, when the binding's input goes down, which gives
  modifier-first chords.
- **In a Branch modifier**, `Condition` **Condition** with `When`: the modifier runs `Then` while the
  condition holds, else `Else`. For example, look slower "while aiming and on a gamepad".
- **In code**: `condition.Evaluate(player)`.

# [C#](#tab/csharp)

```csharp
// Shortcuts on a binding:
gameplay.Add(dash, InputSource.ForKey(Key.Space)).When(ActionTriggeredCondition.Of(sprint));
gameplay.Add(jump, InputSource.ForKey(Key.Space)).Unless(ActionTriggeredCondition.Of(dash));
gameplay.Add(special, InputSource.ForJoyButton(JoyButton.A)).When(ActionHeldCondition.Of(lb), atPress: true);

// Branch a modifier by a condition:
var slowWhileAiming = new BranchModifier
{
    Condition = BranchCondition.Condition,
    When = AllOfCondition.Of(ActionHeldCondition.Of(aim), new DeviceCondition { Kind = InputDeviceKind.Joypad }),
};
slowWhileAiming.Then.Add(new ScaleModifier { Scale = new Vector3(0.5f, 0.5f, 0.5f) });
```

# [GDScript](#tab/gdscript)

In the Inspector, add a **Condition** trigger to each binding. Set it to require Sprint's **Action Triggered** condition on Dash, block Jump while Dash triggers, and require **Action Held** for LB at the input press on Special. For the aiming branch, require both **Action Held** for Aim and **Device** set to Joypad, then add a Scale modifier to the **Then** chain. The same resources apply to GDScript callers.

---

In the Inspector, a condition is edited as rows, not as nested inspectors.
- Each condition is one row with its kind (click to change it), what it checks, **Not** and **✕**, and its settings
  under it.
- All of and Any of are indented groups, each with **+ Condition…** and **+ Group**.
- **+ And…** and **+ Or…** add a condition beside what is already there.
- New conditions come from the same searchable list as *Add trigger*.

The Graph tab uses the same builder for a step's **Only** and a macro's **Cancel When**.

## The conditions

| Condition | True while | Settings |
|---|---|---|
| `ActionHeldCondition` | Another action's input is held: non-zero this step, before its triggers. Works for an action whose own triggers only fire on the press. ("Aim is held") | `Action` |
| `ActionTriggeredCondition` | Another action is triggered this step ("Sprint activated"); this is what a chord checks. | `Action` |
| `ActionEventCondition` | Another action raises one of the chosen events (started, ongoing, triggered, completed, canceled) at this very step ("the moment Block triggers"). It holds only at the steps the events are raised in. An action that stays triggered (no triggers, or Down, held) raises Triggered at every step, so there it holds as `ActionTriggeredCondition` does; the two differ for a one-shot trigger (Pressed, for one): in the later steps of the frame it fired in, the action still reads as triggered, so `ActionTriggeredCondition` holds, but no new event is raised, so this one does not. As a macro's Cancel When, it cancels the macro at the step the other action triggers. | `Action`, `Events` |
| `ActionValueCondition` | A field of another action's value, or its magnitude (`Component` −1), is above, below, between or outside levels ("Brake above 50 %"). | `Action`, `Comparison`, `Level`, `UpperLevel`, `Field`, `Component` |
| `ActionStatusCondition` | Another action's reading has a status: present, valid, actuated, tracked (position, rotation, velocity), a pen hovering or erasing, an Enum option latched, or a skeleton's joint tracked ("head rotation tracked", "hand's index tip tracked"). It reads the flags every structured value carries, so one condition covers every kind. | `Action`, `Status`, `Joint` |
| `OptionCondition` | An Enum action's current option is the given one ("fire mode is burst"). | `Action`, `Option` |
| `TimeCondition` | An action (empty: the one asking) has been under way (**Held**), triggered (**Triggered**) or started firing (**SinceTriggered**) for at least `MinSeconds`, and at most `MaxSeconds` when that is set ("held longer than 500 ms"). Uses input time, which pauses with the game. | `Action`, `Measure`, `MinSeconds`, `MaxSeconds` |
| `DeviceCondition` | The player's last used device is of a kind, and optionally a controller family ("using a controller", "a DualSense"). | `Kind`, `Family` |
| `ControlSchemeCondition` | The player's active input mode has this id or name. Control schemes from a configuration become modes. ("keyboard and mouse") | `Scheme` |
| `ContextCondition` | A mapping context is active on the player, given as a resource or by id or name ("vehicle context active"). | `Context`, `ContextId` |
| `SettingCondition` | A player setting is on (a flag) or compares with levels ("precision mode on"). | `Setting`, `Comparison`, `Level`, `UpperLevel` |
| `RuleCondition` | A logic rule typed as an expression holds — see [rules](#rules). | `Rule` |
| `PredicateCondition` | A C# function (`Evaluator`, `Func<ConditionContext, bool>`) or a GDScript `Callable` taking the player says so. Set in code. | `Evaluator`, `Callable`, `MayReadActions`, `Label` |
| `AllOfCondition` | Every condition in the list holds. An empty list never holds. | `Conditions` |
| `AnyOfCondition` | At least one condition in the list holds. | `Conditions` |
| `NotCondition` | Its condition does not hold. With nothing to invert, it never holds. | `Condition` |

## Rules

A `RuleCondition` is a logic check written as one expression, for when several conditions and combinations
would be clumsy:

```
held("aim") and value("brake") > 0.5
(held("lb") or held("rb")) and not triggered("block")
device() == "Joypad" or flag("precision")
held_for("charge") >= 0.8 and context("Vehicle")
```

It is a Godot [`Expression`](https://docs.godotengine.org/en/stable/classes/class_expression.html):
- logic: `and`, `or` and `not`;
- comparisons and arithmetic;
- Godot's math functions, such as `abs`, `clamp`, `min` and `max`;
- these functions:

| Function | Gives |
|---|---|
| `held(action)` | whether the action's input is held |
| `triggered(action)` | whether the action is triggered this step |
| `value(action)`, `axis(action, i)` | how strongly it is actuated; one component of its value |
| `option(action)` | an Enum action's option id |
| `held_for(action)`, `triggered_for(action)`, `since_triggered(action)` | seconds under way, seconds triggered, seconds since it started firing |
| `has(action, status)` | whether its reading has a status, as words: `"tracked"`, `"rotation_tracked"`, `"hovering"`, `"eraser"`… |
| `field(action, name)`, `field_axis(action, name, i)` | the strength of one field of a structured value (`"pressure"`, `"position"`, `"tilt"`…); one component of it |
| `joint_tracked(action, joint)` | whether a skeleton action's joint is tracked, by name |
| `setting(name)`, `flag(name)` | a player setting; whether it is on |
| `device()`, `family()` | the device kind in use ("KeyboardMouse", "Joypad", "Touch"…), the controller family |
| `scheme()` | the active control scheme's id |
| `context(name)` | whether a mapping context is active |
| `time()` | the player's input time |

Actions are named by id or name, as **literal strings**: `held("aim")`. The player evaluates the actions a rule names
before the rule reads them, so a name built while the rule runs (`held("ai" + "m")`, or a variable) reads nothing,
and the validator reports it as `rule-dynamic-action`.

A rule can be shared, and asked again inside itself: a rule reads another action, whose trigger asks the same rule
for that action. Each nesting level keeps its own player, so the inner ask never disturbs the outer one.

A rule that doesn't parse never holds, and the validator reports it as `invalid-rule`. Rules are parsed
once, but every step runs Godot's expression interpreter, so a rule is slower than the other conditions and
allocates a little. Use the other conditions for checks that sit on many bindings.

From GDScript:

# [C#](#tab/csharp)

```csharp
var onlyWhenReady = new PredicateCondition
{
    Callable = Callable.From<InputPlayer, bool>(_ => IsOnFloor()),
};
```

# [GDScript](#tab/gdscript)

```gdscript
const PredicateConditionScript = preload("res://addons/godot_enhanced_input/Conditions/PredicateCondition.cs")
var only_when_ready := PredicateConditionScript.new()
only_when_ready.Callable = func(player): return is_on_floor()
```

---

## Order within a frame

Conditions that read other actions (`ReadsOtherActions`) have their action evaluated at every step of
a tick, like chords. A condition asking about another action gets that action's result for this step,
evaluating it first if needed, so the order of bindings does not matter.

A condition on its own action, or a cycle of actions asking about each other, sees the previous step
instead. That never loops, and the validator notes it.

## Validation

The [validator](recording-and-tools.md) checks every condition, and the conditions nested inside
combinations, on bindings and actions:

| Rule | Severity | When |
|---|---|---|
| `missing-condition` | Error | A Condition trigger without a condition, an empty All of or Any of, a Not with nothing in it, or a Branch asking for a condition it does not have. |
| `incomplete-condition` | Error | A condition without its action, context, scheme or setting. |
| `unbound-condition-action` | Warning | A condition (or a rule, by name) reads an action that none of the checked contexts bind. |
| `self-condition` | Info | A condition reads its own action, so it sees the previous step. |
| `invalid-rule` | Error | A Rule condition's expression does not parse. |
| `rule-dynamic-action` | Warning | A Rule names an action other than by a literal string; that call reads nothing. |
| `condition-cycle` | Error | A condition holds itself, directly or through others (an All of holding a Not that holds the All of). It never holds. |
| `condition-status-kind` | Warning | A Status condition asks for something the action's kind never has (a pose hovering). |
| `unknown-option` | Warning | An Option condition names an option its Enum action does not have, or its action is not an Enum. |
| `condition-no-events` | Warning | An Action Event condition has no event picked in `Events`: it never holds. |

## Writing your own

# [C#](#tab/csharp)

```csharp
[Tool]
public partial class GroundedCondition : InputCondition
{
    public override bool Evaluate(in ConditionContext context)
        => context.Player?.GetParent<CharacterBody3D>()?.IsOnFloor() ?? false;

    public override string Describe() => "on the ground";
}
```

# [GDScript](#tab/gdscript)

For a game-state predicate in GDScript, use the `PredicateCondition` callable shown above. Author an `InputCondition` override in C# when you need the full condition context, then assign the resulting resource in the Inspector.

---

A condition that reads other actions should:
- override `ReadsOtherActions` to return true;
- list those actions in `CollectActions`, for the validator;
- call `context.Player.GetPhaseThisTick(action)` before reading an action's state, so the action has
  already been evaluated for this step.

Keep `Evaluate` cheap and free of side effects, because it can be asked at every step.

## Sharing and cycles

A condition is a resource, so one condition can sit in several places: in two triggers, or twice in one All of. That
is fine. What isn't is a condition inside itself: an All of holding a Not that holds the All of. Such a cycle is
found by reference:
- asked, the condition that comes round again answers false (so a Not around the repeat does not turn the cycle into
  true), and asking never recurses;
- described or listed, it stops at the repeat ("all of (…)");
- the validator reports it as `condition-cycle`, naming the path (`AllOf → Not → AllOf`);
- the Inspector refuses to put a condition into one that it holds (dropped, pasted or loaded), with a warning.

`ConditionGraph.FindCycle`, `Contains` and `WouldCycle` do the same checks for tools. A condition that holds others
lists them in `CollectConditions`, so its own type is checked too.

## Structured values

Fields and statuses of poses, rays, contacts, pens and skeletons are read through two conditions, not one per kind:
- a number in a field: `ActionValueCondition` with `Field` (and `Component`): touch pressure above 0.75, a pose's
  height (`Position`, component 1) above a level;
- a status: `ActionStatusCondition`: a pose's rotation tracked, a pen hovering, a skeleton's joint tracked.

A finger count is a number too: bind an Integer action to *Touchscreen/Fingers* and compare it with
`ActionValueCondition` ("at least 2"). Rules have `field`, `field_axis`, `has` and `joint_tracked` for the same.

## What comes next

Conditions are the groundwork for macro inputs, which come in a later release:
- layers that switch modifier sets or contexts by a condition;
- simultaneous presses within a window;
- sequences, directional and motion inputs, and charge inputs;
- macro playback;
- overlap policies, such as "tap LB unless it was used as a modifier".

These will use the same `InputCondition` resources.
