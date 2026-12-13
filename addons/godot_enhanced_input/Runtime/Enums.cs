using System;

namespace GodotEnhancedInput;

/// <summary>The shape of a game action's value.</summary>
public enum ActionValueKind
{
    /// <summary>On or off. The strength of the source is kept in X; the value reads as true when non-zero.</summary>
    Digital,
    /// <summary>One axis, in X.</summary>
    Axis1D,
    /// <summary>Two axes, in X and Y.</summary>
    Axis2D,
    /// <summary>Three axes.</summary>
    Axis3D,
    /// <summary>Four axes (X, Y, Z, W).</summary>
    Axis4D,
    /// <summary>
    /// A rotation as a quaternion (X, Y, Z, W): tracked controllers and headsets, device orientation.
    /// "No input" is the identity rotation; magnitude is the rotation angle as a fraction of half a turn.
    /// </summary>
    Quaternion,
    /// <summary>A rotation as Euler angles in radians (X pitch, Y yaw, Z roll, Godot's YXZ order).</summary>
    Euler,
    /// <summary>
    /// A whole number in X (gear numbers, finger counts). Rounded after the action's modifiers by
    /// <see cref="EnhancedInputAction.IntegerRounding"/>; exact up to ±16,777,216 (2^24), beyond which it saturates.
    /// </summary>
    Integer,
    /// <summary>
    /// One of the action's <see cref="EnhancedInputAction.Options"/>: a multi-position switch or an operating mode.
    /// The option index is in X; option 0 is a real selection (presence is in <see cref="ActionValue.Flags"/>).
    /// </summary>
    Enum,
    /// <summary>A position and heading in 2D, with velocities (see <see cref="InputPose2D"/>).</summary>
    Pose2D,
    /// <summary>A tracked position and rotation with velocities and tracking state (see <see cref="InputPose"/>).</summary>
    Pose3D,
    /// <summary>An origin and a unit direction: gaze, pointing, aiming (see <see cref="InputRay"/>). Hits stay in the game.</summary>
    Ray3D,
    /// <summary>One finger on a touchscreen as a coherent sample: position, delta, velocity, pressure, phase (see <see cref="GodotEnhancedInput.TouchContact"/>).</summary>
    TouchContact,
    /// <summary>A pen or stylus as a coherent sample: position, delta, pressure, tilt, eraser (see <see cref="GodotEnhancedInput.PenSample"/>).</summary>
    PenSample,
    /// <summary>
    /// A tracked hand or body: every joint of a <see cref="SkeletonLayout"/> as one snapshot (see
    /// <see cref="InputSkeleton"/>, <see cref="ActionValue.AsSkeleton"/>); the root joint's position and rotation are fields.
    /// </summary>
    Skeleton,
    /// <summary>
    /// A third-party device's own record (<see cref="ICustomInputPayload"/>, <see cref="ActionValue.AsCustom{T}"/>) with
    /// four numeric lanes and flags the device chooses.
    /// </summary>
    Custom,
}

/// <summary>Result of evaluating triggers for one tick. Ordered from weakest to strongest.</summary>
public enum TriggerPhase
{
    /// <summary>Nothing is happening.</summary>
    Idle = 0,
    /// <summary>The triggers are partway towards firing (e.g. a hold that has not reached its time yet).</summary>
    Ongoing = 1,
    /// <summary>The triggers fire this tick.</summary>
    Triggered = 2,
}

/// <summary>Events raised when an action's phase changes from one tick to the next.</summary>
[Flags]
public enum ActionEvents
{
    /// <summary>No events.</summary>
    None = 0,
    /// <summary>The action left <see cref="TriggerPhase.Idle"/>.</summary>
    Started = 1 << 0,
    /// <summary>The action is <see cref="TriggerPhase.Ongoing"/> this tick.</summary>
    Ongoing = 1 << 1,
    /// <summary>The action is <see cref="TriggerPhase.Triggered"/> this tick.</summary>
    Triggered = 1 << 2,
    /// <summary>The action went from triggered back to idle.</summary>
    Completed = 1 << 3,
    /// <summary>The action went from ongoing back to idle without triggering.</summary>
    Canceled = 1 << 4,
    /// <summary>Every event.</summary>
    All = Started | Ongoing | Triggered | Completed | Canceled,
}

/// <summary>
/// An action's input going down or coming back up, whatever its triggers do (see <see cref="ActionSnapshot.InputEdges"/>).
/// The input is the action's bindings combined after their own modifiers (a deadzone decides where an analog input
/// counts as down), with injected input; it is down while that is non-zero. Letting go of one of two held bindings is
/// no edge, and input taken away (a context removed, a device lost) is not a release.
/// </summary>
[Flags]
public enum InputEdges
{
    /// <summary>No edge.</summary>
    None = 0,
    /// <summary>The input went down.</summary>
    Pressed = 1 << 0,
    /// <summary>The input was let go.</summary>
    Released = 1 << 1,
}

/// <summary>How a trigger takes part in deciding the phase of the set it belongs to.</summary>
public enum TriggerRole
{
    /// <summary>Any one explicit trigger firing is enough.</summary>
    Explicit,
    /// <summary>Every implicit trigger must fire.</summary>
    Implicit,
    /// <summary>When a blocker fires, the whole set stays idle.</summary>
    Blocker,
}

/// <summary>How the values of several bindings that drive the same action are combined.</summary>
public enum ValueAccumulation
{
    /// <summary>Per component, the value with the largest magnitude wins.</summary>
    Strongest,
    /// <summary>Components are added up, so opposite inputs cancel.</summary>
    Sum,
}

/// <summary>What an <see cref="InputSource"/> reads.</summary>
public enum SourceKind
{
    /// <summary>Reads nothing (always zero). Useful for bindings that only carry triggers, such as macros.</summary>
    None,
    /// <summary>One keyboard key (1 when held).</summary>
    Key,
    /// <summary>A positive and a negative key on one axis.</summary>
    KeyAxis1D,
    /// <summary>Four keys on two axes, up being −Y.</summary>
    KeyAxis2D,
    /// <summary>A mouse button; wheel notches give one tick of strength.</summary>
    MouseButton,
    /// <summary>Mouse movement in pixels, summed over the tick.</summary>
    MouseMotion,
    /// <summary>The mouse position in the viewport, in pixels.</summary>
    MousePosition,
    /// <summary>A joypad button.</summary>
    JoyButton,
    /// <summary>A single joypad axis (sticks or analog triggers).</summary>
    JoyAxis,
    /// <summary>Both axes of a joypad stick.</summary>
    JoyStick,
    /// <summary>An action from Godot's InputMap, by name.</summary>
    InputMapAction,
    /// <summary>A named control set from code (on-screen controls, touch, tests).</summary>
    Virtual,
    /// <summary>A finger on a touchscreen: pressed, position or drag.</summary>
    Touch,
    /// <summary>Scrolling (mouse wheel notches and trackpad pans) as a 2D amount per tick, down and right positive.</summary>
    MouseWheel,
    /// <summary>A pen or stylus: pressure, tilt or eraser.</summary>
    Pen,
    /// <summary>A motion sensor of a joypad or of the handheld device itself.</summary>
    Motion,
    /// <summary>Several sources combined (an axis from two inputs, a vector from four, a press that needs held modifiers, or the strongest of several).</summary>
    Composite,
    /// <summary>A named control of a device registered by a custom backend (wheels, flight sticks, XR controllers, anything).</summary>
    DeviceControl,
    /// <summary>A touch gesture: pinch, rotate, two-finger drag or swipe (per tick).</summary>
    Gesture,
    /// <summary>
    /// A joypad's touchpad (DualShock 4, DualSense…): finger positions, pressure and how many fingers touch it.
    /// Godot 4.8 reports it on Windows, Linux, macOS and iOS; the touchpad's click is a <see cref="JoyButton"/>.
    /// </summary>
    JoyTouchpad,
    /// <summary>Mouse movement in unscaled screen coordinates, summed over the tick.</summary>
    MouseScreenMotion,
}

/// <summary>What a <see cref="SourceKind.Gesture"/> source reads, per tick.</summary>
public enum GestureChannel
{
    /// <summary>How much two fingers (or a trackpad pinch) spread this tick: 0.1 = 10 % further apart; negative when pinching in.</summary>
    Pinch,
    /// <summary>How far two fingers turned this tick, in radians (clockwise positive on screen).</summary>
    Rotate,
    /// <summary>How far two fingers moved together this tick, in pixels (their midpoint).</summary>
    TwoFingerDrag,
    /// <summary>On the tick a quick one-finger swipe ends: its direction as a unit vector (up is −Y).</summary>
    Swipe,
}

/// <summary>What a <see cref="SourceKind.JoyTouchpad"/> source reads.</summary>
public enum TouchpadChannel
{
    /// <summary>The first finger's position: 0…1 from the top-left corner; (0, 0) while no finger touches (see <see cref="Fingers"/>).</summary>
    Position,
    /// <summary>The second finger's position, like <see cref="Position"/>.</summary>
    SecondPosition,
    /// <summary>The first finger's pressure, 0…1 (0 when not touching; pads without pressure sensing report a fixed value).</summary>
    Pressure,
    /// <summary>The second finger's pressure.</summary>
    SecondPressure,
    /// <summary>How many fingers touch the touchpad (0, 1, 2…).</summary>
    Fingers,
}

/// <summary>What a <see cref="SourceKind.Pen"/> source reads.</summary>
public enum PenChannel
{
    /// <summary>Pressure 0…1.</summary>
    Pressure,
    /// <summary>Tilt in X and Y, −1…1.</summary>
    Tilt,
    /// <summary>1 while the eraser end touches.</summary>
    Eraser,
    /// <summary>
    /// The pen as one coherent sample (position, delta, pressure, tilt, eraser), for <see cref="ActionValueKind.PenSample"/>
    /// actions; present while it touches. Godot reports neither hover nor barrel rotation.
    /// </summary>
    Sample,
}

/// <summary>Which motion sensor a <see cref="SourceKind.Motion"/> source reads.</summary>
public enum MotionSensor
{
    /// <summary>Acceleration including gravity, m/s².</summary>
    Accelerometer,
    /// <summary>Rotation rate, rad/s.</summary>
    Gyroscope,
    /// <summary>Gravity direction, m/s².</summary>
    Gravity,
    /// <summary>Magnetic field (handheld only).</summary>
    Magnetometer,
    /// <summary>
    /// Orientation as a quaternion, fused by the user from the gyroscope and the accelerometer (pads) or
    /// gravity sensor (handheld): the gyroscope turns it, gravity keeps its tilt from drifting. Heading
    /// (yaw) has no reference and drifts slowly; <see cref="InputUserSensors.ResetOrientation"/> recentres it.
    /// </summary>
    Orientation,
}

/// <summary>
/// What an axis made of two opposing inputs reads when both are held (left and right together) — the
/// "simultaneous opposing cardinal directions" rule of arcade sticks and hitboxes.
/// </summary>
public enum OpposingInputs
{
    /// <summary>They cancel out: 0 (the default).</summary>
    Neutral,
    /// <summary>The one pressed last wins (smooth strafing: hold A, tap D to switch).</summary>
    LastWins,
    /// <summary>The one pressed first wins; the other is ignored until it is released.</summary>
    FirstWins,
    /// <summary>The negative side wins (left; on a 2D axis's vertical, up — Godot's up is −Y).</summary>
    NegativeWins,
    /// <summary>The positive side wins (right; on a 2D axis's vertical, down).</summary>
    PositiveWins,
}

/// <summary>How a <see cref="SourceKind.Composite"/> source combines its parts.</summary>
public enum CompositeMode
{
    /// <summary>Parts: negative, positive. X = strength of positive − strength of negative.</summary>
    Axis1D,
    /// <summary>Parts: up, down, left, right (Godot screen convention, up = −Y).</summary>
    Axis2D,
    /// <summary>The last part is the value; it only counts while every other part is held (Ctrl + S, Shift + click).</summary>
    WithModifiers,
    /// <summary>The strongest part.</summary>
    AnyOf,
    /// <summary>
    /// A 3D pose from parts read on one device: position, orientation (quaternion), linear velocity, angular
    /// velocity (missing parts are untracked). For <see cref="ActionValueKind.Pose3D"/> and <see cref="ActionValueKind.Pose2D"/> actions.
    /// </summary>
    Pose,
    /// <summary>A 2D pose from parts read on one device: position (X, Y) and heading (radians, in X).</summary>
    Pose2D,
    /// <summary>
    /// A ray from parts read on one device: origin and direction (a quaternion part points along its −Z), or a
    /// single pointer position projected through the user's view camera.
    /// </summary>
    Ray,
    /// <summary>
    /// Parts: −X, +X, −Y, +Y, −Z, +Z, each an input that pushes one way (for 3D movement: left, right, down, up,
    /// forward, back, Godot's 3D convention). Each axis is its positive part's strength minus its negative part's.
    /// </summary>
    Axis3D,
    /// <summary>Parts: −X, +X, −Y, +Y, −Z, +Z, −W, +W, like <see cref="Axis3D"/> with a fourth axis.</summary>
    Axis4D,
}

/// <summary>
/// What kind of quantity a source produces. They are not processed the same way: a state is held, a
/// delta is an amount per tick (already "per frame" — do not multiply it by delta time again), an
/// absolute value is a position.
/// </summary>
public enum ValueNature
{
    /// <summary>Held buttons, stick and trigger positions, pedals.</summary>
    State,
    /// <summary>Mouse motion, scrolling, touch drags, per-tick deltas.</summary>
    Delta,
    /// <summary>Pointer and touch positions, tracked poses.</summary>
    Absolute,
    /// <summary>
    /// Speeds measured per second: a gyroscope's angular velocity (radians per second). Like <see cref="State"/> it
    /// holds its value between samples, but it already says how fast something moves: integrate it over time to get
    /// how far, never scale it by the frame time twice.
    /// </summary>
    Rate,
}

/// <summary>What a <see cref="SourceKind.Touch"/> source reads.</summary>
public enum TouchChannel
{
    /// <summary>1 while the finger is down.</summary>
    Pressed,
    /// <summary>The finger's position in viewport pixels.</summary>
    Position,
    /// <summary>The finger's movement in pixels, summed over the tick.</summary>
    Drag,
    /// <summary>
    /// The finger as one coherent sample (position, delta, velocity, pressure, phase), for
    /// <see cref="ActionValueKind.TouchContact"/> actions. On any finger, <see cref="InputSource.ContactSelection"/> decides which.
    /// </summary>
    Contact,
    /// <summary>How many fingers are down (0, 1, 2…), for <see cref="ActionValueKind.Integer"/> actions.</summary>
    Count,
    /// <summary>The finger's pressure, 0…1 (0 on screens that do not report it).</summary>
    Pressure,
    /// <summary>The finger's velocity in pixels per second, as Godot reports it.</summary>
    Velocity,
}

/// <summary>Whether a button press on a joypad nobody has makes someone join (<see cref="InputJoinAdapter.JoinMode"/>).</summary>
public enum JoinMode
{
    /// <summary>A press joins nobody: the game creates users itself (or gives pads with <see cref="EnhancedInput.TransferDevice"/>).</summary>
    Manual,
    /// <summary>A button press on a joypad nobody has makes a user for it.</summary>
    OnButtonPress,
}

/// <summary>A kind of input device, for prompts and "last used device" tracking. <see cref="DeviceKinds"/> is a set of them.</summary>
public enum DeviceKind
{
    /// <summary>Not known yet, or not tied to a device (InputMap actions).</summary>
    Other,
    /// <summary>Keyboard and mouse.</summary>
    KeyboardMouse,
    /// <summary>A joypad.</summary>
    Joypad,
    /// <summary>A touchscreen (including on-screen controls, which write virtual controls) and the handheld device's own sensors.</summary>
    Touch,
    /// <summary>A pen or stylus.</summary>
    Pen,
    /// <summary>A device provided by a custom backend (see <see cref="InputBackend"/>).</summary>
    Custom,
}

/// <summary>A set of <see cref="DeviceKind"/> values (for <see cref="InputControlScheme"/>). <see cref="DeviceKind.Other"/> has no flag: a set never holds an unknown device.</summary>
[Flags]
public enum DeviceKinds
{
    /// <summary>No device kinds.</summary>
    None = 0,
    /// <summary>Keyboard and mouse.</summary>
    KeyboardMouse = 1 << 0,
    /// <summary>Joypads.</summary>
    Joypad = 1 << 1,
    /// <summary>The touchscreen.</summary>
    Touch = 1 << 2,
    /// <summary>Pens.</summary>
    Pen = 1 << 3,
    /// <summary>Backend devices.</summary>
    Custom = 1 << 4,
}

/// <summary>Conversions between <see cref="DeviceKind"/> and <see cref="DeviceKinds"/>.</summary>
public static class DeviceKindsExtensions
{
    /// <summary>The flag of one device kind (none for <see cref="DeviceKind.Other"/>).</summary>
    public static DeviceKinds ToFlag(this DeviceKind kind) => kind switch
    {
        DeviceKind.KeyboardMouse => DeviceKinds.KeyboardMouse,
        DeviceKind.Joypad => DeviceKinds.Joypad,
        DeviceKind.Touch => DeviceKinds.Touch,
        DeviceKind.Pen => DeviceKinds.Pen,
        DeviceKind.Custom => DeviceKinds.Custom,
        _ => DeviceKinds.None,
    };

    /// <summary>Whether the set contains a kind.</summary>
    public static bool Has(this DeviceKinds set, DeviceKind kind) => kind != DeviceKind.Other && (set & kind.ToFlag()) != 0;
}

/// <summary>How joypad buttons and axes are named in prompts.</summary>
public enum JoypadStyle
{
    /// <summary>Position-based names (South, East, …), used when the pad is not recognised.</summary>
    Generic,
    /// <summary>A/B/X/Y, LB/RB, LT/RT, View/Menu.</summary>
    Xbox,
    /// <summary>Cross/Circle/Square/Triangle, L1/R1, L2/R2, Create/Options.</summary>
    PlayStation,
    /// <summary>B/A/Y/X by position, L/R, ZL/ZR, −/+.</summary>
    Nintendo,
    /// <summary>Steam Deck: A/B/X/Y, L1/R1, L2/R2, View/Menu, L4/L5/R4/R5 back buttons.</summary>
    SteamDeck,
}

/// <summary>When an on-screen control is shown.</summary>
public enum TouchControlVisibility
{
    /// <summary>Always.</summary>
    Always,
    /// <summary>Only when the device has a touchscreen.</summary>
    TouchscreenOnly,
}

/// <summary>How a key source matches keyboard events.</summary>
public enum KeyMatch
{
    /// <summary>By key position, whatever the keyboard layout (recommended for gameplay).</summary>
    Physical,
    /// <summary>By the key code the layout produces.</summary>
    Logical,
    /// <summary>By the label printed on the key.</summary>
    Label,
}

/// <summary>Which stick of a joypad.</summary>
public enum JoyStickSide
{
    /// <summary>The left stick.</summary>
    Left,
    /// <summary>The right stick.</summary>
    Right,
}

/// <summary>Which part of a joypad axis an <see cref="InputSource"/> reads.</summary>
public enum JoyAxisRange
{
    /// <summary>The whole axis, −1…1.</summary>
    Full,
    /// <summary>Only the positive half, as 0…1.</summary>
    Positive,
    /// <summary>Only the negative half, as 0…1.</summary>
    Negative,
}

/// <summary>What happens to other bindings that use the same input when a slot is rebound.</summary>
public enum RebindConflictPolicy
{
    /// <summary>Rebind anyway; conflicts are only reported.</summary>
    Allow,
    /// <summary>Do not rebind when there is any conflict.</summary>
    Reject,
    /// <summary>The first conflicting rebindable slot takes the slot's previous source.</summary>
    Swap,
    /// <summary>Conflicting rebindable slots are cleared (left with no source).</summary>
    ClearOthers,
}

/// <summary>Where conflicts are looked for.</summary>
public enum ConflictScope
{
    /// <summary>Only in contexts that contain the slot being rebound.</summary>
    SameContext,
    /// <summary>In every context the user knows (active or registered for rebinding).</summary>
    AllContexts,
}

/// <summary>When <see cref="EnhancedInput"/> ticks its users.</summary>
public enum TickMode
{
    /// <summary>
    /// Once per frame, at the first moment after Godot has delivered the frame's input: the first physics
    /// step if the frame has one, otherwise <c>_Process</c>. Code in <c>_PhysicsProcess</c> and in
    /// <c>_Process</c> both see this frame's input (no frame of delay), and one-tick events (a press)
    /// stay visible for the whole frame. Time steps are the game's frame time (the process delta, so
    /// <c>Engine.TimeScale</c>, <c>--fixed-fps</c> and Movie Maker apply), not the wall clock. The default.
    /// </summary>
    Auto,
    /// <summary>In <c>_Process</c>. Code in <c>_PhysicsProcess</c> then sees the previous frame's input.</summary>
    Process,
    /// <summary>In <c>_PhysicsProcess</c>.</summary>
    Physics,
    /// <summary>Only when code calls <see cref="EnhancedInput.Tick"/> or <see cref="EnhancedInput.Tick"/>.</summary>
    Manual,
}

/// <summary>How event intake shares input with Godot's GUI.</summary>
public enum GuiPolicy
{
    /// <summary>
    /// Presses are read only when no GUI control accepted them (<c>_UnhandledInput</c>);
    /// anything that lowers a value is always read (<c>_Input</c>), so nothing sticks.
    /// </summary>
    RespectGui,
    /// <summary>Everything is read in <c>_Input</c>, even while a GUI control has focus.</summary>
    ReadEverything,
}

/// <summary>Which stage of Godot's input propagation an event is being offered from.</summary>
public enum IntakeStage
{
    /// <summary>Apply the whole event, whatever it is (direct feeds, tests, replays).</summary>
    Direct,
    /// <summary>Offered from <c>_Input</c>, before the GUI.</summary>
    Early,
    /// <summary>Offered from <c>_UnhandledInput</c>, after the GUI declined it.</summary>
    Unhandled,
}

/// <summary>How <see cref="EnhancedInput"/> decides whose pad a reconnected pad without a serial number is.</summary>
public enum ReconnectPolicy
{
    /// <summary>
    /// Give it back: to the only user who lost a pad of that model, or — when several did — to the
    /// one who lost theirs first. <see cref="EnhancedInput.JoypadReconnectAmbiguous"/> fires in the
    /// second case so the game can correct it with <see cref="EnhancedInput.ResolveJoypadReconnect"/>.
    /// </summary>
    Automatic,

    /// <summary>
    /// Never guess for pads without a serial number: such a pad that could be a user's missing pad
    /// stays unassigned and its input reaches nobody until the game calls
    /// <see cref="EnhancedInput.ResolveJoypadReconnect"/> (for example after "Player 2, press a button").
    /// Pads with serial numbers still return on their own.
    /// </summary>
    Ask,
}

/// <summary>How an action reports while it is held (<see cref="EnhancedInputAction.Evaluation"/>).</summary>
public enum ActionEvaluation
{
    /// <summary>Movement, looking, steering: triggered every frame while held (default).</summary>
    Continuous,
    /// <summary>Raises <see cref="ActionEvents.Triggered"/> only on frames where its value changed.</summary>
    OnChange,
    /// <summary>Buttons: only presses, releases and phase changes are raised, never a steady triggered per frame.</summary>
    EventDriven,
    /// <summary>
    /// Every input event on any of its bindings is reported on its own, with that binding's value and
    /// source (not the strongest of all) — for drawing, multi-touch and rhythm input.
    /// </summary>
    PassThrough,
    /// <summary>Poses: triggered exactly while tracked, whatever the value (an XR controller at the identity is still there).</summary>
    Tracked,
}

/// <summary>How analog channels are sampled between ticks (<see cref="InputUserOptions.AnalogSampling"/>).</summary>
public enum AnalogSampling
{
    /// <summary>Only crossings of zero are kept; other movement is coalesced into the latest value (cheapest).</summary>
    Latest,
    /// <summary>Crossings of zero and every turning point (peaks and dips): thresholds crossed and recrossed within one frame are seen (default).</summary>
    Extremes,
    /// <summary>Every sample is evaluated on its own (precise, more steps per tick).</summary>
    All,
}

/// <summary>Why held input ended without being released by the user.</summary>
public enum InputEndReason
{
    /// <summary>A genuine release (or the action simply stopped firing).</summary>
    Released,
    /// <summary>The device the input came from disconnected.</summary>
    DeviceDisconnected,
    /// <summary>The window or application lost focus.</summary>
    FocusLost,
    /// <summary>The application was suspended (mobile).</summary>
    ApplicationSuspended,
    /// <summary>The context that bound the input was removed.</summary>
    ContextRemoved,
    /// <summary>The device went to another user.</summary>
    DeviceReassigned,
    /// <summary>The binding was rebound or its modifiers or triggers changed.</summary>
    BindingChanged,
    /// <summary>The user's control scheme changed and the binding's group is no longer active.</summary>
    ControlSchemeChanged,
    /// <summary>Blocked by a higher context, consumed, or ignored until released.</summary>
    Blocked,
    /// <summary>The scene tree was paused and the action does not run while paused.</summary>
    Paused,
    /// <summary>Raw input was cleared by code (<see cref="InputUser.ClearInput"/>).</summary>
    Cleared,
    /// <summary>A replay started or stopped.</summary>
    Replay,
    /// <summary>A tracked pose, gaze or position stopped being tracked (XR, eye trackers).</summary>
    TrackingLost,
    /// <summary>The operating system took the input away (a touch canceled by a system gesture).</summary>
    SystemCanceled,
    /// <summary>A newer input took over (a touch contact with <see cref="ContactSelection.Latest"/> moving to a newer finger).</summary>
    TakenOver,
    /// <summary>The user switched binding layouts and the binding changed or is disabled in the new one (<see cref="InputUserLayouts.Set(string)"/>).</summary>
    LayoutChanged,
    /// <summary>
    /// A modifier of the binding or the action threw (a fault of a third-party extension, reported to
    /// <see cref="ExtensionFaults"/>): the input is taken away, never released (docs/extensions.md, "Faults").
    /// </summary>
    ExtensionFault,
}

/// <summary>
/// What an <see cref="ActionValue"/> says about itself, kept apart from its numbers so no modifier or
/// magnitude ever sees it. Numeric kinds leave it <see cref="None"/>.
/// </summary>
[Flags]
public enum ActionValueFlags
{
    /// <summary>Nothing set (every numeric value).</summary>
    None = 0,
    /// <summary>A reading exists: a tracked pose, a contact (including its final Ended or Canceled sample), a pen in contact, a selected option.</summary>
    Present = 1 << 0,
    /// <summary>Present, and the fields the kind needs are real readings (a pose with position or rotation tracked, a ray with a direction, a coherent sample).</summary>
    Valid = 1 << 1,
    /// <summary>The kind's own actuation, which triggers use: a valid pose or ray, a finger down, a pen touching, a selector held.</summary>
    Actuated = 1 << 2,
    /// <summary>Every field came from the same device and the same committed sample.</summary>
    Coherent = 1 << 3,
    /// <summary>The position is tracked.</summary>
    PositionTracked = 1 << 4,
    /// <summary>The rotation (or heading) is tracked.</summary>
    RotationTracked = 1 << 5,
    /// <summary>The linear velocity is tracked.</summary>
    LinearVelocityTracked = 1 << 6,
    /// <summary>The angular velocity is tracked.</summary>
    AngularVelocityTracked = 1 << 7,
    /// <summary>A pen's eraser end is in use.</summary>
    Eraser = 1 << 8,
    /// <summary>A pen hovers within range (never set by Godot's own events, which do not report proximity).</summary>
    Hovering = 1 << 9,
    /// <summary>An enum option kept while nothing selects it (<see cref="EnumSelection.Latch"/>, or <see cref="EnumSelection.Direct"/>'s last index).</summary>
    Latched = 1 << 10,
}

/// <summary>Where a touch contact is in its life (<see cref="ActionValue.Phase"/>).</summary>
public enum ContactPhase
{
    /// <summary>Not a contact (other kinds, or no finger).</summary>
    None,
    /// <summary>The finger went down in this sample.</summary>
    Began,
    /// <summary>The finger moved.</summary>
    Moved,
    /// <summary>The finger is down and did not move.</summary>
    Stationary,
    /// <summary>The finger was lifted: the final sample of the contact.</summary>
    Ended,
    /// <summary>The system took the touch away: the final sample, ended as a cancel.</summary>
    Canceled,
}

/// <summary>
/// A named part of a structured value, for <see cref="ActionValue.GetField"/>, field-targeted modifiers and
/// triggers. <see cref="Primary"/> is the kind's first field (a pose's position, a ray's direction).
/// </summary>
[Flags]
public enum ValueField
{
    /// <summary>No field.</summary>
    None = 0,
    /// <summary>The kind's primary field (numeric kinds: the whole value).</summary>
    Primary = 1 << 0,
    /// <summary>A position (poses, contacts, pens).</summary>
    Position = 1 << 1,
    /// <summary>A rotation quaternion (3D poses).</summary>
    Rotation = 1 << 2,
    /// <summary>A unit direction (rays).</summary>
    Direction = 1 << 3,
    /// <summary>A ray's origin.</summary>
    Origin = 1 << 4,
    /// <summary>Linear velocity (poses, contacts).</summary>
    Velocity = 1 << 5,
    /// <summary>Angular velocity (poses).</summary>
    AngularVelocity = 1 << 6,
    /// <summary>Movement since the previous sample (contacts, pens).</summary>
    Delta = 1 << 7,
    /// <summary>Pressure 0…1 (contacts, pens).</summary>
    Pressure = 1 << 8,
    /// <summary>Pen tilt.</summary>
    Tilt = 1 << 9,
    /// <summary>A 2D pose's heading in radians.</summary>
    Heading = 1 << 10,
    /// <summary>A custom value's second lane.</summary>
    Lane1 = 1 << 11,
    /// <summary>A custom value's third lane.</summary>
    Lane2 = 1 << 12,
    /// <summary>A custom value's fourth lane.</summary>
    Lane3 = 1 << 13,
}

/// <summary>
/// Which binding gives a structured action its value when several have one (<see cref="EnhancedInputAction.Ownership"/>).
/// The binding chosen is the action's <b>owner</b> (<see cref="InputProvenance.Binding"/> in <see cref="ActionSnapshot.Provenance"/>); its whole sample is the
/// value, never mixed with another binding's. Injected input is one more candidate under the same policy, after the
/// bound ones in priority order. Only the owner's cut-offs and tracking end its activation. Enum actions pick by
/// <see cref="EnumSelection"/> instead.
/// </summary>
public enum BindingOwnership
{
    /// <summary>
    /// The kind's own default: <see cref="WhilePresent"/> for
    /// poses, touch contacts, pens, skeletons and custom values; <see cref="WhileActuated"/> for rays.
    /// </summary>
    Default,
    /// <summary>
    /// The owner keeps the action while its sample is present: a tracked pose, a contact until its final Ended or
    /// Canceled sample (which is always delivered), a pen in contact. Then the first actuated binding in priority
    /// order takes over, else the first present one.
    /// </summary>
    WhilePresent,
    /// <summary>
    /// The owner keeps the action while it is actuated. Once it is not, the first actuated binding takes over; while
    /// no other is actuated, a still-present owner stays.
    /// </summary>
    WhileActuated,
    /// <summary>
    /// The owner keeps the action while its binding's triggers are Ongoing or Triggered (a binding without triggers:
    /// while actuated); then as <see cref="WhileActuated"/>.
    /// </summary>
    WhileTriggered,
    /// <summary>
    /// Every frame, the actuated binding with the greatest <see cref="ActionValue.Strength"/> (ties: priority order);
    /// while none is actuated, a still-present owner stays.
    /// </summary>
    Strongest,
    /// <summary>
    /// Every evaluation step, the binding that became actuated most recently, by the order of the frame's input events
    /// (in one event: priority order); while none is actuated, a still-present owner stays.
    /// </summary>
    Latest,
    /// <summary>
    /// The binding set with <see cref="InputUserOwnership.SelectBinding"/>, whatever its value, or the injected input
    /// (<see cref="InputUserOwnership.SelectInjection"/>). With none set, or a binding that is not in an active
    /// context, nothing gives the action a value — injected input neither.
    /// </summary>
    Explicit,
}

/// <summary>How an <see cref="ActionValueKind.Enum"/> action picks its option (<see cref="EnhancedInputAction.Selection"/>).</summary>
public enum EnumSelection
{
    /// <summary>The option of the binding held; back to the default option when none is.</summary>
    WhileHeld,
    /// <summary>The option of the binding held, kept after release until another is selected.</summary>
    Latch,
    /// <summary>Each binding's value, rounded, is the option index (rotary and multi-position selectors); the last valid index is kept.</summary>
    Direct,
}

/// <summary>What an <see cref="ActionValueKind.Enum"/> action does with an index or id it does not have.</summary>
public enum InvalidOption
{
    /// <summary>Select the default option.</summary>
    UseDefault,
    /// <summary>Keep the current option.</summary>
    KeepCurrent,
    /// <summary>Clamp the index to the first or last option.</summary>
    Clamp,
}

/// <summary>How an <see cref="ActionValueKind.Integer"/> action turns its value into a whole number.</summary>
public enum IntegerRounding
{
    /// <summary>To the nearest, halves away from zero (2.5 → 3, −2.5 → −3).</summary>
    Round,
    /// <summary>Down (2.7 → 2, −2.3 → −3).</summary>
    Floor,
    /// <summary>Up (2.3 → 3, −2.7 → −2).</summary>
    Ceiling,
    /// <summary>Toward zero (2.7 → 2, −2.7 → −2).</summary>
    Truncate,
}

/// <summary>Which finger a <c>touch:contact</c> source on any finger follows (<see cref="InputSource.ContactSelection"/>).</summary>
public enum ContactSelection
{
    /// <summary>The first finger down, kept until it is lifted, even when others come and go (default).</summary>
    LockedUntilRelease,
    /// <summary>Whichever finger has been down longest.</summary>
    First,
    /// <summary>Whichever finger went down most recently.</summary>
    Latest,
}
