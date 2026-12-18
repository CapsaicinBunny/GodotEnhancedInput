using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

internal partial class InputPlayer
{
    /// <summary>Raised when the player starts using another kind of device (or another joypad).</summary>
    [Signal] public delegate void InputDeviceChangedEventHandler(InputDeviceKind kind, int joypad);

    /// <summary>Mouse movement (pixels per event) needed to count as using the mouse.</summary>
    [IgnoreMember]
    public float MouseMotionThreshold { get; set; } = 3f;

    /// <summary>Stick or trigger travel needed to count as using a joypad.</summary>
    [IgnoreMember]
    public float JoyAxisThreshold { get; set; } = 0.5f;

    /// <summary>The kind of device the player last gave a deliberate input with.</summary>
    [IgnoreMember]
    public InputDeviceKind LastDeviceKind { get; private set; }

    /// <summary>The joypad last used, or −1.</summary>
    [IgnoreMember]
    public int LastJoypad { get; private set; } = -1;

    /// <summary>The device the player is using now (the one it last gave deliberate input with), when known.</summary>
    [IgnoreMember]
    public InputDeviceInfo CurrentDevice { get; private set; }

    /// <summary>Raised when the player switches to another device (previous, current; either may be null).</summary>
    /// <remarks>
    /// A handler that throws is logged and does not keep the input that switched the device from being taken. As for any
    /// C# event, the handlers added after it are not called for that switch.
    /// </remarks>
    public event System.Action<InputDeviceInfo, InputDeviceInfo> DeviceSwitched;

    [IgnoreMember]
    private void SetCurrentDevice(InputDeviceInfo device)
    {
        if (device == CurrentDevice) return;
        var previous = CurrentDevice;
        CurrentDevice = device;
        InvalidatePrompts();
        try { DeviceSwitched?.Invoke(previous, device); }
        catch (System.Exception e) { GD.PushError($"[GodotEnhancedInput] a DeviceSwitched handler failed: {e}"); }
    }

    // ------------------------------------------------------------------
    //  Prompt invalidation: one notification for everything a prompt is read from
    // ------------------------------------------------------------------

    [IgnoreMember]
    private ulong _promptChanges, _promptChangesRaised;

    // Edits to the resources a chord prompt is read from that rebuild no plan (a condition trigger or a trigger group
    // turned off, its condition or mode, the action a condition requires): counted for every player, compared once
    // per tick.
    private static int _chordEdits;
    [IgnoreMember]
    private int _chordEditsSeen;

    /// <summary>Notes an edit to a resource a chord prompt is read from (every player's prompts are signaled).</summary>
    [IgnoreMember]
    internal static void ChordResourceEdited() => System.Threading.Interlocked.Increment(ref _chordEdits);   // setters may run on a loader thread

    /// <summary>
    /// Notes that something a prompt is read from may have changed: the active contexts or their bindings (rebinds,
    /// layouts, modes and edits arrive through a new plan), the device in use, the joypad style, the icons, or the
    /// devices the player reads. <see cref="PromptsChanged"/> follows once, when the tick ends.
    /// </summary>
    [IgnoreMember]
    internal void InvalidatePrompts() => _promptChanges++;

    /// <summary>How many times <see cref="PromptsChanged"/> was raised.</summary>
    [IgnoreMember]
    public ulong PromptsVersion { get; private set; }

    /// <summary>
    /// Raised at the end of a tick in which anything the player's prompts are read from changed, at most once per tick.
    /// It can be raised when the text of a prompt stays the same.
    /// </summary>
    /// <remarks>A handler that throws is logged; the handlers added after it are not called for that change.</remarks>
    public event System.Action PromptsChanged;

    [IgnoreMember]
    private void RaisePromptsChanged()
    {
        int chordEdits = System.Threading.Volatile.Read(ref _chordEdits);
        if (_chordEditsSeen != chordEdits)
        {
            _chordEditsSeen = chordEdits;
            _promptChanges++;
        }
        if (_promptChanges == _promptChangesRaised || CallbacksSuspended) return;
        _promptChangesRaised = _promptChanges;
        PromptsVersion++;
        // Busy while handlers run, as for every other callback: a Close from one is finished when the tick returns to
        // the host, and a nested Tick is ignored.
        _dispatching = true;
        try { PromptsChanged?.Invoke(); }
        catch (System.Exception e) { GD.PushError($"[GodotEnhancedInput] a PromptsChanged handler failed: {e}"); }
        finally
        {
            _dispatching = false;
            PurgeInactiveSubscriptions();   // callbacks a handler unbound
        }
        RunAfterStep();   // a routing change a handler asked for commits now
    }

    // The kind of device (or the joypad) in use changed.
    [IgnoreMember]
    private void RaiseInputDeviceChanged(InputDeviceKind kind, int joypad)
    {
        InvalidatePrompts();
        EmitSignal(SignalName.InputDeviceChanged, Variant.From(kind), joypad);
    }

    [IgnoreMember]
    private InputDeviceInfo DeviceFor(InputDeviceKind kind, int joypad)
    {
        if (GetParent() is not EnhancedInput system) return null;
        return kind switch
        {
            InputDeviceKind.Joypad => system.GetJoypadDevice(joypad),
            InputDeviceKind.KeyboardMouse => system.GetDevice("keyboard_mouse"),
            InputDeviceKind.Touch => system.GetDevice("touch"),
            InputDeviceKind.Pen => system.GetDevice("pen"),
            _ => null,
        };
    }

    /// <summary>Whether the player owns or reads a connected joypad other than <paramref name="except"/>.</summary>
    [IgnoreMember]
    public bool HasOtherJoypad(int except)
    {
        foreach (var d in JoypadsToRead(SourceKey.AnyDevice))
            if (d != except) return true;
        return false;
    }

    /// <summary>
    /// Called when a device this player used disconnects: if it was the current device, switch to another
    /// one the player can use (another pad, else the keyboard and mouse, else touch), updating prompts and
    /// the input mode.
    /// </summary>
    [IgnoreMember]
    internal void OnDeviceLost(InputDeviceInfo device)
    {
        // Joypad indices and backend/XR device indices are separate spaces: only a lost joypad matches a pad index.
        bool lostJoypad = device.Kind == InputDeviceKind.Joypad;
        if (CurrentDevice != device && !(lostJoypad && LastDeviceKind == InputDeviceKind.Joypad && LastJoypad == device.Index)) return;
        InputDeviceKind kind;
        int joypad = -1;
        foreach (var d in JoypadsToRead(SourceKey.AnyDevice))
            if (!lostJoypad || d != device.Index) { joypad = d; break; }
        if (joypad >= 0) kind = InputDeviceKind.Joypad;
        else if (AcceptKeyboardMouse) kind = InputDeviceKind.KeyboardMouse;
        else if (AcceptTouch && DisplayServer.IsTouchscreenAvailable()) kind = InputDeviceKind.Touch;
        else
        {
            LastJoypad = -1;
            SetCurrentDevice(null);
            return;
        }
        bool kindChanged = kind != LastDeviceKind;
        LastDeviceKind = kind;
        LastJoypad = joypad;
        SetCurrentDevice(DeviceFor(kind, joypad));
        RaiseInputDeviceChanged(kind, joypad);
        if (kindChanged) SwitchModeFor(kind);
    }

    /// <summary>Records deliberate input from a backend device (buttons and axes pushed past halfway, not poses or sensors).</summary>
    internal void TrackCustomDevice(in SourceKey key, Vector4 value)
    {
        if (key.Name == null || value.W != 0f || value.Y != 0f || value.Z != 0f || Mathf.Abs(value.X) < JoyAxisThreshold) return;
        int slash = key.Name.IndexOf('/');
        if (slash < 0 || key.Name.IndexOf('/', slash + 1) >= 0) return;   // "type/control" only, not "type/pose/position"
        if (GetParent() is not EnhancedInput system) return;
        var device = system.GetCustomDevice(key.Name.Substring(0, slash), key.Device);
        if (device == null || device == CurrentDevice) return;
        bool kindChanged = LastDeviceKind != InputDeviceKind.Custom;
        LastDeviceKind = InputDeviceKind.Custom;
        SetCurrentDevice(device);
        RaiseInputDeviceChanged(InputDeviceKind.Custom, -1);
        if (kindChanged) SwitchModeFor(InputDeviceKind.Custom);
    }

    /// <summary>The style of the joypad the player uses: the last one used, else its first owned one, else generic.</summary>
    [IgnoreMember]
    public JoypadStyle JoypadStyle
    {
        get
        {
            if (JoypadStyleOverride.HasValue) return JoypadStyleOverride.Value;
            int device = LastJoypad >= 0 ? LastJoypad : JoypadDevices.Count > 0 ? JoypadDevices[0] : -1;
            if (device >= 0 && GetParent() is EnhancedInput system && system.GetJoypadDevice(device) is { } info
                && info.Family is not (ControllerFamily.Unknown or ControllerFamily.Generic))
                return info.Style;
            return InputPrompts.DetectStyle(device);
        }
    }

    /// <summary>Forces a joypad style for this player's prompts (e.g. from a settings menu).</summary>
    public JoypadStyle? JoypadStyleOverride
    {
        get => _joypadStyleOverride;
        set
        {
            if (_joypadStyleOverride == value) return;
            _joypadStyleOverride = value;
            InvalidatePrompts();
        }
    }

    private JoypadStyle? _joypadStyleOverride;

    /// <summary>Records which device an event came from (only deliberate input counts).</summary>
    [IgnoreMember]
    private void TrackDevice(InputEvent @event)
    {
        InputDeviceKind kind;
        int joypad = LastJoypad;
        switch (@event)
        {
            case InputEventKey { Pressed: true, Echo: false }:
            case InputEventMouseButton { Pressed: true } mouse when mouse.Device != InputEvent.DeviceIdEmulation:
                kind = InputDeviceKind.KeyboardMouse;
                break;
            case InputEventMouseMotion motion when motion.Device != InputEvent.DeviceIdEmulation && motion.Relative.Length() >= MouseMotionThreshold:
                kind = InputDeviceKind.KeyboardMouse;
                break;
            case InputEventJoypadButton { Pressed: true } button:
                kind = InputDeviceKind.Joypad;
                joypad = button.Device;
                break;
            case InputEventJoypadMotion axis when Mathf.Abs(axis.AxisValue) >= JoyAxisThreshold:
                kind = InputDeviceKind.Joypad;
                joypad = axis.Device;
                break;
            case InputEventScreenTouch { Pressed: true }:
                kind = InputDeviceKind.Touch;
                break;
            default:
                return;
        }

        if (kind == LastDeviceKind && joypad == LastJoypad && CurrentDevice != null) return;
        bool kindChanged = kind != LastDeviceKind;
        bool changed = kindChanged || joypad != LastJoypad;
        LastDeviceKind = kind;
        LastJoypad = joypad;
        SetCurrentDevice(DeviceFor(kind, joypad));
        if (!changed) return;
        RaiseInputDeviceChanged(kind, joypad);
        if (kindChanged) SwitchModeFor(kind);
    }

    /// <summary>
    /// The sources that currently drive an action in this player's active contexts (rebinds applied;
    /// cleared slots and empty sources skipped), as prompts. With a device kind, only that kind is
    /// listed — by default the last used one; when nothing matches, all are listed. A mapping limited to some
    /// controllers (<see cref="ActionBinding.Controllers"/>) is listed only for them: the pad in use, or the
    /// <paramref name="style"/> asked for (or <see cref="JoypadStyleOverride"/>); with no pad known, in its own style.
    /// </summary>
    /// <remarks>
    /// The prompts handed to game code: a prompt of a rebound binding carries a copy of the profile's override
    /// (<see cref="HandOut"/>). The player's own text, icon and BBCode reads use the sources as they are held.
    /// </remarks>
    public List<ActionPrompt> GetPrompts(EnhancedInputAction action, InputDeviceKind? kind = null, JoypadStyle? style = null)
        => GetPrompts(action, kind, style, depth: 0, handOut: true);

    // The prompts with the sources as the runtime holds them, for reads that hand no prompt out (text, icon, BBCode):
    // nothing is copied.
    private List<ActionPrompt> ReadPrompts(EnhancedInputAction action, InputDeviceKind? kind)
        => GetPrompts(action, kind, null, depth: 0, handOut: false);

    private List<ActionPrompt> GetPrompts(EnhancedInputAction action, InputDeviceKind? kind, JoypadStyle? style, int depth, bool handOut)
    {
        var all = new List<ActionPrompt>();
        if (action == null || depth > 3) return all;
        var joypadStyle = style ?? JoypadStyle;
        var seen = new HashSet<string>();

        foreach (var context in GetContexts())
        {
            foreach (var binding in GetBindings(context))
            {
                if (binding?.Action != action || !IsBindingActive(binding, context)) continue;
                var controllers = GetEffectiveControllers(binding, context);
                if (!FitsPrompts(controllers, style, out var ownStyle)) continue;
                var source = GetEffectiveSource(binding, context, out bool fromProfile);
                if (source == null || source.Kind == SourceKind.None) continue;
                // A chord ("Shift + Space") is shown in front of the source, using the chord action's prompt
                // for the same kind of device.
                string chord = null;
                foreach (var trigger in TriggerGroup.Leaves(GetEffectiveTriggers(binding, context), enabledOnly: true, skipBlockerGroups: true))
                {
                    if (trigger is not ConditionTrigger condition || condition.RequiredAction is not { } chordAction) continue;
                    var chordPrompts = GetPrompts(chordAction, InputPrompts.DeviceKindOf(source), joypadStyle, depth + 1, handOut: false);
                    if (chordPrompts.Count > 0) chord = chordPrompts[0].Text;
                    break;
                }
                // The glyph the layout sets for the binding (unless the player rebound it to something else).
                bool layoutGlyph = false;
                Texture2D glyph = null;
                if (_layout != null)
                {
                    var resolved = ResolveBinding(binding, context);
                    if (((resolved.Overridden | resolved.Inherited) & BindingOverrideFields.Glyph) != 0 && ReferenceEquals(source, resolved.Source))
                    {
                        layoutGlyph = true;
                        glyph = resolved.PromptGlyph;
                    }
                }
                // A prompt handed out carries a copy of a profile's override (the glyph test above used the source held).
                var prompt = new ActionPrompt(action, binding, context, handOut ? HandOut(source, fromProfile) : source, ownStyle ?? joypadStyle, chord, ProfileNameOf(source))
                {
                    LayoutSetsGlyph = layoutGlyph, LayoutGlyph = glyph, Controllers = controllers,
                };
                if (string.IsNullOrEmpty(prompt.Text) || !seen.Add(prompt.IconKey + "|" + prompt.Text)) continue;
                all.Add(prompt);
            }
        }

        var wanted = kind ?? LastDeviceKind;
        if (wanted == InputDeviceKind.Other) return all;
        var filtered = all.FindAll(p => p.DeviceKind == wanted);
        return filtered.Count > 0 ? filtered : all;
    }

    /// <summary>
    /// Whether a mapping limited to <paramref name="set"/> is listed: for the style asked for (or forced), for the pad
    /// in use, or — no pad known — always, in the style its controllers share (<paramref name="ownStyle"/>).
    /// </summary>
    private bool FitsPrompts(ControllerFamilies set, JoypadStyle? asked, out JoypadStyle? ownStyle)
    {
        ownStyle = null;
        if (set == ControllerFamilies.None) return true;
        var forced = asked ?? JoypadStyleOverride;
        if (forced.HasValue) return HasStyle(set, forced.Value);
        // An XR controller in use: the mappings for it.
        if (CurrentDevice is { DeviceType: XRInputBackend.DeviceType } xr && xr.Family != ControllerFamily.Unknown)
            return ControllerSets.Allows(set, xr.Family);
        int pad = LastJoypad >= 0 ? LastJoypad : JoypadDevices.Count > 0 ? JoypadDevices[0] : -1;
        var family = pad >= 0 ? PadFamily(pad) : ControllerFamily.Unknown;
        if (family != ControllerFamily.Unknown) return ControllerSets.Allows(set, family);
        ownStyle = ControllerSets.StyleOf(set);
        return true;
    }

    [IgnoreMember]
    private static bool HasStyle(ControllerFamilies set, JoypadStyle style)
    {
        foreach (var type in ControllerSets.Each(set))
            if (ControllerDetection.StyleOf(ControllerSets.FamilyOf(type)) == style) return true;
        return false;
    }

    /// <summary>A device profile's name for a numbered joypad control of this player's pad, or null.</summary>
    [IgnoreMember]
    private string ProfileNameOf(InputSource source)
    {
        if (source.RawIndex < 0 || source.Kind is not (SourceKind.JoyButton or SourceKind.JoyAxis)) return null;
        var system = GetParent() as EnhancedInput;
        if (system == null) return null;
        int pad = source.Device >= 0 ? source.Device : LastJoypad >= 0 ? LastJoypad : JoypadDevices.Count > 0 ? JoypadDevices[0] : -1;
        var profile = pad >= 0 ? system.GetJoypadDevice(pad)?.Profile : null;
        if (profile == null) return null;
        return source.Kind == SourceKind.JoyButton ? profile.ButtonName(source.RawIndex) : profile.AxisName(source.RawIndex);
    }

    /// <summary>The prompt texts for an action joined with <paramref name="separator"/> (see <see cref="GetPrompts(EnhancedInputAction, InputDeviceKind?, JoypadStyle?)"/>).</summary>
    public string GetPromptText(EnhancedInputAction action, InputDeviceKind? kind = null, string separator = " / ")
        => string.Join(separator, ReadPrompts(action, kind).ConvertAll(p => p.Text));

    [IgnoreMember]
    private PromptIconSet _promptIcons;

    /// <summary>
    /// The icons this player's prompts are drawn with: set here, else the loaded configuration's
    /// (<see cref="EnhancedInputConfig.PromptIcons"/>), else none.
    /// </summary>
    [IgnoreMember]
    public PromptIconSet PromptIcons
    {
        get => _promptIcons ?? Configuration?.PromptIcons;
        set
        {
            if (ReferenceEquals(_promptIcons, value)) return;
            _promptIcons = value;
            InvalidatePrompts();
        }
    }

    /// <summary>The icon of an action's first prompt from <see cref="PromptIcons"/> (null without icons, prompts or a match).</summary>
    public Texture2D GetPromptIcon(EnhancedInputAction action, InputDeviceKind? kind = null)
    {
        var icons = PromptIcons;
        if (icons == null) return null;
        var prompts = ReadPrompts(action, kind);
        return prompts.Count == 0 ? null : icons.GetIcon(prompts[0]);
    }

    /// <summary>
    /// An action's prompts as BBCode for a <see cref="RichTextLabel"/>: icons from <see cref="PromptIcons"/> where it has
    /// them, the prompt text in bold otherwise (and for every prompt when there are no icons).
    /// </summary>
    public string GetPromptBBCode(EnhancedInputAction action, InputDeviceKind? kind = null, string separator = " / ", int height = 0)
    {
        var prompts = ReadPrompts(action, kind);
        var icons = PromptIcons;
        if (icons != null) return icons.ToBBCode(prompts, separator, height);
        return string.Join(separator, prompts.ConvertAll(p => $"[b]{PromptIconSet.Escape(p.Text)}[/b]"));
    }
}
