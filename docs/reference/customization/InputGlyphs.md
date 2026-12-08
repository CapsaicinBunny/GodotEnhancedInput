# InputGlyphs

The button-prompt glyphs that ship with the plugin (Kenney's *Input Prompts*, CC0, as SVG files in `InputGlyphs.Folder`): which glyph files show a source — `key:space` → a Space key cap, `pad:a` → the south face button as an Xbox, PlayStation, Nintendo or Steam Deck pad prints it, `wasd` → four key caps. Joypad glyphs follow a `JoypadStyle`; `JoypadStyle.Generic` uses the Xbox set, since the generic set has no labelled face buttons. XR hand tracking and controller controls have glyphs (`InputGlyphs.DeviceControlGlyph`). Sources without artwork (InputMap actions, virtual controls, pens, motion sensors, other backend devices such as eye trackers and wheels, hand joints, raw indices past the standard layout) have none. Drawing works in the editor and in exported games: an SVG is drawn straight from its file where the file is there (the editor), else from its imported texture (exports leave the source files out).

[API reference for InputGlyphs](xref:GodotEnhancedInput.InputGlyphs).

## Related guide

[rebinding](../../rebinding.md)
