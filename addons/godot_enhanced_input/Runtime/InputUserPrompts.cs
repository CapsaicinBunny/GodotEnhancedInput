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
            => FeatureAccess.Signaled<InputUserPrompts>(state)?.EmitSignal(SignalName.InputDeviceChanged, (int)kind, joypad);
        runtime.DeviceSwitched += (from, to) => { if (state.IsOpen) state.DeviceSwitched?.Invoke(from, to); };
        runtime.PromptsChanged += ()
            => FeatureAccess.Signaled<InputUserPrompts>(state)?.EmitSignal(SignalName.Changed);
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
    public ulong Version => _a.Reading?.PromptsVersion ?? 0;

    /// <summary>
    /// Raises <see cref="Changed"/> at the end of the next tick (of this one, from a callback), for a change the user's prompts cannot see: Godot's
    /// InputMap edited, the OS keyboard layout switched, an icon set or device profile edited in place. Rebuilds no
    /// bindings (<see cref="InputUser.RefreshBindings"/> does, and also raises it).
    /// </summary>
    /// <exception cref="ObjectDisposedException">The user is closed.</exception>
    [UserChange]
    public void Refresh() => _a.Changing().InvalidatePrompts();

    /// <summary>Raised when the kind of device the user last used deliberately changed (and the joypad, for a pad).</summary>
    [Signal] public delegate void InputDeviceChangedEventHandler(DeviceKind kind, int joypad);

    /// <summary>
    /// Raised when the device the user uses switched (from, to). Kept with the user, so a fresh handle has the same
    /// handlers; they are let go when the user closes.
    /// </summary>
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
    public InputUser User => _a.User;

    /// <summary>The action's prompts: the sources that drive it now, for one device kind (by default the last used one).</summary>
    /// <exception cref="ArgumentNullException">No action.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An undefined <paramref name="kind"/> or <paramref name="style"/>.</exception>
    [UserRead]
    public IReadOnlyList<ActionPrompt> List(EnhancedInputAction action, DeviceKind? kind = null, JoypadStyle? style = null)
    {
        ArgumentNullException.ThrowIfNull(action);
        CheckKind(kind);
        if (style is { } s && !Enum.IsDefined(s)) throw new ArgumentOutOfRangeException(nameof(style), s, "Expected a JoypadStyle.");
        return _a.Reading?.GetPrompts(action, kind, style) ?? new List<ActionPrompt>();
    }

    /// <summary>The action's prompts as text ("Space / A").</summary>
    /// <exception cref="ArgumentNullException">No action.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An undefined <paramref name="kind"/>.</exception>
    [UserRead]
    public string Text(EnhancedInputAction action, DeviceKind? kind = null, string separator = " / ")
    {
        ArgumentNullException.ThrowIfNull(action);
        CheckKind(kind);
        return _a.Reading?.GetPromptText(action, kind, separator) ?? string.Empty;
    }

    /// <summary>The action's first prompt as an icon from <see cref="IconSet"/>, or null.</summary>
    /// <exception cref="ArgumentNullException">No action.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An undefined <paramref name="kind"/>.</exception>
    [UserRead]
    public Texture2D Icon(EnhancedInputAction action, DeviceKind? kind = null)
    {
        ArgumentNullException.ThrowIfNull(action);
        CheckKind(kind);
        return _a.Reading?.GetPromptIcon(action, kind);
    }

    /// <summary>The action's prompts as BBCode (icons, or bold text where there is none).</summary>
    /// <exception cref="ArgumentNullException">No action.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An undefined <paramref name="kind"/>.</exception>
    [UserRead]
    public string BBCode(EnhancedInputAction action, DeviceKind? kind = null, string separator = " / ", int height = 0)
    {
        ArgumentNullException.ThrowIfNull(action);
        CheckKind(kind);
        return _a.Reading?.GetPromptBBCode(action, kind, separator, height) ?? string.Empty;
    }

    // An DeviceKind cast from an int no kind has: refused, never read as "no device".
    private static void CheckKind(DeviceKind? kind)
    {
        if (kind is { } k && !Enum.IsDefined(k)) throw new ArgumentOutOfRangeException(nameof(kind), k, "Expected an DeviceKind (null: the last used one).");
    }

    /// <summary>The icons prompts are drawn with.</summary>
    public PromptIconSet IconSet
    {
        get => _a.Reading?.PromptIcons;
        set => _a.Changing().PromptIcons = value;
    }

    /// <summary>The kind of device the user last used deliberately.</summary>
    public DeviceKind LastDeviceKind => _a.Reading?.LastDeviceKind ?? default;

    /// <summary>The joypad the user last used, or −1.</summary>
    public int LastJoypad => _a.Reading?.LastJoypad ?? -1;

    /// <summary>The device the user uses now, or null.</summary>
    public InputDeviceInfo CurrentDevice => _a.Reading?.CurrentDevice;

    /// <summary>The style of the joypad the user uses.</summary>
    public JoypadStyle JoypadStyle => _a.Reading?.JoypadStyle ?? default;

    /// <summary>Forces a joypad style for the user's prompts (null: detected).</summary>
    /// <exception cref="ArgumentOutOfRangeException">An undefined style (nothing changes).</exception>
    public JoypadStyle? JoypadStyleOverride
    {
        get => _a.Reading?.JoypadStyleOverride;
        set
        {
            var runtime = _a.Changing();
            if (value is { } s && !Enum.IsDefined(s)) throw new ArgumentOutOfRangeException(nameof(value), s, "Expected a JoypadStyle (null: the detected one).");
            runtime.JoypadStyleOverride = value;
        }
    }

    /// <summary>Whether the user owns or reads a connected joypad other than <paramref name="except"/>.</summary>
    [IgnoreMember]
    [UserRead]
    internal bool HasOtherJoypad(int except) => _a.Reading?.HasOtherJoypad(except) ?? false;

    /// <summary>Mouse motion below this many pixels does not count as using the mouse.</summary>
    public float MouseMotionThreshold
    {
        get => _a.Reading?.MouseMotionThreshold ?? 0f;
        set => _a.Changing().MouseMotionThreshold = value;
    }

    /// <summary>Stick motion below this does not count as using the pad.</summary>
    public float JoyAxisThreshold
    {
        get => _a.Reading?.JoyAxisThreshold ?? 0f;
        set => _a.Changing().JoyAxisThreshold = value;
    }

    // ------------------------------------------------------------------
    //  GDScript: an action is the resource, its id or its name; a device kind is a GEI.DeviceKind, null for the last
    //  used one; a joypad style is a GEI.JoypadStyle, null for the detected one (as C#'s nulls). The short forms (text, icon, bbcode, list) take C#'s defaults;
    //  the _for forms take every argument C# does.
    // ------------------------------------------------------------------

    // A DeviceKind (null: the last used device); false, with an error, for an undefined one or another type.
    [IgnoreMember]
    private bool Kind(string method, Variant kind, out DeviceKind? result) => Optional(method, kind, out result);

    // A JoypadStyle (null: the detected one); false, with an error, for an undefined one or another type.
    [IgnoreMember]
    private bool Style(string method, Variant style, out JoypadStyle? result) => Optional(method, style, out result);

    [IgnoreMember]
    private bool Optional<TEnum>(string method, Variant value, out TEnum? result) where TEnum : struct, Enum
    {
        result = null;
        if (value.VariantType == Variant.Type.Nil) return true;
        if (value.VariantType != Variant.Type.Int)
        {
            _a.Error(method, $"expected a {typeof(TEnum).Name} or null, got {value.VariantType}.");
            return false;
        }
        if (!_a.Defined(method, value.AsInt64(), out TEnum defined)) return false;
        result = defined;
        return true;
    }

    private static Godot.Collections.Dictionary PromptData(ActionPrompt p) => new()
    {
        ["text"] = p.Text, ["source_text"] = p.SourceText, ["chord_text"] = p.ChordText, ["icon_key"] = p.IconKey,
        ["device_kind"] = (int)p.DeviceKind, ["style"] = (int)p.Style, ["binding"] = p.Binding, ["context"] = p.Context,
        ["action"] = p.Action, ["source"] = p.Source, ["controllers"] = (long)p.Controllers, ["layout_sets_glyph"] = p.LayoutSetsGlyph,
        ["layout_glyph"] = p.LayoutGlyph,
    };

    /// <summary>GDScript: the action's prompts for a device kind (null: the last used), as Dictionaries with every field of <see cref="ActionPrompt"/>.</summary>
    [UserRead]
    public Godot.Collections.Array<Godot.Collections.Dictionary> list(Variant action, Variant kind) => Listed("list", action, kind, default);

    /// <summary>GDScript: <see cref="list"/> with a joypad style to name pad buttons in (<paramref name="style"/> null: the detected one), as <see cref="List"/>.</summary>
    [UserRead]
    public Godot.Collections.Array<Godot.Collections.Dictionary> list_for(Variant action, Variant kind, Variant style) => Listed("list_for", action, kind, style);

    [IgnoreMember]
    private Godot.Collections.Array<Godot.Collections.Dictionary> Listed(string method, Variant action, Variant kind, Variant style)
    {
        var all = new Godot.Collections.Array<Godot.Collections.Dictionary>();
        if (_a.Action(action, method) is not { } a || !Kind(method, kind, out var k) || !Style(method, style, out var s)) return all;
        foreach (var p in List(a, k, s)) all.Add(PromptData(p));
        return all;
    }

    /// <summary>GDScript: the action's prompts as text ("Space / A") for the last used device.</summary>
    [UserRead]
    public string text(Variant action) => _a.Action(action, "text") is { } a ? Text(a) : string.Empty;

    /// <summary>GDScript: the action's prompts as text for a device kind (null: the last used), joined by <paramref name="separator"/>, as <see cref="Text"/>.</summary>
    [UserRead]
    public string text_for(Variant action, Variant kind, string separator)
        => _a.Action(action, "text_for") is { } a && Kind("text_for", kind, out var k) ? Text(a, k, separator ?? string.Empty) : string.Empty;

    /// <summary>GDScript: the action's first prompt as an icon, or null.</summary>
    [UserRead]
    public Texture2D icon(Variant action) => _a.Action(action, "icon") is { } a ? Icon(a) : null;

    /// <summary>GDScript: the action's first prompt for a device kind (null: the last used) as an icon, or null, as <see cref="Icon"/>.</summary>
    [UserRead]
    public Texture2D icon_for(Variant action, Variant kind)
        => _a.Action(action, "icon_for") is { } a && Kind("icon_for", kind, out var k) ? Icon(a, k) : null;

    /// <summary>GDScript: the action's prompts as BBCode, icons <paramref name="height"/> pixels high (0: the text's).</summary>
    [UserRead]
    public string bbcode(Variant action, int height) => _a.Action(action, "bbcode") is { } a ? BBCode(a, null, " / ", height) : string.Empty;

    /// <summary>GDScript: the action's prompts as BBCode for a device kind (null: the last used), joined by <paramref name="separator"/>, icons <paramref name="height"/> pixels high (0: the text's), as <see cref="BBCode"/>.</summary>
    [UserRead]
    public string bbcode_for(Variant action, Variant kind, string separator, int height)
        => _a.Action(action, "bbcode_for") is { } a && Kind("bbcode_for", kind, out var k) ? BBCode(a, k, separator ?? string.Empty, height) : string.Empty;

    /// <summary>GDScript: how many times <c>Changed</c> was raised (see <see cref="Version"/>).</summary>
    [UserRead]
    public long get_version() => (long)Version;

    /// <summary>GDScript: raises <c>Changed</c> at the end of the next tick, or of this one from a callback (see <see cref="Refresh"/>). False, with an error, on a closed user.</summary>
    [UserChange]
    public bool refresh() => _a.Change("refresh", Refresh);

    /// <summary>GDScript: sets the icon set (null: none). False, with an error, on a closed user.</summary>
    [UserChange]
    public bool set_icon_set(PromptIconSet icons) => _a.Change("set_icon_set", () => IconSet = icons);

    /// <summary>GDScript: the forced joypad style, or null.</summary>
    [UserRead]
    public Variant get_joypad_style_override() => JoypadStyleOverride is { } style ? (Variant)(int)style : default(Variant);

    /// <summary>
    /// GDScript: forces a joypad style, a <see cref="GodotEnhancedInput.JoypadStyle"/> as an int (null: detected). False,
    /// with an error, on a closed user or for anything else (an undefined style, a string).
    /// </summary>
    [UserChange]
    public bool set_joypad_style_override(Variant style)
    {
        if (!_a.Open("set_joypad_style_override")) return false;
        JoypadStyle? value = null;
        if (style.VariantType == Variant.Type.Int)
        {
            if (!_a.Defined("set_joypad_style_override", style.AsInt64(), out JoypadStyle defined)) return false;
            value = defined;
        }
        else if (style.VariantType != Variant.Type.Nil)
        {
            _a.Error("set_joypad_style_override", $"expected null or a JoypadStyle as an int, got {style.VariantType}.");
            return false;
        }
        return _a.Change("set_joypad_style_override", () => JoypadStyleOverride = value);
    }

    /// <summary>GDScript: sets the mouse motion threshold. False, with an error, on a closed user.</summary>
    [UserChange]
    public bool set_mouse_motion_threshold(float pixels) => _a.Change("set_mouse_motion_threshold", () => MouseMotionThreshold = pixels);

    /// <summary>GDScript: sets the stick motion threshold. False, with an error, on a closed user.</summary>
    [UserChange]
    public bool set_joy_axis_threshold(float threshold) => _a.Change("set_joy_axis_threshold", () => JoyAxisThreshold = threshold);
}
