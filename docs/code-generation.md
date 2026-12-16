# Typed C# for a config

An `EnhancedInputConfig` can generate a C# class with one property per action and one nested class per
mapping context, so game code names them as members instead of strings or hand-assigned resources:

In C#, `GameInput.Shared` loads the configuration once. Generated members such as `Gameplay.Jump` and `Gameplay.ReadMove(user)` use the action resources and their value types. `Vehicle.Push(user)` returns a context handle you can dispose when leaving the vehicle. In GDScript, refer to the same actions and contexts by ID using the [user API](gdscript.md), or pass resource references to the script.

## Generating

Select the config and press **Generate C# class** in the Inspector, or pick the config in the Enhanced
Input dock's filter and press **C#**. The class is written next to the config, named after it
(`game_input.tres` → `GameInput.cs`, class `GameInput`); build the project to use it. Generate again
after adding, removing or renaming actions or mapping contexts.

A file of that name that was not generated is never overwritten. A generated file may be given a
namespace by hand (`namespace MyGame;`): regenerating keeps it. Nothing else in it should be edited.

From code or a build script: `InputCodeGenerator.Generate(config, className, @namespace, configPath)`
returns the source; `InputCodeGenerator.ClassNameFor(config)` and `Identifier(name)` give the names.

## What it contains

| Member | What |
|---|---|
| `ConfigPath` | where the config is |
| `Shared` | one instance, loaded from `ConfigPath` on first use |
| `new GameInput()` / `new GameInput(config)` | load it, or resolve against a config you loaded (a modded copy with the same ids) |
| `Config` | the config |
| one `EnhancedInputAction` per action | every action of the config and of its mapping contexts |
| one `Read…(user)` and `Read…(frame)` per action | the action's value with its own type: `ReadMove(user)` is a `Vector2`, `ReadJump(user)` a `bool`, `ReadAim(user)` an `InputRay`… (a user or frame is required: null throws) |
| one `TryRead…(user, out value)` and `TryRead…(frame, out value)` per action | false when the action has no value to read |
| one property per mapping context | `Context`, the context's own actions and their readers, `Push(user, priority[, options])`, `Activate(user, priority[, options])`, `ForceDeactivate(user)` (ends the activation for every holder) |
| `For(user)` | the actions and contexts **as that user's configuration has them**, with `Read…()`, `Read…(frame)`, `TryRead…(out value)`, `TryRead…(frame, out value)` and `Push…(priority, options)` for that user (see below) |

Members are resolved by **stable id** (`Id`, then `FormerIds`) when the instance is made, so changing a
display name never breaks code, and renaming an id keeps working through its former ids. A member that
cannot be found logs an error naming it. Property names are the names in PascalCase (`pick_up` →
`PickUp`); clashes get a number (`Config2`); readers are named last (`Read` and the property, then `TryRead`, then `For`, its value type `ForUser` and the helpers `Find`, `FindContext` and `Owned`), so
adding them never renamed a property. The output is deterministic, so it diffs cleanly.

## One user's actions: `For(user)`

The class's own members are the resources of the config it was made from. A user can load another configuration
with the same ids (a modded or duplicated copy): its actions are then other resources, and reading the class's
`Jump` on that user reads an action the user does not have. `For(user)` gives a small value whose members are
matched through the user by stable id (an id or a former id, never a name) each time they are read, so they also
follow a configuration the user loads later. A user without a configuration of its own, or a closed one, gets the
class's own members. When the user's configuration lacks an action, the class's own is used and reads idle, with a
warning once; `Push…` for a context it lacks throws. `Read…(frame)` and `TryRead…(frame, out value)` take only the
user's own frames (they read idle once the user is closed): another user's throws, also once the view's user has closed. A `default` value has no user: its members throw, naming `For(user)`.

With `move`, `jump` and `vehicle` present in the user's config, both examples read
the physics frame, print on a Jump trigger, and briefly activate Vehicle.

# [C#](#tab/csharp)

```csharp
var input = GameInput.Shared.For(user);
var frame = user.Physics;
GD.Print(input.ReadMove(frame));
if (frame.WasTriggered(input.Jump))
    GD.Print("Jump triggered");
var driving = input.PushVehicle();
// At the end of the driving state:
driving.Release();
```

# [GDScript](#tab/gdscript)

```gdscript
var frame: InputFrame = user.physics
print(frame.get_vector2("move"))
if frame.was_triggered("jump"):
    print("Jump triggered")
var driving: ContextHandle = user.push_context("vehicle")
# At the end of the driving state:
driving.release()
```

---

To try the generator, select `samples/platformer_gd/input/config.tres` and generate its C# class.
The GDScript platformer reads those resources directly through its input user.
