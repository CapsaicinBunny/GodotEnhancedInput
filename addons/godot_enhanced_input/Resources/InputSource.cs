using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// One physical or virtual input that can drive a game action: a key, a key composite, a mouse
/// button or the mouse itself, a joypad button, axis or stick, a Godot InputMap action, or a named
/// virtual control. A source only describes what to read; it holds no runtime state, so one
/// resource can be shared by many bindings and users.
/// </summary>
[Tool]
[Icon("res://addons/godot_enhanced_input/Icons/InputSource.svg")]
public partial class InputSource : Resource
{
    [IgnoreMember]
    private SourceKind _kind = SourceKind.Key;

    /// <summary>
    /// Counts edits to any source's fields. A source is read live, but the channels it reads are compiled into the
    /// player's plan (what wakes a binding, what a higher context consumes), so the player rechecks them when this moves.
    /// </summary>
    internal static int EditVersion => _editVersion;

    [IgnoreMember]
    private static int _editVersion;

    [IgnoreMember]
    private static void Edited()
    {
        System.Threading.Interlocked.Increment(ref _editVersion);
        ActionEvaluationStages.Invalidate();
    }

    [IgnoreMember]
    private static void Edit<T>(ref T field, T value)
    {
        if (System.Collections.Generic.EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Edited();
    }
    [IgnoreMember]
    private string _inputMapAction = string.Empty;

    /// <summary>What this source reads. The Inspector only shows the fields that apply.</summary>
    [Export]
    public SourceKind Kind
    {
        get => _kind;
        set
        {
            if (_kind != value) Edited();
            _kind = value;
            NotifyPropertyListChanged();
        }
    }

    /// <summary>How keys are matched: by position (default), by key code, or by printed label.</summary>
    [Export]
    public KeyMatch KeyMatch
    {
        get => _keySettings.Match;
        set
        {
            if (_keySettings.Match == value) return;
            _keySettings.Match = value;
            Edited();
        }
    }

    [IgnoreMember]
    private Key _key = Key.None;
    private KeySettings _keySettings = new();

    private struct KeySettings()
    {
        public KeyMatch Match = KeyMatch.Physical;
        public KeyLocation Side = KeyLocation.Unspecified;
    }

    /// <summary>
    /// For two opposing inputs on one axis (the left/right keys of <see cref="SourceKind.KeyAxis1D"/> and
    /// <see cref="SourceKind.KeyAxis2D"/>, the two parts of an Axis1D composite, left/right of an Axis2D one, X, Z
    /// and W of an Axis3D or Axis4D one): what the axis reads while both are held. Neutral (0) by default.
    /// </summary>
    [Export] public OpposingInputs Opposing { get => _opposing; set => Edit(ref _opposing, value); }
    [IgnoreMember]
    private OpposingInputs _opposing = OpposingInputs.Neutral;

    /// <summary>The same for the vertical axis of a 2D source (up/down; up is the negative side) and for Y of a 3D or 4D composite.</summary>
    [Export] public OpposingInputs OpposingVertical { get => _opposingVertical; set => Edit(ref _opposingVertical, value); }
    [IgnoreMember]
    private OpposingInputs _opposingVertical = OpposingInputs.Neutral;

    /// <summary>The key for <see cref="SourceKind.Key"/>.</summary>
    [Export]
    public Key Key
    {
        get => _key;
        set
        {
            if (_key == value) return;
            bool sidedChanged = IsSidedKey(_key) != IsSidedKey(value);
            _key = value;
            Edited();
            if (sidedChanged) NotifyPropertyListChanged();
        }
    }

    /// <summary>True for the keys that come in a left and a right one: Shift, Ctrl, Alt and Meta.</summary>
    public static bool IsSidedKey(Key key) => key is Key.Shift or Key.Ctrl or Key.Alt or Key.Meta;

    /// <summary>
    /// For Shift, Ctrl, Alt and Meta: only the left or the right one. <see cref="KeyLocation.Unspecified"/>
    /// (the default) reads either.
    /// </summary>
    [Export]
    public KeyLocation KeySide
    {
        get => _keySettings.Side;
        set
        {
            if (_keySettings.Side == value) return;
            _keySettings.Side = value;
            Edited();
        }
    }

    /// <summary>Key giving +1 for <see cref="SourceKind.KeyAxis1D"/>, or +X for <see cref="SourceKind.KeyAxis2D"/>.</summary>
    [Export] public Key PositiveKey { get => _positiveKey; set => Edit(ref _positiveKey, value); }
    [IgnoreMember]
    private Key _positiveKey = Key.D;

    /// <summary>Key giving −1 for <see cref="SourceKind.KeyAxis1D"/>, or −X for <see cref="SourceKind.KeyAxis2D"/>.</summary>
    [Export] public Key NegativeKey { get => _negativeKey; set => Edit(ref _negativeKey, value); }
    [IgnoreMember]
    private Key _negativeKey = Key.A;

    /// <summary>Key giving −Y (up, as in Godot's screen convention) for <see cref="SourceKind.KeyAxis2D"/>.</summary>
    [Export] public Key UpKey { get => _upKey; set => Edit(ref _upKey, value); }
    [IgnoreMember]
    private Key _upKey = Key.W;

    /// <summary>Key giving +Y (down) for <see cref="SourceKind.KeyAxis2D"/>.</summary>
    [Export] public Key DownKey { get => _downKey; set => Edit(ref _downKey, value); }
    [IgnoreMember]
    private Key _downKey = Key.S;

    /// <summary>The mouse button (including wheel directions) for <see cref="SourceKind.MouseButton"/>.</summary>
    [Export] public MouseButton MouseButton { get => _mouseButton; set => Edit(ref _mouseButton, value); }
    [IgnoreMember]
    private MouseButton _mouseButton = MouseButton.Left;

    /// <summary>The joypad button for <see cref="SourceKind.JoyButton"/>.</summary>
    [Export] public JoyButton JoyButton { get => _joyButton; set => Edit(ref _joyButton, value); }
    [IgnoreMember]
    private JoyButton _joyButton = JoyButton.A;

    /// <summary>The joypad axis for <see cref="SourceKind.JoyAxis"/>.</summary>
    [Export] public JoyAxis JoyAxis { get => _joyAxis; set => Edit(ref _joyAxis, value); }
    [IgnoreMember]
    private JoyAxis _joyAxis = JoyAxis.LeftX;

    /// <summary>Which part of the axis <see cref="SourceKind.JoyAxis"/> reads: all of it, or one half as 0…1.</summary>
    [Export] public JoyAxisRange AxisRange { get => _axisRange; set => Edit(ref _axisRange, value); }
    [IgnoreMember]
    private JoyAxisRange _axisRange = JoyAxisRange.Full;

    /// <summary>The stick for <see cref="SourceKind.JoyStick"/>.</summary>
    [Export] public JoyStickSide JoyStick { get => _joyStick; set => Edit(ref _joyStick, value); }
    [IgnoreMember]
    private JoyStickSide _joyStick = JoyStickSide.Left;

    /// <summary>Joypad device index, or −1 for any joypad the user owns.</summary>
    [Export(PropertyHint.Range, "-1,15,1")] public int Device { get => _device; set => Edit(ref _device, value); }
    [IgnoreMember]
    private int _device = SourceKey.AnyDevice;

    /// <summary>The InputMap action name for <see cref="SourceKind.InputMapAction"/>.</summary>
    [Export]
    public string InputMapAction
    {
        get => _inputMapAction;
        set => Edit(ref _inputMapAction, value ?? string.Empty);
    }

    /// <summary>The control name for <see cref="SourceKind.Virtual"/>.</summary>
    [Export] public string VirtualName { get => _virtualName; set => Edit(ref _virtualName, value ?? string.Empty); }

    [IgnoreMember]
    private string _virtualName = string.Empty;

    /// <summary>What a <see cref="SourceKind.Touch"/> source reads.</summary>
    [Export] public TouchChannel TouchChannel { get => _touchChannel; set => Edit(ref _touchChannel, value); }
    [IgnoreMember]
    private TouchChannel _touchChannel = TouchChannel.Pressed;

    /// <summary>The finger index for <see cref="SourceKind.Touch"/>, or −1 for any finger.</summary>
    [Export(PropertyHint.Range, "-1,9,1")] public int TouchIndex { get => _touchIndex; set => Edit(ref _touchIndex, value); }
    [IgnoreMember]
    private int _touchIndex = SourceKey.AnyDevice;

    /// <summary>
    /// Joypad button or axis by number (0…127 buttons, 0…9 axes) instead of by name, for wheels, pedals,
    /// flight sticks and other pads whose controls have no standard name. −1: use the named one.
    /// </summary>
    [Export(PropertyHint.Range, "-1,127,1")] public int RawIndex { get => _rawIndex; set => Edit(ref _rawIndex, value); }
    [IgnoreMember]
    private int _rawIndex = -1;

    /// <summary>What a <see cref="SourceKind.Pen"/> source reads.</summary>
    [Export] public PenChannel PenChannel { get => _penChannel; set => Edit(ref _penChannel, value); }
    [IgnoreMember]
    private PenChannel _penChannel = PenChannel.Pressure;

    /// <summary>What a <see cref="SourceKind.JoyTouchpad"/> source reads.</summary>
    [Export] public TouchpadChannel TouchpadChannel { get => _touchpadChannel; set => Edit(ref _touchpadChannel, value); }
    [IgnoreMember]
    private TouchpadChannel _touchpadChannel = TouchpadChannel.Position;

    /// <summary>Which touchpad of the joypad a <see cref="SourceKind.JoyTouchpad"/> source reads (pads have one).</summary>
    [Export(PropertyHint.Range, "0,3,1")] public int TouchpadIndex { get => _touchpadIndex; set => Edit(ref _touchpadIndex, value); }
    [IgnoreMember]
    private int _touchpadIndex;

    /// <summary>Which sensor a <see cref="SourceKind.Motion"/> source reads.</summary>
    [Export] public MotionSensor MotionSensor { get => _motionSensor; set => Edit(ref _motionSensor, value); }
    [IgnoreMember]
    private MotionSensor _motionSensor = MotionSensor.Gyroscope;

    /// <summary>Read the handheld device's own sensor (phone, tablet) instead of a joypad's.</summary>
    [Export] public bool MotionOfHandheld { get => _motionOfHandheld; set => Edit(ref _motionOfHandheld, value); }
    [IgnoreMember]
    private bool _motionOfHandheld = true;

    /// <summary>How a <see cref="SourceKind.Composite"/> source combines <see cref="Parts"/>.</summary>
    [Export] public CompositeMode CompositeMode { get => _compositeMode; set => Edit(ref _compositeMode, value); }
    [IgnoreMember]
    private CompositeMode _compositeMode = CompositeMode.WithModifiers;

    /// <summary>The parts of a <see cref="SourceKind.Composite"/> source, in the order the mode describes.</summary>
    [Export]
    public Godot.Collections.Array<InputSource> Parts
    {
        get => _parts ??= new();
        set => Edit(ref _parts, value);
    }

    // Made on first read: most sources are not composites. A typed array holds this script, and its C# wrapper keeps it
    // until the garbage collector runs, so one made for every source left the editor reporting the script still in use
    // when it closed. An empty list is not saved (_ValidateProperty), so saving reads no list from an ordinary source and
    // files keep the form they had.
    [IgnoreMember]
    private Godot.Collections.Array<InputSource> _parts;

    /// <summary>Whether putting <paramref name="child"/> among <paramref name="parent"/>'s parts would make it hold itself.</summary>
    [ApiTier(ApiTier.Tooling)]
    public static bool WouldCycle(InputSource parent, InputSource child) => ResourceGraph.WouldCycle(parent, child, PartsOf);

    // The parts a source holds directly: a composite's, in order; other sources hold none.
    private static IEnumerable<InputSource> PartsOf(InputSource source) => source._kind == SourceKind.Composite ? source.Parts : null;

    /// <summary>
    /// How deep composites inside composites are followed: users read parts down to this many composites. Deeper parts
    /// are left out, so a source nesting deeper (<see cref="CompositeDepth"/>) is invalid: the validator reports it and
    /// saving refuses it.
    /// </summary>
    [ApiTier(ApiTier.Tooling)]
    public const int MaxCompositeDepth = 8;

    /// <summary>
    /// How many composites deep this source goes (0: not a composite; 1: a composite of plain inputs), or null when it
    /// holds itself (<see cref="FindPartCycle"/>). Above <see cref="MaxCompositeDepth"/> its deepest parts are never read.
    /// </summary>
    [ApiTier(ApiTier.Tooling)]
    public int? CompositeDepth => FindPartCycle() != null ? null : DepthOf(this);

    [IgnoreMember]
    private static int DepthOf(InputSource source)
    {
        if (source == null || source._kind != SourceKind.Composite || source.Parts == null) return 0;
        int deepest = 0;
        foreach (var part in source.Parts) deepest = System.Math.Max(deepest, DepthOf(part));
        return deepest + 1;
    }

    /// <summary>Why a source cannot be saved or used whole (it holds itself, or nests too deep), or null when it can.</summary>
    [IgnoreMember]
    internal static string WhyUnsaveable(InputSource source)
    {
        if (source?.FindPartCycle() is { } cycle) return $"it contains itself through its parts ({cycle.Count} deep)";
        return source?.CompositeDepth is int depth && depth > MaxCompositeDepth
            ? $"it nests composites {depth} deep, and only {MaxCompositeDepth} are read"
            : null;
    }

    /// <summary>
    /// Why a source is not an input at all, or null when it is one: a sentinel joypad button or axis (Invalid, SdlMax,
    /// Max) or another value with no name, a side on a key that has none, an index below −1 (any), a value outside its
    /// enum, or a composite whose part count does not fit its mode (Axis1D 2 … Axis4D 8, Pose and Pose2D 1 to 4, Ray 1
    /// or 2). Such a source has no path (<see cref="InputSourcePath.Format"/>) and the validator reports it
    /// (<c>invalid-source</c>). Cycles and depth are <see cref="WhyUnsaveable"/>'s.
    /// </summary>
    [IgnoreMember]
    internal static string WhyInvalid(InputSource source) => WhyInvalid(source, 0);

    [IgnoreMember]
    private static string WhyInvalid(InputSource s, int depth)
    {
        if (s == null) return null;
        static bool Defined<T>(T value) where T : struct, System.Enum => System.Enum.IsDefined(value);
        string Device(int device) => device < SourceKey.AnyDevice ? $"its device index {device} is below −1 (any)" : null;
        string Keys(params Key[] keys)
        {
            if (!Defined(s.KeyMatch)) return $"its key match {(int)s.KeyMatch} is not one";
            foreach (var key in keys) if (key < 0) return $"its key code {(long)key} is negative";
            return null;
        }
        switch (s._kind)
        {
            case SourceKind.None or SourceKind.MouseMotion or SourceKind.MouseScreenMotion or SourceKind.MousePosition or SourceKind.MouseWheel
                or SourceKind.InputMapAction or SourceKind.Virtual:
                return null;
            case SourceKind.Key:
                if (!Defined(s.KeySide)) return $"its key side {(int)s.KeySide} is not one";
                if (s.KeySide != KeyLocation.Unspecified && !IsSidedKey(s.Key))
                    return $"{s.Key} has no left and right one (only Shift, Ctrl, Alt and Meta do): set Key Side to Unspecified";
                return Keys(s.Key);
            case SourceKind.KeyAxis1D: return Keys(s.NegativeKey, s.PositiveKey);
            case SourceKind.KeyAxis2D: return Keys(s.UpKey, s.DownKey, s.NegativeKey, s.PositiveKey);
            case SourceKind.MouseButton: return s.MouseButton < 0 ? $"mouse button {(long)s.MouseButton} is negative" : null;
            case SourceKind.JoyButton:
                if (s.RawIndex < -1) return $"its button number {s.RawIndex} is below −1 (by name)";
                if (s.RawIndex < 0 && !IsNamedJoyButton(s.JoyButton))
                    return $"{s.JoyButton} is not a joypad button (Invalid, SdlMax and Max mark the ends of Godot's list; a button by number is Raw Index)";
                return Device(s.Device);
            case SourceKind.JoyAxis:
                if (s.RawIndex < -1) return $"its axis number {s.RawIndex} is below −1 (by name)";
                if (s.RawIndex < 0 && !IsNamedJoyAxis(s.JoyAxis))
                    return $"{s.JoyAxis} is not a joypad axis (Invalid, SdlMax and Max mark the ends of Godot's list; an axis by number is Raw Index)";
                if (!Defined(s.AxisRange)) return $"its axis range {(int)s.AxisRange} is not one";
                return Device(s.Device);
            case SourceKind.JoyStick: return Defined(s.JoyStick) ? Device(s.Device) : $"its stick {(int)s.JoyStick} is not one";
            case SourceKind.Motion:
                if (!Defined(s.MotionSensor)) return $"its sensor {(int)s.MotionSensor} is not one";
                return s.MotionOfHandheld ? null : Device(s.Device);
            case SourceKind.JoyTouchpad:
                if (!Defined(s.TouchpadChannel)) return $"its touchpad channel {(int)s.TouchpadChannel} is not one";
                if (s.TouchpadIndex < 0) return $"its touchpad index {s.TouchpadIndex} is negative";
                return Device(s.Device);
            case SourceKind.Touch:
                if (!Defined(s.TouchChannel)) return $"its touch channel {(int)s.TouchChannel} is not one";
                return s.TouchIndex < SourceKey.AnyDevice ? $"its finger index {s.TouchIndex} is below −1 (any)" : null;
            case SourceKind.Pen: return Defined(s.PenChannel) ? null : $"its pen channel {(int)s.PenChannel} is not one";
            case SourceKind.Gesture: return Defined(s.GestureChannel) ? null : $"its gesture {(int)s.GestureChannel} is not one";
            case SourceKind.DeviceControl: return Device(s.Device);
            case SourceKind.Composite:
            {
                if (InputSourcePath.PartCounts(s.CompositeMode) is not { } counts) return $"its composite mode {(int)s.CompositeMode} is not one";
                var (min, max) = counts;
                int count = s.Parts.Count;
                if (count < min || count > max)
                    return min == max ? $"a {s.CompositeMode} composite has {min} parts, not {count}"
                        : max == min + 1 ? $"a {s.CompositeMode} composite has {min} or {max} parts, not {count}"
                        : $"a {s.CompositeMode} composite has {min} to {max} parts, not {count}";
                if (depth >= MaxCompositeDepth) return null;   // deeper is WhyUnsaveable's (a cycle, or too deep)
                for (int i = 0; i < count; i++)
                    if (WhyInvalid(s.Parts[i], depth + 1) is { } why) return $"part {i + 1}: {why}";
                return null;
            }
            default:
                return $"its kind {(int)s._kind} is not one";
        }
    }

    [System.ThreadStatic] private static int _partWalkDepth;

    /// <summary>
    /// For code that walks a composite's parts itself (formatting, naming, glyphs, saving): enters one level of parts.
    /// False beyond <see cref="MaxCompositeDepth"/> — only a composite holding itself goes there — and then the walk
    /// must stop there (without <see cref="LeaveParts"/>). Otherwise pair it with <see cref="LeaveParts"/> in a finally.
    /// </summary>
    [IgnoreMember]
    internal static bool EnterParts()
    {
        if (_partWalkDepth >= MaxCompositeDepth) return false;
        _partWalkDepth++;
        return true;
    }

    /// <summary>Leaves a level entered with <see cref="EnterParts"/>.</summary>
    [IgnoreMember]
    internal static void LeaveParts() => _partWalkDepth--;

    /// <summary>
    /// When this source holds a composite that contains itself through its parts (directly or deeper): the way there,
    /// from this source to the repeated one; null when there is none. Found by identity, so a part shared by two
    /// composites is not a cycle. Such a source is invalid: users read nothing from it, and the validator reports it
    /// (<c>source-cycle</c>).
    /// </summary>
    [ApiTier(ApiTier.Tooling)]
    public List<InputSource> FindPartCycle() => ResourceGraph.FindCycle(this, PartsOf);

    /// <summary>The device type of a <see cref="SourceKind.DeviceControl"/> source, as its backend registers it (e.g. "wheel", "xr").</summary>
    [Export] public string DeviceType { get => _deviceType; set => Edit(ref _deviceType, value ?? string.Empty); }

    [IgnoreMember]
    private string _deviceType = string.Empty;

    /// <summary>What a <see cref="SourceKind.Gesture"/> source reads.</summary>
    [Export] public GestureChannel GestureChannel { get => _gestureChannel; set => Edit(ref _gestureChannel, value); }
    [IgnoreMember]
    private GestureChannel _gestureChannel = GestureChannel.Pinch;

    /// <summary>The control name of a <see cref="SourceKind.DeviceControl"/> source (e.g. "steering", "left_hand/trigger").</summary>
    [Export] public string ControlName { get => _controlName; set => Edit(ref _controlName, value ?? string.Empty); }

    [IgnoreMember]
    private string _controlName = string.Empty;

    /// <summary>The joypad button read, honouring <see cref="RawIndex"/>.</summary>
    [IgnoreMember]
    internal JoyButton EffectiveJoyButton => RawIndex >= 0 ? (JoyButton)RawIndex : JoyButton;

    /// <summary>The joypad axis read, honouring <see cref="RawIndex"/>.</summary>
    [IgnoreMember]
    internal JoyAxis EffectiveJoyAxis => RawIndex >= 0 ? (JoyAxis)RawIndex : JoyAxis;

    [IgnoreMember]
    private int MotionDevice => MotionOfHandheld ? SourceKey.Handheld : Device;

    // ------------------------------------------------------------------
    //  Factories for code-built bindings
    // ------------------------------------------------------------------

    /// <summary>A key (its physical position by default, like WASD on any layout).</summary>
    public static InputSource ForKey(Key key, KeyMatch match = KeyMatch.Physical)
        => new() { Kind = SourceKind.Key, Key = key, KeyMatch = match };

    /// <summary>
    /// One side's Shift, Ctrl, Alt or Meta (<c>ForKey(Key.Shift, KeyLocation.Left)</c>). Only those keys come in a left
    /// and a right one: a side on any other key throws <see cref="System.ArgumentException"/> (it would never be pressed).
    /// </summary>
    public static InputSource ForKey(Key key, KeyLocation side, KeyMatch match = KeyMatch.Physical)
    {
        if (!System.Enum.IsDefined(side)) throw new System.ArgumentOutOfRangeException(nameof(side), side, "not a key side");
        if (side != KeyLocation.Unspecified && !IsSidedKey(key))
            throw new System.ArgumentException($"{key} has no left and right one: only Shift, Ctrl, Alt and Meta do", nameof(side));
        return new() { Kind = SourceKind.Key, Key = key, KeySide = side, KeyMatch = match };
    }

    /// <summary>A key from an event: the event's side for Shift, Ctrl, Alt and Meta, none for other keys.</summary>
    [IgnoreMember]
    internal static InputSource ForKeyEvent(Key key, KeyLocation side, KeyMatch match)
        => ForKey(key, IsSidedKey(key) && System.Enum.IsDefined(side) ? side : KeyLocation.Unspecified, match);

    /// <summary>Two keys as one axis: positive minus negative.</summary>
    public static InputSource ForKeyAxis1D(Key positive, Key negative, KeyMatch match = KeyMatch.Physical)
        => new() { Kind = SourceKind.KeyAxis1D, PositiveKey = positive, NegativeKey = negative, KeyMatch = match };

    /// <summary>Four keys as a 2D axis (up is −Y, like sticks).</summary>
    public static InputSource ForKeyAxis2D(Key up, Key down, Key left, Key right, KeyMatch match = KeyMatch.Physical)
        => new() { Kind = SourceKind.KeyAxis2D, UpKey = up, DownKey = down, NegativeKey = left, PositiveKey = right, KeyMatch = match };

    /// <summary>A mouse button (wheel directions included).</summary>
    public static InputSource ForMouseButton(MouseButton button) => new() { Kind = SourceKind.MouseButton, MouseButton = button };
    /// <summary>Mouse movement in viewport pixels, summed over the tick.</summary>
    public static InputSource ForMouseMotion() => new() { Kind = SourceKind.MouseMotion };
    /// <summary>Mouse movement in unscaled screen coordinates, summed over the tick. Suitable for captured mouse aim.</summary>
    public static InputSource ForMouseScreenMotion() => new() { Kind = SourceKind.MouseScreenMotion };
    /// <summary>The mouse position in viewport pixels.</summary>
    public static InputSource ForMousePosition() => new() { Kind = SourceKind.MousePosition };

    /// <summary>
    /// A joypad button (any pad the user uses, or one). Godot's sentinels (<see cref="JoyButton.Invalid"/>,
    /// <see cref="JoyButton.SdlMax"/>, <see cref="JoyButton.Max"/>) and other values with no name are not buttons: they
    /// throw <see cref="System.ArgumentOutOfRangeException"/> (a button by number is <see cref="ForJoyButtonIndex"/>).
    /// </summary>
    public static InputSource ForJoyButton(JoyButton button, int device = SourceKey.AnyDevice)
        => IsNamedJoyButton(button)
            ? new() { Kind = SourceKind.JoyButton, JoyButton = button, Device = device }
            : throw new System.ArgumentOutOfRangeException(nameof(button), button, "not a named joypad button (a button by number is ForJoyButtonIndex)");

    /// <summary>
    /// A joypad axis, or one half of it. Godot's sentinels (<see cref="JoyAxis.Invalid"/>, <see cref="JoyAxis.SdlMax"/>,
    /// <see cref="JoyAxis.Max"/>) and other values with no name are not axes: they throw
    /// <see cref="System.ArgumentOutOfRangeException"/> (an axis by number is <see cref="ForJoyAxisIndex"/>).
    /// </summary>
    public static InputSource ForJoyAxis(JoyAxis axis, int device = SourceKey.AnyDevice, JoyAxisRange range = JoyAxisRange.Full)
        => IsNamedJoyAxis(axis)
            ? new() { Kind = SourceKind.JoyAxis, JoyAxis = axis, Device = device, AxisRange = range }
            : throw new System.ArgumentOutOfRangeException(nameof(axis), axis, "not a named joypad axis (an axis by number is ForJoyAxisIndex)");

    // The named buttons and axes: A … Touchpad, LeftX … TriggerRight (below Godot's SdlMax sentinel).
    [IgnoreMember]
    internal static bool IsNamedJoyButton(JoyButton button) => button >= JoyButton.A && button < JoyButton.SdlMax;
    [IgnoreMember]
    internal static bool IsNamedJoyAxis(JoyAxis axis) => axis >= JoyAxis.LeftX && axis < JoyAxis.SdlMax;

    /// <summary>A joypad button from an event: by name when it has one, else by number; null for none (Invalid).</summary>
    [IgnoreMember]
    internal static InputSource ForJoyButtonEvent(JoyButton button, int device)
        => IsNamedJoyButton(button) ? ForJoyButton(button, device) : button >= 0 ? ForJoyButtonIndex((int)button, device) : null;

    /// <summary>A joypad axis (or half) from an event: by name when it has one, else by number; null for none (Invalid).</summary>
    [IgnoreMember]
    internal static InputSource ForJoyAxisEvent(JoyAxis axis, int device, JoyAxisRange range)
        => IsNamedJoyAxis(axis) ? ForJoyAxis(axis, device, range) : axis >= 0 ? ForJoyAxisIndex((int)axis, device, range) : null;

    /// <summary>Both axes of a stick, from one pad.</summary>
    public static InputSource ForJoyStick(JoyStickSide side, int device = SourceKey.AnyDevice)
        => new() { Kind = SourceKind.JoyStick, JoyStick = side, Device = device };

    /// <summary>A Godot InputMap action, by name.</summary>
    public static InputSource ForInputMapAction(string action) => new() { Kind = SourceKind.InputMapAction, InputMapAction = action };
    /// <summary>A named virtual control, set from code or on-screen controls.</summary>
    public static InputSource ForVirtual(string name) => new() { Kind = SourceKind.Virtual, VirtualName = name };
    /// <summary>No input (for bindings driven only by triggers, like macros).</summary>
    public static InputSource Nothing() => new() { Kind = SourceKind.None };

    /// <summary>What kind of quantity this source produces.</summary>
    public ValueNature Nature => NatureAt(0);

    [IgnoreMember]
    private ValueNature NatureAt(int depth) => _kind switch
    {
        SourceKind.MouseMotion or SourceKind.MouseScreenMotion or SourceKind.MouseWheel or SourceKind.Gesture => ValueNature.Delta,
        SourceKind.Composite => depth < MaxCompositeDepth && Parts.Count > 0 && Parts[^1] != null ? Parts[^1].NatureAt(depth + 1) : ValueNature.State,
        SourceKind.MousePosition => ValueNature.Absolute,
        SourceKind.DeviceControl => DeviceControlNature(),
        SourceKind.Motion when MotionSensor == MotionSensor.Gyroscope => ValueNature.Rate,
        SourceKind.JoyTouchpad => TouchpadChannel is TouchpadChannel.Position or TouchpadChannel.SecondPosition ? ValueNature.Absolute : ValueNature.State,
        SourceKind.Touch => TouchChannel switch
        {
            TouchChannel.Drag => ValueNature.Delta,
            TouchChannel.Position => ValueNature.Absolute,
            _ => ValueNature.State,
        },
        _ => ValueNature.State,
    };

    // A device control's nature, as its backend describes it (ControlNatures), kept until a source edit or a newly
    // learned nature: the runtime reads Nature on every evaluation, so the answer costs two comparisons, not a lookup.
    [IgnoreMember]
    private ValueNature DeviceControlNature()
    {
        int learned = ControlNatures.Version, edits = _editVersion;
        if (_natureLearnedAt != learned || _natureEditsAt != edits)
        {
            _deviceControlNature = ControlNatures.Of(DeviceType, ControlName);
            _natureLearnedAt = learned;
            _natureEditsAt = edits;
        }
        return _deviceControlNature;
    }

    [IgnoreMember]
    private ValueNature _deviceControlNature;
    [IgnoreMember]
    private int _natureLearnedAt = -1, _natureEditsAt = -1;

    /// <summary>
    /// How many axes the input's value has — a button, trigger or pressure 1; a stick, a finger's position or a pen's
    /// tilt 2; a motion sensor 3 — or null when nothing about the input says: a virtual control or device control (set
    /// to any vector), a whole touch or pen sample, a pose or ray composite. Then only its samples tell. The validator
    /// and macro steps both go by this.
    /// </summary>
    public int? Axes => AxesAt(0);

    private int? AxesAt(int depth)
    {
        switch (_kind)
        {
            case SourceKind.None:
                return null;
            case SourceKind.KeyAxis2D:
            case SourceKind.MouseMotion:
            case SourceKind.MouseScreenMotion:
            case SourceKind.MousePosition:
            case SourceKind.MouseWheel:
            case SourceKind.JoyStick:
                return 2;
            case SourceKind.Motion:
                return 3;
            case SourceKind.JoyTouchpad:
                return TouchpadChannel is TouchpadChannel.Position or TouchpadChannel.SecondPosition ? 2 : 1;
            case SourceKind.Touch:
                return TouchChannel switch
                {
                    TouchChannel.Position or TouchChannel.Drag or TouchChannel.Velocity => 2,
                    TouchChannel.Contact => null,
                    _ => 1,
                };
            case SourceKind.Pen:
                return PenChannel switch { PenChannel.Tilt => 2, PenChannel.Sample => null, _ => 1 };
            case SourceKind.Gesture:
                return GestureChannel is GestureChannel.TwoFingerDrag or GestureChannel.Swipe ? 2 : 1;
            case SourceKind.InputMapAction:
                return 1;   // the action's strength
            case SourceKind.Virtual:
            case SourceKind.DeviceControl:
                return null;
            case SourceKind.Composite:
                switch (CompositeMode)
                {
                    case CompositeMode.Axis1D: return 1;
                    case CompositeMode.Axis2D: return 2;
                    case CompositeMode.Axis3D: return 3;
                    case CompositeMode.Axis4D: return 4;
                    case CompositeMode.WithModifiers:
                        // The main input (the last part) gives the value.
                        return depth < MaxCompositeDepth && Parts.Count > 0 && Parts[^1] != null ? Parts[^1].AxesAt(depth + 1) : null;
                    case CompositeMode.AnyOf:
                        // The strongest part: as wide as the widest, when every part says.
                        int? widest = null;
                        if (depth >= MaxCompositeDepth) return null;
                        foreach (var part in Parts)
                        {
                            if (part == null) continue;
                            if (part.AxesAt(depth + 1) is not int axes) return null;
                            widest = System.Math.Max(widest ?? 0, axes);
                        }
                        return widest;
                    default:
                        return null;   // poses and rays are structured samples
                }
            default:
                return 1;
        }
    }

    /// <summary>A touch channel of any finger or one finger.</summary>
    public static InputSource ForTouch(TouchChannel channel, int finger = SourceKey.AnyDevice)
        => new() { Kind = SourceKind.Touch, TouchChannel = channel, TouchIndex = finger };

    /// <summary>Scrolling per tick, wheel and trackpad (down and right positive).</summary>
    public static InputSource ForMouseWheel() => new() { Kind = SourceKind.MouseWheel };
    /// <summary>A touch or trackpad gesture.</summary>
    public static InputSource ForGesture(GestureChannel channel) => new() { Kind = SourceKind.Gesture, GestureChannel = channel };
    /// <summary>A pen channel.</summary>
    public static InputSource ForPen(PenChannel channel) => new() { Kind = SourceKind.Pen, PenChannel = channel };

    /// <summary>A motion sensor of the handheld device (<paramref name="joypad"/> null) or of a joypad (an index, or −1 for any).</summary>
    public static InputSource ForMotion(MotionSensor sensor, int? joypad = null)
        => new() { Kind = SourceKind.Motion, MotionSensor = sensor, MotionOfHandheld = joypad == null, Device = joypad ?? SourceKey.AnyDevice };

    /// <summary>A channel of a joypad's touchpad (any pad, or one).</summary>
    public static InputSource ForJoyTouchpad(TouchpadChannel channel, int device = SourceKey.AnyDevice, int touchpad = 0)
        => new() { Kind = SourceKind.JoyTouchpad, TouchpadChannel = channel, Device = device, TouchpadIndex = touchpad };

    /// <summary>A joypad button by number (any pad, or one).</summary>
    public static InputSource ForJoyButtonIndex(int index, int device = SourceKey.AnyDevice)
        => new() { Kind = SourceKind.JoyButton, RawIndex = index, Device = device };

    /// <summary>A joypad axis by number (any pad, or one).</summary>
    public static InputSource ForJoyAxisIndex(int index, int device = SourceKey.AnyDevice, JoyAxisRange range = JoyAxisRange.Full)
        => new() { Kind = SourceKind.JoyAxis, RawIndex = index, Device = device, AxisRange = range };

    /// <summary>A named control of a custom device (see <see cref="InputBackend"/>).</summary>
    public static InputSource ForDeviceControl(string deviceType, string control, int device = SourceKey.AnyDevice)
        => new() { Kind = SourceKind.DeviceControl, DeviceType = deviceType, ControlName = control, Device = device };

    /// <summary>A composite of other sources.</summary>
    public static InputSource Composite(CompositeMode mode, params InputSource[] parts)
    {
        var source = new InputSource { Kind = SourceKind.Composite, CompositeMode = mode };
        foreach (var part in parts) source.Parts.Add(part);
        return source;
    }

    /// <summary>True for composites that build axes from inputs pushing one way (<see cref="CompositeMode.Axis1D"/> to <see cref="CompositeMode.Axis4D"/>).</summary>
    public bool IsAxisComposite => _kind == SourceKind.Composite && CompositeMode is CompositeMode.Axis1D or CompositeMode.Axis2D or CompositeMode.Axis3D or CompositeMode.Axis4D;

    /// <summary>A key that only counts while modifier keys are held: <c>WithModifiers(Key.S, Key.Ctrl)</c>.</summary>
    public static InputSource WithModifiers(Key key, params Key[] modifiers)
    {
        var parts = new InputSource[modifiers.Length + 1];
        for (int i = 0; i < modifiers.Length; i++) parts[i] = ForKey(modifiers[i]);
        parts[^1] = ForKey(key);
        return Composite(CompositeMode.WithModifiers, parts);
    }

    // ------------------------------------------------------------------
    //  Reading
    // ------------------------------------------------------------------

    /// <summary>Reads this source's value through a reader (normally the user's masked raw state).</summary>
    [IgnoreMember]
    private static Vector4 V4(float x, float y, float z) => new(x, y, z, 0f);

    /// <summary>Reads the source's value (up to four components) through a reader.</summary>
    internal Vector4 Read(ISourceReader reader)
    {
        switch (_kind)
        {
            case SourceKind.Key:
                return Scalar(reader, SourceKey.ForKey(Key, KeyMatch, KeySide));

            case SourceKind.KeyAxis1D:
                return V4(KeyAxis(reader, NegativeKey, PositiveKey, Opposing), 0f, 0f);

            case SourceKind.KeyAxis2D:
                return V4(KeyAxis(reader, NegativeKey, PositiveKey, Opposing), KeyAxis(reader, UpKey, DownKey, OpposingVertical), 0f);

            case SourceKind.MouseButton:
                return Scalar(reader, SourceKey.ForMouseButton(MouseButton));

            case SourceKind.MouseMotion:
                return reader.Read(SourceKey.MouseMotion);

            case SourceKind.MouseScreenMotion:
                return reader.Read(SourceKey.MouseScreenMotion);

            case SourceKind.MousePosition:
                return reader.Read(SourceKey.MousePosition);

            case SourceKind.JoyButton:
                return Scalar(reader, SourceKey.ForJoyButton(EffectiveJoyButton, Device));

            case SourceKind.JoyAxis:
            {
                float v = reader.Read(SourceKey.ForJoyAxis(EffectiveJoyAxis, Device)).X;
                return V4(AxisRange switch
                {
                    JoyAxisRange.Positive => Mathf.Max(v, 0f),
                    JoyAxisRange.Negative => Mathf.Max(-v, 0f),
                    _ => v,
                }, 0f, 0f);
            }

            case SourceKind.JoyStick:
            {
                // Both axes from the same pad: two pads never combine into a direction neither points.
                var (x, y) = StickAxes(JoyStick);
                var stick = reader.ReadStick(x, y, Device);
                return V4(stick.X, stick.Y, 0f);
            }

            case SourceKind.InputMapAction:
                return Scalar(reader, SourceKey.ForInputMapAction(_inputMapAction));

            case SourceKind.Virtual:
                return reader.Read(SourceKey.ForVirtual(VirtualName));

            case SourceKind.Touch:
                return reader.Read(SourceKey.ForTouch(TouchChannel, TouchIndex));

            case SourceKind.MouseWheel:
                return reader.Read(SourceKey.MouseWheel);

            case SourceKind.Gesture:
                return reader.Read(SourceKey.ForGesture(GestureChannel));

            case SourceKind.Pen:
                return reader.Read(SourceKey.ForPen(PenChannel));

            case SourceKind.Motion:
                return reader.Read(SourceKey.ForMotion(MotionSensor, MotionDevice));

            case SourceKind.JoyTouchpad:
                return reader.Read(SourceKey.ForTouchpad(TouchpadChannel, Device, TouchpadIndex));

            case SourceKind.DeviceControl:
                return reader.Read(SourceKey.ForDeviceControl(DeviceType, ControlName, Device));

            case SourceKind.Composite:
                return ReadComposite(reader, 0);

            default:
                return Vector4.Zero;
        }
    }

    /// <summary>Adds every raw channel this source reads to <paramref name="keys"/>.</summary>
    internal void CollectKeys(List<SourceKey> keys) => CollectKeys(keys, 0);

    private void CollectKeys(List<SourceKey> keys, int depth)
    {
        switch (_kind)
        {
            case SourceKind.Key:
                keys.Add(SourceKey.ForKey(Key, KeyMatch, KeySide));
                break;
            case SourceKind.KeyAxis1D:
                keys.Add(SourceKey.ForKey(PositiveKey, KeyMatch));
                keys.Add(SourceKey.ForKey(NegativeKey, KeyMatch));
                break;
            case SourceKind.KeyAxis2D:
                keys.Add(SourceKey.ForKey(PositiveKey, KeyMatch));
                keys.Add(SourceKey.ForKey(NegativeKey, KeyMatch));
                keys.Add(SourceKey.ForKey(UpKey, KeyMatch));
                keys.Add(SourceKey.ForKey(DownKey, KeyMatch));
                break;
            case SourceKind.MouseButton:
                keys.Add(SourceKey.ForMouseButton(MouseButton));
                break;
            case SourceKind.MouseMotion:
                keys.Add(SourceKey.MouseMotion);
                break;
            case SourceKind.MouseScreenMotion:
                keys.Add(SourceKey.MouseScreenMotion);
                break;
            case SourceKind.MousePosition:
                keys.Add(SourceKey.MousePosition);
                break;
            case SourceKind.JoyButton:
                keys.Add(SourceKey.ForJoyButton(EffectiveJoyButton, Device));
                break;
            case SourceKind.JoyAxis:
                keys.Add(SourceKey.ForJoyAxis(EffectiveJoyAxis, Device));
                break;
            case SourceKind.MouseWheel:
                keys.Add(SourceKey.MouseWheel);
                break;
            case SourceKind.Gesture:
                keys.Add(SourceKey.ForGesture(GestureChannel));
                break;
            case SourceKind.Pen when PenChannel == PenChannel.Sample:
                keys.Add(SourceKey.ForPen(PenChannel.Pressure));
                keys.Add(SourceKey.ForPen(PenChannel.Tilt));
                keys.Add(SourceKey.ForPen(PenChannel.Eraser));
                break;
            case SourceKind.Pen:
                keys.Add(SourceKey.ForPen(PenChannel));
                break;
            case SourceKind.Motion:
                keys.Add(SourceKey.ForMotion(MotionSensor, MotionDevice));
                break;
            case SourceKind.JoyTouchpad:
                keys.Add(SourceKey.ForTouchpad(TouchpadChannel, Device, TouchpadIndex));
                break;
            case SourceKind.DeviceControl:
                keys.Add(SourceKey.ForDeviceControl(DeviceType, ControlName, Device));
                break;
            case SourceKind.Composite:
                if (depth < MaxCompositeDepth)   // a composite holding itself stops here (it is invalid: see FindPartCycle)
                    foreach (var part in Parts) part?.CollectKeys(keys, depth + 1);
                break;
            case SourceKind.JoyStick:
            {
                var (x, y) = StickAxes(JoyStick);
                keys.Add(SourceKey.ForJoyAxis(x, Device));
                keys.Add(SourceKey.ForJoyAxis(y, Device));
                break;
            }
            case SourceKind.InputMapAction:
                keys.Add(SourceKey.ForInputMapAction(_inputMapAction));
                break;
            case SourceKind.Virtual:
                keys.Add(SourceKey.ForVirtual(VirtualName));
                break;
            case SourceKind.Touch when TouchChannel == TouchChannel.Contact:
                // A contact is the finger's whole sample: it reads (and consumes) all of its channels.
                keys.Add(SourceKey.ForTouch(TouchChannel.Pressed, TouchIndex));
                keys.Add(SourceKey.ForTouch(TouchChannel.Position, TouchIndex));
                keys.Add(SourceKey.ForTouch(TouchChannel.Drag, TouchIndex));
                keys.Add(SourceKey.ForTouch(TouchChannel.Pressure, TouchIndex));
                keys.Add(SourceKey.ForTouch(TouchChannel.Velocity, TouchIndex));
                break;
            case SourceKind.Touch:
                keys.Add(SourceKey.ForTouch(TouchChannel, TouchIndex));
                break;
        }
    }

    /// <summary>
    /// Adds to <paramref name="into"/> what a consuming binding reading this source claims from the contexts below it, as
    /// a flat program evaluated by <see cref="ClaimShape.CollectInUse"/>: worked out when the plan is compiled (as the
    /// channels a binding reads are), so a claim never walks the source's parts while input is evaluated. What is in use:
    /// <list type="bullet">
    /// <item>A plain input (a key, a button, a half of an axis, scrolling, motion, a sensor, a gesture, a device control,
    /// an InputMap action, a virtual control): while it reads non-zero (or is a tracked pose).</item>
    /// <item>A stick: both of its axes on a pad while it is off centre there.</item>
    /// <item>A touch input: its channel of a finger while that finger is down; a contact takes all of the finger's
    /// channels. A pen sample: all of its channels while any reads non-zero.</item>
    /// <item>Key axes and composites of parts (axes, any-of, poses, rays): each part that is in use, on its own, so two
    /// opposing keys held together are both in use whatever their sum.</item>
    /// <item>A key with modifiers (Ctrl + S): all of its parts while every one of them is in use, none otherwise.</item>
    /// </list>
    /// An input on any device or finger is claimed on each device or finger that gives it input, on its own.
    /// </summary>
    internal void CompileInUse(List<ClaimNode> into) => CompileInUse(into, 0);

    private void CompileInUse(List<ClaimNode> into, int depth)
    {
        switch (_kind)
        {
            case SourceKind.None:
                into.Add(new ClaimNode(ClaimOp.Nothing, default, default, 0, 1));
                return;
            case SourceKind.Composite:
            {
                if (depth >= MaxCompositeDepth || Parts.Count == 0)
                {
                    into.Add(new ClaimNode(ClaimOp.Nothing, default, default, 0, 1));
                    return;
                }
                int at = into.Count;
                into.Add(default);
                foreach (var part in Parts)
                {
                    if (part != null) part.CompileInUse(into, depth + 1);
                    else into.Add(new ClaimNode(ClaimOp.Nothing, default, default, 0, 1));
                }
                into[at] = new ClaimNode(CompositeMode == CompositeMode.WithModifiers ? ClaimOp.AllOf : ClaimOp.AnyOf, default, default, 0, into.Count - at);
                return;
            }
            case SourceKind.KeyAxis1D or SourceKind.KeyAxis2D:
            {
                int at = into.Count;
                into.Add(default);
                into.Add(ClaimNode.Channel(SourceKey.ForKey(PositiveKey, KeyMatch)));
                into.Add(ClaimNode.Channel(SourceKey.ForKey(NegativeKey, KeyMatch)));
                if (_kind == SourceKind.KeyAxis2D)
                {
                    into.Add(ClaimNode.Channel(SourceKey.ForKey(UpKey, KeyMatch)));
                    into.Add(ClaimNode.Channel(SourceKey.ForKey(DownKey, KeyMatch)));
                }
                into[at] = new ClaimNode(ClaimOp.AnyOf, default, default, 0, into.Count - at);
                return;
            }
            case SourceKind.JoyAxis:
                into.Add(new ClaimNode(ClaimOp.AxisHalf, SourceKey.ForJoyAxis(EffectiveJoyAxis, Device), default, (int)AxisRange, 1));
                return;
            case SourceKind.JoyStick:
            {
                var (x, y) = StickAxes(JoyStick);
                into.Add(new ClaimNode(ClaimOp.Stick, SourceKey.ForJoyAxis(x, Device), SourceKey.ForJoyAxis(y, Device), 0, 1));
                return;
            }
            case SourceKind.Touch:
                into.Add(new ClaimNode(ClaimOp.Finger, default, default, TouchIndex, 1, TouchChannel));
                return;
            default:
            {
                // One channel (or a pen sample's channels, together).
                var keys = new List<SourceKey>(4);
                CollectKeys(keys, depth);
                if (keys.Count == 0)
                {
                    into.Add(new ClaimNode(ClaimOp.Nothing, default, default, 0, 1));
                    return;
                }
                if (keys.Count == 1)
                {
                    into.Add(ClaimNode.Channel(keys[0]));
                    return;
                }
                into.Add(new ClaimNode(ClaimOp.Sample, default, default, 0, keys.Count + 1));
                foreach (var key in keys) into.Add(ClaimNode.Channel(key));
                return;
            }
        }
    }

    /// <summary>
    /// Builds a source from a press event, or returns null when the event is not a press this can
    /// bind: a key (matched as <paramref name="keyMatch"/>), a mouse button or wheel notch, a joypad
    /// button, or a joypad axis pushed at least <paramref name="axisThreshold"/> (as the half axis in
    /// the pushed direction). Joypad sources take the event's device unless <paramref name="anyJoypad"/>.
    /// </summary>
    public static InputSource FromEvent(InputEvent @event, KeyMatch keyMatch = KeyMatch.Physical, float axisThreshold = 0.5f, bool anyJoypad = true)
    {
        int device = anyJoypad ? SourceKey.AnyDevice : @event?.Device ?? SourceKey.AnyDevice;
        switch (@event)
        {
            case InputEventKey key when key.Pressed && !key.Echo:
            {
                var code = keyMatch switch
                {
                    KeyMatch.Logical => key.Keycode,
                    KeyMatch.Label => key.KeyLabel,
                    _ => key.PhysicalKeycode,
                };
                if (code != Key.None) return ForKeyEvent(code, key.Location, keyMatch);
                // Hand-made events may only carry the logical code.
                return key.Keycode != Key.None ? ForKeyEvent(key.Keycode, key.Location, KeyMatch.Logical) : null;
            }
            case InputEventMouseButton mouse when mouse.Pressed:
                return ForMouseButton(mouse.ButtonIndex);
            case InputEventJoypadButton button when button.Pressed:
                return ForJoyButtonEvent(button.ButtonIndex, device);
            case InputEventJoypadMotion motion when Mathf.Abs(motion.AxisValue) >= Mathf.Max(axisThreshold, 0.01f):
                return ForJoyAxisEvent(motion.Axis, device, motion.AxisValue > 0f ? JoyAxisRange.Positive : JoyAxisRange.Negative);
            default:
                return null;
        }
    }

    /// <summary>
    /// Whether two sources read any of the same input channels on the same device (a source reading
    /// any device overlaps every device). Opposite halves of one joypad axis do not overlap.
    /// </summary>
    public bool Overlaps(InputSource other)
    {
        if (other == null) return false;
        var mine = new List<SourceKey>();
        var theirs = new List<SourceKey>();
        CollectKeys(mine);
        other.CollectKeys(theirs);
        return Overlaps(this, mine, other, theirs);
    }

    /// <summary>
    /// <see cref="Overlaps(InputSource)"/> for two sources whose channels were collected already (<see cref="CollectKeys"/>),
    /// so checking many pairs reads each source once.
    /// </summary>
    [IgnoreMember]
    internal static bool Overlaps(InputSource a, List<SourceKey> aKeys, InputSource b, List<SourceKey> bKeys)
    {
        if (a == null || b == null || aKeys == null || bKeys == null) return false;
        if (a._kind == SourceKind.JoyAxis && b._kind == SourceKind.JoyAxis && a.JoyAxis == b.JoyAxis
            && a.AxisRange != JoyAxisRange.Full && b.AxisRange != JoyAxisRange.Full && a.AxisRange != b.AxisRange)
            return false;   // opposite halves of one axis
        // Same channel on the same device (or finger); "any device" overlaps every device.
        foreach (var x in aKeys)
            foreach (var y in bKeys)
                if (x.WithoutMouseCoordinateSpace().WithoutDevice() == y.WithoutMouseCoordinateSpace().WithoutDevice()
                    && (x.Device == SourceKey.AnyDevice || y.Device == SourceKey.AnyDevice || x.Device == y.Device))
                    return true;
        return false;
    }

    /// <summary>
    /// Whether two sources are a rebinding conflict: the same input, or one press that fires both. A chord
    /// (<see cref="CompositeMode.WithModifiers"/>) is its main input (its last part) and its modifiers (the other parts);
    /// any other source is its own main input, with no modifiers. Two sources conflict when their main inputs overlap
    /// (<see cref="Overlaps(InputSource)"/>) and the modifiers of one are all among the other's: S and Ctrl + S (pressing
    /// Ctrl + S fires S too, as every binding whose inputs are held fires), Ctrl + S and Ctrl + Shift + S, Ctrl + S twice.
    /// Two chords of the same parts in another order conflict too (Ctrl + Shift and Shift + Ctrl). A chord's modifier that
    /// is another source's main input is no conflict (Ctrl alone and Ctrl + S), nor are chords whose modifiers differ
    /// (Ctrl + S and Shift + S). Any other composite conflicts where one of its parts does. Across contexts a consuming higher-priority context still hides every input its
    /// bindings read from the contexts below, modifiers included.
    /// </summary>
    [IgnoreMember]
    internal static bool Conflicts(InputSource a, InputSource b) => Conflicts(a, b, 0);

    [IgnoreMember]
    private static bool Conflicts(InputSource a, InputSource b, int depth)
    {
        if (a == null || b == null || a._kind == SourceKind.None || b._kind == SourceKind.None || depth >= MaxCompositeDepth) return false;
        // Any other composite (axes from parts, the strongest of several, a pose) conflicts where one of its parts does:
        // a four-way composite with a chord for a part is that chord there.
        if (IsCompositeOfParts(a))
        {
            foreach (var part in a.Parts)
                if (Conflicts(part, b, depth + 1)) return true;
            return false;
        }
        if (IsCompositeOfParts(b)) return Conflicts(b, a, depth);
        var (aMain, aModifiers) = SplitChord(a);
        var (bMain, bModifiers) = SplitChord(b);
        if (aMain == null || bMain == null) return false;
        if (aMain.Overlaps(bMain) && (AllAmong(aModifiers, bModifiers) || AllAmong(bModifiers, aModifiers))) return true;
        // The same parts in another order: Ctrl + Shift and Shift + Ctrl read the same, whichever is last.
        if (aModifiers.Count == 0 || bModifiers.Count == 0 || aModifiers.Count != bModifiers.Count) return false;
        aModifiers.Add(aMain);
        bModifiers.Add(bMain);
        return AllAmong(aModifiers, bModifiers) && AllAmong(bModifiers, aModifiers);

        static bool AllAmong(List<InputSource> these, List<InputSource> those)
        {
            foreach (var x in these)
            {
                bool found = false;
                foreach (var y in those)
                    if (x.Overlaps(y)) { found = true; break; }
                if (!found) return false;
            }
            return true;
        }
    }

    [IgnoreMember]
    private static bool IsCompositeOfParts(InputSource source) => source._kind == SourceKind.Composite && source.CompositeMode != CompositeMode.WithModifiers;

    // A chord's main input (its last part, through nested chords) and its modifiers (every other part; empty parts read
    // nothing and are left out). Any other source is its own main input.
    private static (InputSource Main, List<InputSource> Modifiers) SplitChord(InputSource source)
    {
        var modifiers = new List<InputSource>();
        for (int depth = 0; depth < MaxCompositeDepth && source is { _kind: SourceKind.Composite, CompositeMode: CompositeMode.WithModifiers }
            && source.Parts.Count > 0; depth++)
        {
            for (int i = 0; i < source.Parts.Count - 1; i++)
                if (source.Parts[i] is { } part && part._kind != SourceKind.None) modifiers.Add(part);
            source = source.Parts[^1];
        }
        return (source, modifiers);
    }

    /// <summary>
    /// The parts a user can rebind one by one: the keys of a key composite (negative, positive / up,
    /// down, left, right), or the parts of a composite. A plain source has itself as its only part.
    /// </summary>
    public System.Collections.Generic.List<InputSource> GetParts()
    {
        var parts = new System.Collections.Generic.List<InputSource>();
        switch (_kind)
        {
            case SourceKind.KeyAxis1D:
                parts.Add(ForKey(NegativeKey, KeyMatch));
                parts.Add(ForKey(PositiveKey, KeyMatch));
                break;
            case SourceKind.KeyAxis2D:
                parts.Add(ForKey(UpKey, KeyMatch));
                parts.Add(ForKey(DownKey, KeyMatch));
                parts.Add(ForKey(NegativeKey, KeyMatch));
                parts.Add(ForKey(PositiveKey, KeyMatch));
                break;
            case SourceKind.Composite:
                foreach (var part in Parts) parts.Add(part);
                break;
            default:
                parts.Add(this);
                break;
        }
        return parts;
    }

    /// <summary>
    /// A copy of this source with one part replaced. Key composites stay key composites when the new
    /// part is a key with the same matching; otherwise they become a composite of sources.
    /// </summary>
    public InputSource WithPart(int index, InputSource part)
    {
        var parts = GetParts();
        if (index < 0 || index >= parts.Count) return (InputSource)Duplicate(true);
        if (_kind is not (SourceKind.KeyAxis1D or SourceKind.KeyAxis2D or SourceKind.Composite)) return part == null ? Nothing() : (InputSource)part.Duplicate(true);

        bool keyStaysKey = part != null && part.Kind == SourceKind.Key && part.KeyMatch == KeyMatch && part.KeySide == KeyLocation.Unspecified;
        if (keyStaysKey && _kind != SourceKind.Composite)
        {
            var copy = (InputSource)Duplicate(true);
            if (_kind == SourceKind.KeyAxis1D)
            {
                if (index == 0) copy.NegativeKey = part.Key; else copy.PositiveKey = part.Key;
            }
            else
            {
                switch (index)
                {
                    case 0: copy.UpKey = part.Key; break;
                    case 1: copy.DownKey = part.Key; break;
                    case 2: copy.NegativeKey = part.Key; break;
                    default: copy.PositiveKey = part.Key; break;
                }
            }
            return copy;
        }

        var mode = _kind switch
        {
            SourceKind.KeyAxis1D => CompositeMode.Axis1D,
            SourceKind.KeyAxis2D => CompositeMode.Axis2D,
            _ => CompositeMode,
        };
        var result = new InputSource { Kind = SourceKind.Composite, CompositeMode = mode, Opposing = Opposing, OpposingVertical = OpposingVertical };
        for (int i = 0; i < parts.Count; i++)
            result.Parts.Add(i == index ? (part == null ? Nothing() : (InputSource)part.Duplicate(true)) : (InputSource)parts[i].Duplicate(true));
        return result;
    }

    /// <summary>A short human-readable description, e.g. "Key Space" or "Joy LeftX".</summary>
    public string Describe() => Describe(0);

    [IgnoreMember]
    private string Describe(int depth) => _kind switch
    {
        SourceKind.None => "None",
        SourceKind.Key => $"Key {Key}",
        SourceKind.KeyAxis1D => $"Keys {NegativeKey}/{PositiveKey}",
        SourceKind.KeyAxis2D => $"Keys {UpKey}/{NegativeKey}/{DownKey}/{PositiveKey}",
        SourceKind.MouseButton => $"Mouse {MouseButton}",
        SourceKind.MouseMotion => "Mouse motion",
        SourceKind.MouseScreenMotion => "Mouse screen motion",
        SourceKind.MousePosition => "Mouse position",
        SourceKind.JoyButton => $"Joy {JoyButton}",
        SourceKind.JoyAxis => AxisRange switch
        {
            JoyAxisRange.Positive => $"Joy {JoyAxis}+",
            JoyAxisRange.Negative => $"Joy {JoyAxis}-",
            _ => $"Joy {JoyAxis}",
        },
        SourceKind.JoyStick => $"Joy {JoyStick} stick",
        SourceKind.InputMapAction => $"InputMap {_inputMapAction}",
        SourceKind.Virtual => $"Virtual {VirtualName}",
        SourceKind.Touch => TouchIndex < 0 ? $"Touch {TouchChannel}" : $"Touch {TouchIndex} {TouchChannel}",
        SourceKind.MouseWheel => "Mouse wheel",
        SourceKind.Gesture => $"Gesture {GestureChannel}",
        SourceKind.Pen => $"Pen {PenChannel}",
        SourceKind.Motion => MotionOfHandheld ? $"Device {MotionSensor}" : $"Joy {MotionSensor}",
        SourceKind.JoyTouchpad => $"Joy touchpad{(TouchpadIndex > 0 ? " " + TouchpadIndex : "")} {TouchpadChannel}",
        SourceKind.DeviceControl => $"{DeviceType} {ControlName}",
        SourceKind.Composite => DescribeComposite(depth),
        _ => _kind.ToString(),
    };

    private static Vector4 Scalar(ISourceReader reader, in SourceKey key) => reader.Read(key);

    private float KeyAxis(ISourceReader reader, Key negative, Key positive, OpposingInputs rule)
    {
        var negKey = SourceKey.ForKey(negative, KeyMatch);
        var posKey = SourceKey.ForKey(positive, KeyMatch);
        float neg = Scalar(reader, negKey).X, pos = Scalar(reader, posKey).X;
        return Resolve(neg, pos, rule, reader, negKey, posKey);
    }

    /// <summary>One axis from its two opposing strengths, under an <see cref="OpposingInputs"/> rule.</summary>
    internal static float Resolve(float neg, float pos, OpposingInputs rule, ISourceReader reader, in SourceKey negKey, in SourceKey posKey)
    {
        if (rule == OpposingInputs.Neutral || neg <= 0f || pos <= 0f) return pos - neg;
        switch (rule)
        {
            case OpposingInputs.NegativeWins: return -neg;
            case OpposingInputs.PositiveWins: return pos;
            default:
            {
                ulong negOrder = reader.PressOrder(negKey), posOrder = reader.PressOrder(posKey);
                bool positiveLater = posOrder >= negOrder;
                return (rule == OpposingInputs.LastWins) == positiveLater ? pos : -neg;
            }
        }
    }

    [System.ThreadStatic] private static List<SourceKey> _orderScratch;

    /// <summary>The latest press among a part's channels.</summary>
    private static ulong PartOrder(ISourceReader reader, InputSource part)
    {
        if (part == null) return 0;
        var keys = _orderScratch ??= new List<SourceKey>();
        keys.Clear();
        part.CollectKeys(keys);
        ulong latest = 0;
        foreach (var key in keys) latest = System.Math.Max(latest, reader.PressOrder(key));
        return latest;
    }

    private float CompositeAxis(ISourceReader reader, float neg, float pos, OpposingInputs rule, int negPart, int posPart)
    {
        if (rule == OpposingInputs.Neutral || neg <= 0f || pos <= 0f) return pos - neg;
        if (rule is OpposingInputs.NegativeWins or OpposingInputs.PositiveWins) return rule == OpposingInputs.PositiveWins ? pos : -neg;
        bool positiveLater = PartOrder(reader, posPart < Parts.Count ? Parts[posPart] : null) >= PartOrder(reader, negPart < Parts.Count ? Parts[negPart] : null);
        return (rule == OpposingInputs.LastWins) == positiveLater ? pos : -neg;
    }

    private Vector4 ReadComposite(ISourceReader reader, int depth)
    {
        if (depth >= MaxCompositeDepth || Parts.Count == 0) return Vector4.Zero;
        Vector4 Part(int i) => i < Parts.Count && Parts[i] != null
            ? (Parts[i].Kind == SourceKind.Composite ? Parts[i].ReadComposite(reader, depth + 1) : Parts[i].Read(reader))
            : Vector4.Zero;
        float Strength(int i) => Part(i).Length();

        switch (CompositeMode)
        {
            case CompositeMode.Axis1D:
                return V4(CompositeAxis(reader, Strength(0), Strength(1), Opposing, 0, 1), 0f, 0f);
            case CompositeMode.Axis2D:
                return V4(CompositeAxis(reader, Strength(2), Strength(3), Opposing, 2, 3), CompositeAxis(reader, Strength(0), Strength(1), OpposingVertical, 0, 1), 0f);
            case CompositeMode.Axis3D or CompositeMode.Axis4D:
            {
                // −X, +X, −Y, +Y, −Z, +Z (, −W, +W): each axis from its pair.
                float Axis(int pair, OpposingInputs rule) => CompositeAxis(reader, Strength(pair * 2), Strength(pair * 2 + 1), rule, pair * 2, pair * 2 + 1);
                return new Vector4(Axis(0, Opposing), Axis(1, OpposingVertical), Axis(2, Opposing),
                    CompositeMode == CompositeMode.Axis4D ? Axis(3, Opposing) : 0f);
            }
            case CompositeMode.Pose or CompositeMode.Pose2D:
                return Part(0);   // read as numbers: the position (bind to a pose action for the whole sample)
            case CompositeMode.Ray:
                return Parts.Count > 1 ? Part(1) : Part(0);   // read as numbers: the direction part
            case CompositeMode.AnyOf:
            {
                var best = Vector4.Zero;
                for (int i = 0; i < Parts.Count; i++)
                {
                    var v = Part(i);
                    if (v.LengthSquared() > best.LengthSquared()) best = v;
                }
                return best;
            }
            default:   // WithModifiers
                for (int i = 0; i < Parts.Count - 1; i++)
                    if (Part(i) == Vector4.Zero) return Vector4.Zero;
                return Part(Parts.Count - 1);
        }
    }

    [IgnoreMember]
    private string DescribeComposite(int depth)
    {
        if (depth >= MaxCompositeDepth) return "…";   // a composite holding itself (see FindPartCycle)
        var names = new System.Collections.Generic.List<string>();
        foreach (var part in Parts) names.Add(part?.Describe(depth + 1) ?? "None");
        return CompositeMode switch
        {
            CompositeMode.WithModifiers => string.Join(" + ", names),
            CompositeMode.AnyOf => string.Join(" or ", names),
            CompositeMode.Pose => $"pose({string.Join(", ", names)})",
            CompositeMode.Pose2D => $"pose2d({string.Join(", ", names)})",
            CompositeMode.Ray => $"ray({string.Join(", ", names)})",
            _ => string.Join("/", names),
        };
    }

    internal static (JoyAxis X, JoyAxis Y) StickAxes(JoyStickSide side)
        => side == JoyStickSide.Right ? (JoyAxis.RightX, JoyAxis.RightY) : (JoyAxis.LeftX, JoyAxis.LeftY);

    // ------------------------------------------------------------------
    //  Inspector
    // ------------------------------------------------------------------

    /// <inheritdoc/>
    public override void _ValidateProperty(Godot.Collections.Dictionary property)
    {
        string name = property["name"].AsString();
        bool keys = _kind is SourceKind.Key or SourceKind.KeyAxis1D or SourceKind.KeyAxis2D;
        bool joy = _kind is SourceKind.JoyButton or SourceKind.JoyAxis or SourceKind.JoyStick or SourceKind.DeviceControl or SourceKind.JoyTouchpad
                   || _kind == SourceKind.Motion && !MotionOfHandheld;

        bool visible = name switch
        {
            nameof(KeyMatch) => keys,
            nameof(Key) => _kind == SourceKind.Key,
            nameof(Opposing) => _kind is SourceKind.KeyAxis1D or SourceKind.KeyAxis2D || IsAxisComposite,
            nameof(OpposingVertical) => _kind == SourceKind.KeyAxis2D || IsAxisComposite && CompositeMode != CompositeMode.Axis1D,
            // A side left on a key that has none (the key was changed) stays shown, so the validator's error can be fixed.
            nameof(KeySide) => _kind == SourceKind.Key && (IsSidedKey(Key) || KeySide != KeyLocation.Unspecified),
            nameof(PositiveKey) or nameof(NegativeKey) => _kind is SourceKind.KeyAxis1D or SourceKind.KeyAxis2D,
            nameof(UpKey) or nameof(DownKey) => _kind == SourceKind.KeyAxis2D,
            nameof(MouseButton) => _kind == SourceKind.MouseButton,
            nameof(JoyButton) => _kind == SourceKind.JoyButton,
            nameof(JoyAxis) or nameof(AxisRange) => _kind == SourceKind.JoyAxis,
            nameof(JoyStick) => _kind == SourceKind.JoyStick,
            nameof(Device) => joy,
            nameof(InputMapAction) => _kind == SourceKind.InputMapAction,
            nameof(VirtualName) => _kind == SourceKind.Virtual,
            nameof(TouchChannel) or nameof(TouchIndex) => _kind == SourceKind.Touch,
            nameof(RawIndex) => _kind is SourceKind.JoyButton or SourceKind.JoyAxis,
            nameof(PenChannel) => _kind == SourceKind.Pen,
            nameof(GestureChannel) => _kind == SourceKind.Gesture,
            nameof(MotionSensor) or nameof(MotionOfHandheld) => _kind == SourceKind.Motion,
            nameof(TouchpadChannel) or nameof(TouchpadIndex) => _kind == SourceKind.JoyTouchpad,
            nameof(CompositeMode) or nameof(Parts) => _kind == SourceKind.Composite,
            nameof(AllowMixedDevices) => IsSampleComposite,
            nameof(ContactSelection) => _kind == SourceKind.Touch && TouchChannel == TouchChannel.Contact && TouchIndex < 0,
            nameof(ReleaseVelocityWindow) => _kind == SourceKind.Touch && TouchChannel == TouchChannel.Contact,
            nameof(DeviceType) or nameof(ControlName) => _kind == SourceKind.DeviceControl,
            _ => true,
        };

        PropertyVisibility.ShowIf(property, visible);

        // No parts, nothing saved (as when the empty list was the default), and no list made to find out.
        if (name == nameof(Parts) && (_parts?.Count ?? 0) == 0)
            property["usage"] = property["usage"].AsInt64() & ~(long)PropertyUsageFlags.Storage;
    }
}

/// <summary>What a node of a claim program (<see cref="InputSource.CompileInUse"/>) tests.</summary>
internal enum ClaimOp : byte
{
    /// <summary>Claims nothing.</summary>
    Nothing,
    /// <summary>One channel, while it reads non-zero or is tracked (on any device: each device, on its own).</summary>
    Channel,
    /// <summary>The half of a joypad axis the source reads (<see cref="ClaimNode.Arg"/>: its <see cref="JoyAxisRange"/>).</summary>
    AxisHalf,
    /// <summary>Both axes of a stick (<see cref="ClaimNode.Key"/>, <see cref="ClaimNode.Key2"/>) on a pad while it is off centre.</summary>
    Stick,
    /// <summary>A touch channel (<see cref="ClaimNode.Touch"/>) of a finger while it is down (<see cref="ClaimNode.Arg"/>: the finger, or any).</summary>
    Finger,
    /// <summary>The channels that follow, all of them while any reads non-zero (a pen sample).</summary>
    Sample,
    /// <summary>The parts that follow, all of them while every one is in use (a key with modifiers).</summary>
    AllOf,
    /// <summary>The parts that follow, each that is in use.</summary>
    AnyOf,
}

/// <summary>A node of a claim program, in prefix order; <see cref="Size"/> counts it and the nodes of its parts.</summary>
internal readonly record struct ClaimNode(ClaimOp Op, SourceKey Key, SourceKey Key2, int Arg, int Size, TouchChannel Touch = default)
{
    public static ClaimNode Channel(in SourceKey key) => new(ClaimOp.Channel, key, default, 0, 1);
}

/// <summary>Evaluates claim programs (<see cref="InputSource.CompileInUse"/>) against the input, without allocating.</summary>
internal static class ClaimShape
{
    /// <summary>
    /// Adds the exact channels the program finds in use now, as <paramref name="reader"/> sees them (through the reading
    /// binding's mask), and returns whether there is any.
    /// </summary>
    public static bool CollectInUse(ClaimNode[] nodes, ISourceReader reader, List<SourceKey> into)
        => nodes.Length != 0 && InUse(nodes, 0, reader, into);

    private static bool InUse(ClaimNode[] nodes, int at, ISourceReader reader, List<SourceKey> into)
    {
        var node = nodes[at];
        switch (node.Op)
        {
            case ClaimOp.Channel:
                return ChannelInUse(reader, node.Key, into);
            case ClaimOp.AxisHalf:
            {
                if (node.Key.Device != SourceKey.AnyDevice) return AxisHalfInUse(reader, node.Key, (JoyAxisRange)node.Arg, into);
                bool any = false;
                var pads = reader.DevicesWith(RawKind.JoyAxis);
                for (int n = 0; n < pads.Count; n++)
                    if (AxisHalfInUse(reader, node.Key with { Device = pads[n] }, (JoyAxisRange)node.Arg, into)) any = true;
                return any;
            }
            case ClaimOp.Stick:
            {
                if (node.Key.Device != SourceKey.AnyDevice) return StickInUse(reader, node.Key, node.Key2, into);
                bool any = false;
                var pads = reader.DevicesWith(RawKind.JoyAxis);
                for (int n = 0; n < pads.Count; n++)
                    if (StickInUse(reader, node.Key with { Device = pads[n] }, node.Key2 with { Device = pads[n] }, into)) any = true;
                return any;
            }
            case ClaimOp.Finger:
            {
                if (node.Arg >= 0) return FingerInUse(reader, node.Touch, node.Arg, into);
                bool any = false;
                var fingers = reader.DevicesWith(RawKind.TouchPressed);
                for (int n = 0; n < fingers.Count; n++)
                    if (FingerInUse(reader, node.Touch, fingers[n], into)) any = true;
                return any;
            }
            case ClaimOp.Sample:
            {
                int end = at + node.Size;
                bool any = false;
                for (int i = at + 1; i < end && !any; i++) any = reader.Read(nodes[i].Key) != Vector4.Zero;
                if (any)
                    for (int i = at + 1; i < end; i++) into.Add(nodes[i].Key);
                return any;
            }
            case ClaimOp.AllOf:
            {
                int start = into.Count, end = at + node.Size;
                for (int i = at + 1; i < end; i += nodes[i].Size)
                {
                    if (InUse(nodes, i, reader, into)) continue;
                    into.RemoveRange(start, into.Count - start);
                    return false;
                }
                return end > at + 1;
            }
            case ClaimOp.AnyOf:
            {
                int end = at + node.Size;
                bool any = false;
                for (int i = at + 1; i < end; i += nodes[i].Size)
                    if (InUse(nodes, i, reader, into)) any = true;
                return any;
            }
            default:
                return false;
        }
    }

    // A channel in use: on any device, each device that gives it input.
    private static bool ChannelInUse(ISourceReader reader, in SourceKey key, List<SourceKey> into)
    {
        if (key.Device != SourceKey.AnyDevice || !key.IsPerDevice) return ExactInUse(reader, key, into);
        bool any = false;
        var devices = reader.DevicesWith(key.Kind);
        for (int n = 0; n < devices.Count; n++)
            if (ExactInUse(reader, key with { Device = devices[n] }, into)) any = true;
        return any;
    }

    private static bool ExactInUse(ISourceReader reader, in SourceKey key, List<SourceKey> into)
    {
        if (reader.Read(key) == Vector4.Zero && !reader.IsTracked(key)) return false;
        into.Add(key);
        return true;
    }

    // The half of the axis this source reads, on one pad: the other half is not its input.
    private static bool AxisHalfInUse(ISourceReader reader, in SourceKey axis, JoyAxisRange range, List<SourceKey> into)
    {
        float v = reader.Read(axis).X;
        bool inUse = range switch
        {
            JoyAxisRange.Positive => v > 0f,
            JoyAxisRange.Negative => v < 0f,
            _ => v != 0f,
        };
        if (inUse) into.Add(axis);
        return inUse;
    }

    private static bool StickInUse(ISourceReader reader, in SourceKey x, in SourceKey y, List<SourceKey> into)
    {
        if (reader.Read(x) == Vector4.Zero && reader.Read(y) == Vector4.Zero) return false;
        into.Add(x);
        into.Add(y);
        return true;
    }

    // A finger's channels are in use while it is down; a contact takes all of them.
    private static bool FingerInUse(ISourceReader reader, TouchChannel channel, int finger, List<SourceKey> into)
    {
        if (reader.Read(SourceKey.ForTouch(TouchChannel.Pressed, finger)) == Vector4.Zero) return false;
        if (channel != TouchChannel.Contact)
        {
            into.Add(SourceKey.ForTouch(channel, finger));
            return true;
        }
        into.Add(SourceKey.ForTouch(TouchChannel.Pressed, finger));
        into.Add(SourceKey.ForTouch(TouchChannel.Position, finger));
        into.Add(SourceKey.ForTouch(TouchChannel.Drag, finger));
        into.Add(SourceKey.ForTouch(TouchChannel.Pressure, finger));
        into.Add(SourceKey.ForTouch(TouchChannel.Velocity, finger));
        return true;
    }
}
