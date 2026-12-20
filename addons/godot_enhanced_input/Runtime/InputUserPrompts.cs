using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A user's prompts: what to show for an action on the device the user is
/// using, read through the one effective-binding resolver (§2.7). A handle under the lifecycle contract of the user's
/// feature objects: on a closed user, reads answer empty and changes throw <see cref="ObjectDisposedException"/>; a
/// disposed handle throws on every member.
/// </summary>
[GlobalClass]
public sealed partial class InputUserPrompts : RefCounted, IUserFeature
{
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

    private readonly FeatureAccess _a;

    /// <summary>For Godot only: belongs to no user.</summary>
    public InputUserPrompts() => _a = new FeatureAccess(this, null, nameof(InputUserPrompts));

    internal InputUserPrompts(UserState state) => _a = new FeatureAccess(this, state, nameof(InputUserPrompts));

    FeatureAccess IUserFeature.Access => _a;

    StringName[] IUserFeature.Signals => FeatureSignals;

    internal static readonly StringName[] FeatureSignals = { SignalName.InputDeviceChanged, SignalName.Changed };

    internal static void Forward(InputPlayer runtime, UserState state)
    {
        runtime.InputDeviceChanged += (kind, joypad)
            => FeatureAccess.Signaled<InputUserPrompts>(state)?.EmitInputDeviceChangedSignal(kind, joypad);
        runtime.DeviceSwitched += (from, to) => { if (state.IsOpen) state.DeviceSwitched?.Invoke(from, to); };
        runtime.PromptsChanged += ()
            => FeatureAccess.Signaled<InputUserPrompts>(state)?.EmitChangedSignal();
    }

    /// <summary>
    /// Raised when the user's prompts may read differently: the one signal a label, glyph or hint connects to. Raised
    /// at the end of a tick in which anything a prompt is read from changed, at most once per tick: the active
    /// contexts or their bindings (pushing or releasing a context, a rebind, a profile load, a layout, a control scheme, an edit),
    /// the device in use (<see cref="InputDeviceChanged"/>, <see cref="DeviceSwitched"/>), the joypad style or its
    /// override, the icon set or the configuration that supplies it, the devices the user's route gives it, and a
    /// device connecting or disconnecting. It can be raised when the text stays the same. A change made between ticks
    /// is raised at the end of the next tick; the reads (<see cref="Text"/>, <see cref="List"/>...) answer for the
    /// change at once. Also raised for an edit to a chord: a condition trigger or a trigger group turned on or off,
    /// its condition, mode or role, or the action a condition requires (any user's prompts, as those resources may be
    /// shared). Not seen: Godot's InputMap edited (InputMap action sources), the OS keyboard layout switched, an icon set
    /// or the host's device profiles edited in place, and a group's trigger list edited in place (call <see cref="Refresh"/>).
    /// A binding or source edited in place is seen like any other edit to an active context. A change made by a handler is
    /// raised at the end of the next tick. Handlers run like action callbacks (a Close from one finishes
    /// when the tick ends). Like <see cref="InputDeviceChanged"/>, the handlers belong to this object: disposing it
    /// drops them (unlike <see cref="DeviceSwitched"/>, kept with the user).
    /// </summary>
    [Signal] public delegate void ChangedEventHandler();

    /// <summary>
    /// How many times <see cref="Changed"/> was raised: a UI that polls instead of connecting compares it with the
    /// value it drew with. 0 on a closed user.
    /// </summary>
    [IgnoreMember]
    public ulong Version => _a.Reading?.PromptsVersion ?? 0;

    /// <summary>
    /// Raises <see cref="Changed"/> at the end of the next tick (of this one, from a callback), for a change the user's prompts cannot see: Godot's
    /// InputMap edited, the OS keyboard layout switched, an icon set or device profile edited in place. Rebuilds no
    /// bindings (<see cref="InputUser.RefreshBindings"/> does, and also raises it).
    /// </summary>
    /// <exception cref="ObjectDisposedException">The user is closed.</exception>
    [IgnoreMember]
    [UserChange]
    public void Refresh() => _a.Changing().InvalidatePrompts();

    /// <summary>Raised when the kind of device the user last used deliberately changed (and the joypad, for a pad).</summary>
    [Signal] public delegate void InputDeviceChangedEventHandler(InputDeviceKind kind, int joypad);

    /// <summary>
    /// Raised when the device the user uses switched (from, to). Kept with the user, so a fresh handle has the same
    /// handlers; they are let go when the user closes.
    /// </summary>
    /// <remarks>
    /// A handler that throws is logged and does not keep the input that switched the device from being taken. As for any
    /// C# event, the handlers added after it are not called for that switch.
    /// </remarks>
    public event Action<InputDeviceInfo, InputDeviceInfo> DeviceSwitched
    {
        add
        {
            _a.Changing();
            _a.Live.DeviceSwitched += value;
        }
        remove
        {
            if (_a.Live is { } state) state.DeviceSwitched -= value;
        }
    }

    /// <summary>The user (its tombstone once closed).</summary>
    [IgnoreMember]
    public InputUser User => _a.User;

    /// <summary>The action's prompts: the sources that drive it now, for one device kind (by default the last used one).</summary>
    [UserRead]
    [ScriptBind("list", Via = nameof(ScriptList))]
    [ScriptBind("list_for", Via = nameof(ScriptListFor))]
    public IReadOnlyList<ActionPrompt> List(EnhancedInputAction action, InputDeviceKind? kind = null, JoypadStyle? style = null)
    {
        ArgumentNullException.ThrowIfNull(action);
        return _a.Reading?.GetPrompts(action, kind, style) ?? new List<ActionPrompt>();
    }

    /// <summary>The action's prompts as text ("Space / A").</summary>
    [UserRead]
    [ScriptBind("text", "text_for")]
    public string Text(EnhancedInputAction action, InputDeviceKind? kind = null, string separator = " / ")
    {
        ArgumentNullException.ThrowIfNull(action);
        return _a.Reading?.GetPromptText(action, kind, separator) ?? string.Empty;
    }

    /// <summary>The action's first prompt as an icon from <see cref="IconSet"/>, or null.</summary>
    [UserRead]
    [ScriptBind("icon", "icon_for")]
    public Texture2D Icon(EnhancedInputAction action, InputDeviceKind? kind = null)
    {
        ArgumentNullException.ThrowIfNull(action);
        return _a.Reading?.GetPromptIcon(action, kind);
    }

    /// <summary>The action's prompts as BBCode (icons, or bold text where there is none).</summary>
    [UserRead]
    [ScriptBind("bbcode", Via = nameof(ScriptBBCode))]
    [ScriptBind("bbcode_for")]
    public string BBCode(EnhancedInputAction action, InputDeviceKind? kind = null, string separator = " / ", int height = 0)
    {
        ArgumentNullException.ThrowIfNull(action);
        return _a.Reading?.GetPromptBBCode(action, kind, separator, height) ?? string.Empty;
    }

    /// <summary>The icons prompts are drawn with.</summary>
    [IgnoreMember]
    public PromptIconSet IconSet
    {
        get => _a.Reading?.PromptIcons;
        set => _a.Changing().PromptIcons = value;
    }

    /// <summary>The kind of device the user last used deliberately.</summary>
    [IgnoreMember]
    public InputDeviceKind LastDeviceKind => _a.Reading?.LastDeviceKind ?? default;

    /// <summary>The joypad the user last used, or −1.</summary>
    [IgnoreMember]
    public int LastJoypad => _a.Reading?.LastJoypad ?? -1;

    /// <summary>The device the user uses now, or null.</summary>
    [IgnoreMember]
    public InputDeviceInfo CurrentDevice => _a.Reading?.CurrentDevice;

    /// <summary>The style of the joypad the user uses.</summary>
    [IgnoreMember]
    public JoypadStyle JoypadStyle => _a.Reading?.JoypadStyle ?? default;

    /// <summary>Forces a joypad style for the user's prompts (null: detected).</summary>
    public JoypadStyle? JoypadStyleOverride
    {
        get => _a.Reading?.JoypadStyleOverride;
        set => _a.Changing().JoypadStyleOverride = value;
    }

    /// <summary>Whether the user owns or reads a connected joypad other than <paramref name="except"/>.</summary>
    [IgnoreMember]
    [UserRead]
    internal bool HasOtherJoypad(int except) => _a.Reading?.HasOtherJoypad(except) ?? false;

    /// <summary>Mouse motion below this many pixels does not count as using the mouse.</summary>
    [IgnoreMember]
    public float MouseMotionThreshold
    {
        get => _a.Reading?.MouseMotionThreshold ?? 0f;
        set => _a.Changing().MouseMotionThreshold = value;
    }

    /// <summary>Stick motion below this does not count as using the pad.</summary>
    [IgnoreMember]
    public float JoyAxisThreshold
    {
        get => _a.Reading?.JoyAxisThreshold ?? 0f;
        set => _a.Changing().JoyAxisThreshold = value;
    }

    // ------------------------------------------------------------------
    //  GDScript: an action is the resource, its id or its name; a device kind is an int, −1 for the last used one; a
    //  joypad style is an int, −1 for the detected one. The short forms (text, icon, bbcode, list) take C#'s defaults;
    //  the _for forms take every argument C# does. Generated from the members above; the list forms and bbcode's short
    //  form (which takes the icon height) go through these adapters.
    // ------------------------------------------------------------------

    // The prompts' dictionary schema (D5): text, source_text, chord_text, icon_key, device_kind, style, binding, context.
    private static Godot.Collections.Dictionary PromptData(ActionPrompt p) => new Godot.Collections.Dictionary()
        .Put("text", p.Text).Put("source_text", p.SourceText).Put("chord_text", p.ChordText).Put("icon_key", p.IconKey)
        .Put("device_kind", (int)p.DeviceKind).Put("style", (int)p.Style).Put("binding", p.Binding).Put("context", p.Context);

    // list / list_for: the prompts as Dictionaries (PromptData), for a device kind (−1: the last used) and a style (−1: the detected one).
    [IgnoreMember]
    private Godot.Collections.Array<Godot.Collections.Dictionary> ScriptList(Variant action, long kind, string method)
        => Listed(method, action, ScriptReads.DeviceKindOrLast(kind), null);

    [IgnoreMember]
    private Godot.Collections.Array<Godot.Collections.Dictionary> ScriptListFor(Variant action, long kind, long style, string method)
        => Listed(method, action, ScriptReads.DeviceKindOrLast(kind), ScriptReads.StyleOrDetected(style));

    private Godot.Collections.Array<Godot.Collections.Dictionary> Listed(string method, Variant action, InputDeviceKind? kind, JoypadStyle? style)
    {
        var all = new Godot.Collections.Array<Godot.Collections.Dictionary>();
        if (_a.Action(action, method) is not { } a) return all;
        foreach (var p in List(a, kind, style)) all.AppendOwned(PromptData(p));
        return all;
    }

    // bbcode: the short form, with the icon height (0: the text's).
    [IgnoreMember]
    private string ScriptBBCode(Variant action, int height, string method) => _a.Action(action, method) is { } a ? BBCode(a, height: height) : string.Empty;
}
