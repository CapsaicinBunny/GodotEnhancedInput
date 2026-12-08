# InputFrameView

On main, `InputPlayer.ProcessFrame` and `InputPlayer.PhysicsFrame` collect input
edges and action events between publications. A short press survives until
the next physics step even if it happened between physics updates. Multiple
matching edges in one publication are reported as one flag.

In a manually ticked C# test, call `Publish()` on the player view when the
simulated loop begins. PR #23 uses [InputFrame](InputFrame.md) for the explicit
user API and publishes through the host.

## Example

Bind Jump to Space and press it just before the next physics step. Read
`PhysicsFrame.WasPressed(jump)` in C#, or
`EnhancedInput.was_pressed_in_physics(jump)` in GDScript on main. Holding
the key for several physics steps produces an edge only on the first
step that observes the press.
