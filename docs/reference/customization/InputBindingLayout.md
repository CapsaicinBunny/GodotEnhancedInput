# InputBindingLayout

![Godot Inspector showing the InputBindingLayout settings](../../assets/editor/InputBindingLayout.png)

An alternate binding layout ("Southpaw", "Bumper jumper", an accessibility layout): sparse overrides of the configuration's bindings, and bindings of its own, that a player switches to with `InputPlayer.SetLayout`. Actions and contexts are shared by every layout; a layout changes bindings — what they read, their modifiers and triggers (sequences included), whether they are used, their glyph, input modes, controllers and rebind slot — and the actions' own settings (their modifiers, triggers, events and how their bindings add up, `InputBindingLayout.Actions`), never what an action is or what gameplay code reads. It does so one property at a time, so whatever it does not override follows its `InputBindingLayout.Parent` (or the bindings and actions themselves): edit the base, and every layout that inherits the change gets it. The base bindings are the default layout and need no resource. Layouts belong to an `EnhancedInputConfig` (`EnhancedInputConfig.Layouts`). Bindings are matched by `ActionBinding.Id`, which `ActionBinding.EnsureId` pins when a layout first overrides one.

[API reference for InputBindingLayout](xref:GodotEnhancedInput.InputBindingLayout).

## Related guide

[rebinding](../../rebinding.md)
