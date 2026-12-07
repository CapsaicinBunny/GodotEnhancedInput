# Button prompts and debugging

> [!NOTE]
> The code below uses the player API on main. For PR #23, see
> [User prompts and diagnostics](users-features.md#choose-the-feature-for-the-job).

## Prompts

### For an action

# [C#](#tab/csharp)

```csharp
// "Press Space to jump" — or "Press A" once the player picks up a joypad.
label.Text = $"Press {player.GetPromptText(jump)} to jump";

foreach (ActionPrompt prompt in player.GetPrompts(jump))
    GD.Print($"{prompt.Text}  ({prompt.DeviceKind}, icon '{prompt.IconKey}')");
```

# [GDScript](#tab/gdscript)

```gdscript
label.text = "Press %s to jump" % EnhancedInput.get_prompt(jump)
```

---

`GetPrompts(action, kind, style)` lists the sources that drive the action **right now**: bindings
in the player's active contexts, with rebinds applied; cleared slots and empty sources are left out,
and duplicates are merged.

- **Device kind.** Only sources of one kind are listed — `KeyboardMouse`, `Joypad` or `Touch`
  (virtual controls count as touch). By default that is the kind the player **last used**; if
  nothing matches, every source is listed.
- **Chords.** A binding with a chord (a `ConditionTrigger` requiring another action triggered or held) reads "Shift + Space": the chord action's prompt for
  the same kind of device, then the source. `SourceText` and `ChordText` give the parts.
- `GetPromptText(action, kind, separator)` joins the texts (" / " by default).

Refresh prompts when they can change:

# [C#](#tab/csharp)

```csharp
player.InputDeviceChanged += (kind, joypad) => UpdatePrompts();
player.BindingsChanged += UpdatePrompts;
```

# [GDScript](#tab/gdscript)

```gdscript
var player := EnhancedInput.get_player(0)
player.InputDeviceChanged.connect(func(_kind, _joypad): update_prompts())
player.BindingsChanged.connect(update_prompts)
```

---

### Last used device

Each player tracks the kind of device it last received a **deliberate** input from: a key or mouse
button press, mouse movement of at least `MouseMotionThreshold` pixels, a joypad button, a stick or
trigger past `JoyAxisThreshold`, or a touch. `LastDeviceKind`, `LastJoypad` and the
`InputDeviceChanged(kind, joypad)` signal report it. Touch-emulated mouse events are ignored.

### Joypad styles

Joypad names follow a `JoypadStyle`:

| Button / axis | Generic | Xbox | PlayStation | Nintendo |
|---|---|---|---|---|
| bottom face button | South | A | Cross | B |
| right face button | East | B | Circle | A |
| left face button | West | X | Square | Y |
| top face button | North | Y | Triangle | X |
| shoulders | Left/Right Shoulder | LB / RB | L1 / R1 | L / R |
| triggers | Left/Right Trigger | LT / RT | L2 / R2 | ZL / ZR |
| back / start | Back / Start | View / Menu | Create / Options | − / + |

The style is detected from the joypad's name (`InputPrompts.DetectStyle`); `player.JoypadStyle`
uses the last used joypad, or the player's first owned one. Set `player.JoypadStyleOverride` to let
players choose, or pass a style to `GetPrompts`.

A mapping limited to some controllers (`ActionBinding.Controllers`, see
[mappings for one kind of controller](sources-and-devices.md#mappings-for-one-kind-of-controller)) is listed by
`GetPrompts` only when it fits: the pad in use, or the style asked for. With no pad known, each is listed in its
own family's style, so an Xbox and a PlayStation mapping of one action show "A" and "Cross".

### Source names

`InputPrompts.GetName(source, style)` names any source:

- keys as the current keyboard layout labels them — a physical-key binding on the key right of Tab
  reads "Q" on QWERTY and "A" on AZERTY (headless runs, which cannot ask the layout, use the
  position's US name);
- key composites as "W/A/S/D", mouse buttons as "Left Mouse", "Wheel Up";
- sticks as "Left Stick", half axes as "Left Stick Up", triggers per style;
- InputMap actions by their first event; touch as "Touch" / "Swipe"; virtual controls by name.

`KeyName`, `MouseButtonName`, `JoyButtonName`, `JoyAxisName` and `EventName` are available on
their own.

### Glyphs

The plugin ships Kenney's *Input Prompts* glyphs (CC0) as SVG files in
`addons/godot_enhanced_input/Icons/Glyphs`, one folder per family (`keyboard_mouse`, `xbox`, `playstation`,
`nintendo_switch`, `steam_deck`, `touch`, `generic` and more). `InputGlyphs` says which glyphs show a source:

# [C#](#tab/csharp)

```csharp
InputGlyphs.GetGlyphPaths(InputSource.ForJoyButton(JoyButton.A), JoypadStyle.PlayStation);
// ["res://addons/godot_enhanced_input/Icons/Glyphs/playstation/playstation_button_cross.svg"]
InputGlyphs.GetGlyphNames(InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D));
// keyboard_w, keyboard_a, keyboard_s, keyboard_d (each as "keyboard_mouse/<name>")
```

# [GDScript](#tab/gdscript)

Pick the controller style in the prompt preview and check the glyph shown for the source. In GDScript on the user preview, call `user.prompts.icon(jump)` for the resolved action icon.

---

- Keys show their key cap (arrow-key composites one arrows glyph), mouse buttons, motion and wheel
  the mouse, touch sources and gestures the hand gestures, and composites one glyph per part.
- Joypad glyphs are positional and follow a style: `pad:a` is A, Cross, B (Nintendo's bottom button) or
  the Steam Deck's A; `JoypadStyle.Generic` uses the Xbox glyphs.
- [Structured sources](structured-values.md): a touch contact shows one finger, a finger count two, touch
  pressure a held tap; `pose(…)`, `pose2d(…)` and `ray(…)` show their device's glyph once (`ray(mouse:position)`
  is the mouse). XR hand tracking shows hands (`@xr:hand`, `hand/grab`, `hand/pinch`), XR controller controls
  the Meta Quest set by the names XR uses (`trigger`, `grip`, `primary`, `ax_button`…; right hand, since XR does
  not say which) and XR poses the controller (`DeviceControlGlyph`).
- InputMap actions, virtual controls, pens (`pen:sample` included), motion sensors, other backend devices
  (eye trackers, wheels…), hand joints and raw indices past the standard layout have no glyph (an empty list),
  and neither does a composite with such a part (a pose or ray: only when none of its parts has one).
- `GetGlyphNames(source, style, outline: true)` uses each glyph's outlined variant where the pack has one.
- A binding can show a glyph of its own: `ActionBinding.PromptGlyph` (any texture — a glyph from the pack or
  your own image; presentation only). `RenderStrip(binding, style, height, tone, tint)` draws it, embedded or
  not, and `GetGlyphPaths(binding, style)` returns its file when it has one. `PromptIconSet.GetIcon(prompt)`
  uses it while the binding is not rebound; a rebound binding shows what it was rebound to. `PromptTint` gives
  it a colour of its own (transparent, the default: none), which `RenderStrip(binding, …)` uses.
- **Per family:** `ActionBinding.PromptGlyphsByFamily` overrides the glyph in one glyph family only (keyed by
  the family's folder: `"xbox"`, `"playstation"`, `"keyboard_mouse"`…), so the Xbox glyph can change without
  touching the PlayStation one. `PromptGlyphFor(family)` resolves it: the family's override, else `PromptGlyph`,
  else automatic. `InputGlyphs.FamilyOf(source, style)` is the family a source draws in (a key always draws in
  `keyboard_mouse`, a joypad button in the style's family); `GetGlyphPaths(binding, …)`, `RenderStrip(binding, …)`,
  `RenderStrip(prompt, …)` and `PromptIconSet.GetIcon(prompt)` all use it.
- For prompts in a running game (a settings menu, an on-screen hint), draw what is bound **now**:
  `RenderStrip(prompt, height, tone, tint)` takes an `ActionPrompt` from `player.GetPrompts(action)` — the source
  in use (rebinds applied) in the prompt's controller family. The binding's own glyph shows while it is not
  rebound; its tint and flair belong to the mapping and stay after a rebind.
- **Flairs** are overlays drawn over a glyph — arrows, progress circles, numbers, small badges, the disabled
  sign. `GetFlairs()` lists the ones that ship (`flairs/flair_…`); `RenderStrip(…, flair: path)` draws one over
  the last glyph (in the dark tone its grey parts invert and its colours stay; it is never tinted), and
  `ActionBinding.PromptFlair` gives a binding one, which `RenderStrip(binding, …)` draws.
- `GetFamilies()`, `GetGlyphsIn(family)`, `FamilyOf(style)`, `PathOf(name)`, `NameOf(path)` and
  `GlyphExists(path)` browse the pack; `LoadGlyph(path)` loads the imported texture.
- `RenderStrip(paths, height, tone, tint)` draws several side by side, as they are (`GlyphTone.Light`), with
  their grey parts inverted for light backgrounds (`Dark`: coloured artwork keeps its colours) or multiplied by
  a colour (`Tinted`). An SVG is drawn straight from its file where the file is there (the editor), else from
  its imported texture, so it works in exported games, which leave the source files out; other images (custom
  glyphs) must be imported and are scaled. Strips are cached; `ClearCache()` forgets them after a custom image
  changed (the editor dock does this on its own). The dock's Mappings tab shows these next to each input.

In the dock, the mapping inspector's **Glyph selection** section sets how every mapping's glyphs look — the
prompt pack (Kenney · Solid or Outline), the layout family (Auto follows the first connected pad; Off hides them
in the tree), the preview size, the style (Auto follows the editor theme; Light, Dark, or Tinted with the tint
colour beside it) — kept per project in the editor settings (not in the project's files). **Glyph override**
picks this mapping's own glyph for *this family* (the family its input draws in now) or for *every family*, from
any family of the pack (filterable) or a custom image; *Auto* goes back to the input's glyph in that scope. *Own
tint* wins over the style. *Flair* picks a flair, each previewed over the glyph (*None* removes it). The preview
shows the result with its layout, pack and style. Changes are undoable and saved with the mapping context.

### Icons

A `PromptIconSet` resource maps **icon keys** to textures — the glyphs above or your own artwork:

| Source | Icon key |
|---|---|
| key | `key_space`, `key_w`, `key_shift` (from the label shown) |
| key composite | `keys_w_a_s_d` |
| mouse | `mouse_left`, `mouse_wheel_up`, `mouse_motion` |
| joypad button | `joy_a`, `joy_left_shoulder`, `joy_start` (Godot's position-based names) |
| joypad axis | `joy_trigger_left`, `joy_left_x`, `joy_left_y_negative` |
| stick | `joy_left_stick`, `joy_right_stick` |
| touch, virtual, InputMap | `touch`, `touch_drag`, `virtual_<name>`, `action_<name>` |

Add style-specific entries as `xbox/joy_a`, `playstation/joy_a`, `nintendo/joy_a`, `generic/joy_a`;
they are tried before the plain key, then the set's `Fallback`. For a `RichTextLabel`:

# [C#](#tab/csharp)

```csharp
richLabel.Text = $"Press {icons.ToBBCode(player.GetPrompts(jump), height: 28)} to jump";
```

# [GDScript](#tab/gdscript)

In the PR #23 preview, use the user's configured prompt icon set:

```gdscript
rich_label.text = "Press %s to jump" % user.prompts.bbcode(jump, 28)
```

---

Put the set on the config (`EnhancedInputConfig.PromptIcons`) and every player that loads it uses it
(`player.PromptIcons`, which a set given to the player overrides): `player.GetPromptIcon(jump)` is the first prompt's
icon, and `player.GetPromptBBCode(jump, height: 28)` the whole prompt as BBCode (bold text where there is no icon).

`ToBBCode` writes an `[img]` for prompts that have an icon and bold text for the rest.

## Debugging

### Text dump

# [C#](#tab/csharp)

```csharp
GD.Print(player.DescribeState());                     // one player
GD.Print(EnhancedInput.Instance.DescribeState(onlyActive: true));   // all players, active actions only
```

# [GDScript](#tab/gdscript)

In the PR #23 preview, print one user's diagnostics:

```gdscript
print(user.diagnostics.describe_state(false))
```

---

The dump lists the devices the player listens to and the last one used, its contexts by priority
(with *blocks lower* and the sources it is ignoring until released), a running rebind capture,
profile overrides, and every action with its phase, value, this tick's events, and elapsed /
triggered time.

### Overlay

Add an `InputDebugOverlay` node to any scene (or `AddChild(new InputDebugOverlay())`) and press
**F3**. It shows the dump for all players — or one, with `PlayerIndex` — refreshed every frame,
followed by the most recent events. `ToggleKey`, `StartVisible`, `OnlyActiveActions`,
`HistoryLength` and `FontSize` are exported; the toggle key is not consumed.
