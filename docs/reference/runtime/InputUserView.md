# InputUserView

Set the camera and viewport used by one user's pointer bindings and
view-relative input. In a split-screen scene, assign each user the camera and
viewport belonging to that player's view.

| Set in C# | Set in GDScript | Effect |
|---|---|---|
| `Camera` | `set_camera(camera)` | Supplies the camera for view-relative input. The viewport's camera is used when the override is empty. |
| `PointerViewport` | `set_pointer_viewport(viewport)` | Supplies pointer coordinates from that viewport. The host's viewport is the fallback. |
| `BasisOverride`, `FovOverride` | `set_basis_override(basis)`, `set_fov_override(fov)` | Supplies view axes or field of view independently of the camera. |
| `ViewportSizeOverride`, `CanvasTransformOverride`, `ScreenDpiOverride` | `set_viewport_size_override(size)`, `set_canvas_transform_override(transform)`, `set_screen_dpi_override(dpi)` | Supplies fixed geometry for pointer processing and tests. |

Use `null` to clear an override. C# can also supply a
`PointerRayProjector` delegate for custom ray projection.

[Generated API reference](xref:GodotEnhancedInput.InputUserView) ·
[Split-screen input](../../players-and-touch.md#split-screen)
