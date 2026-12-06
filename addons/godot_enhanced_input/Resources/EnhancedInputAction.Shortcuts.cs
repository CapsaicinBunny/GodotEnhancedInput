using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Shortcuts for the common case: an action asks the default player (player 0 of the
/// <see cref="EnhancedInput"/> autoload) about itself, so gameplay code needs no player reference.
/// Every shortcut takes an optional player for local multiplayer.
/// <code>
/// if (Jump.WasPressed()) Velocity += Vector3.Up * 6f;
/// Vector2 move = Move.ReadVector2();
/// Fire.OnTriggered(Shoot);
/// </code>
/// Reads return "nothing" (false, zero, the identity) when there is no player yet.
/// </summary>
public partial class EnhancedInputAction
{
    /// <summary>An on/off action ("jump", "fire").</summary>
    public static EnhancedInputAction Button(string name) => Create(name, ActionValueKind.Digital);

    /// <summary>A one-axis action ("throttle", "zoom").</summary>
    public static EnhancedInputAction Axis(string name) => Create(name, ActionValueKind.Axis1D);

    /// <summary>A two-axis action ("move", "look").</summary>
    public static EnhancedInputAction Axis2D(string name) => Create(name, ActionValueKind.Axis2D);

    /// <summary>A three-axis action ("fly", a tracked position).</summary>
    public static EnhancedInputAction Axis3D(string name) => Create(name, ActionValueKind.Axis3D);

    /// <summary>A rotation action (a controller's or the headset's orientation), read as a quaternion.</summary>
    public static EnhancedInputAction Rotation(string name) => Create(name, ActionValueKind.Quaternion);

    /// <summary>A whole-number action ("gear", "fingers").</summary>
    public static EnhancedInputAction Integer(string name) => Create(name, ActionValueKind.Integer);

    /// <summary>A multi-position action ("gear_select", "fire_mode") with options by id, in order.</summary>
    public static EnhancedInputAction Enum(string name, params string[] optionIds)
    {
        var action = Create(name, ActionValueKind.Enum);
        foreach (var id in optionIds ?? System.Array.Empty<string>()) action.Options.Add(InputEnumOption.Create(id));
        return action;
    }

    /// <summary>A tracked 3D pose action (an XR controller, the headset).</summary>
    public static EnhancedInputAction Pose(string name) => Create(name, ActionValueKind.Pose3D);

    /// <summary>A 2D pose action (position and heading).</summary>
    public static EnhancedInputAction Pose2D(string name) => Create(name, ActionValueKind.Pose2D);

    /// <summary>A ray action (gaze, pointing, aiming).</summary>
    public static EnhancedInputAction Ray(string name) => Create(name, ActionValueKind.Ray3D);

    /// <summary>A touch-contact action (one finger as a coherent sample).</summary>
    public static EnhancedInputAction Contact(string name) => Create(name, ActionValueKind.TouchContact);

    /// <summary>A pen action (pen samples while drawing).</summary>
    public static EnhancedInputAction Pen(string name) => Create(name, ActionValueKind.PenSample);

    /// <summary>A skeleton action (a tracked hand or body).</summary>
    public static EnhancedInputAction Skeleton(string name) => Create(name, ActionValueKind.Skeleton);

    /// <summary>A custom action (a third-party device's own record).</summary>
    public static EnhancedInputAction Custom(string name) => Create(name, ActionValueKind.Custom);

    private static InputPlayer PlayerOr(InputPlayer player) => player ?? EnhancedInput.DefaultPlayer;

    /// <summary>True while the action is triggered (held, for an action without triggers).</summary>
    public bool IsTriggered(InputPlayer player = null) => PlayerOr(player)?.IsTriggered(this) ?? false;

    /// <summary>True on the frame the action fired (its triggers were met).</summary>
    public bool WasTriggered(InputPlayer player = null) => PlayerOr(player)?.WasTriggered(this) ?? false;

    /// <summary>True on the frame its input went down, whatever its triggers do (see <see cref="InputEdges"/>).</summary>
    public bool WasPressed(InputPlayer player = null) => PlayerOr(player)?.WasPressed(this) ?? false;

    /// <summary>True on the frame its input was let go (all of it; not when taken away). See <see cref="InputPlayer.WasReleased"/>.</summary>
    public bool WasReleased(InputPlayer player = null) => PlayerOr(player)?.WasReleased(this) ?? false;

    /// <summary>True on the frame the action started: left idle (its triggers' lifecycle).</summary>
    public bool WasStarted(InputPlayer player = null) => PlayerOr(player)?.WasStarted(this) ?? false;

    /// <summary>True on the frame the action completed: went idle after firing (its triggers' lifecycle; not when cut off).</summary>
    public bool WasCompleted(InputPlayer player = null) => PlayerOr(player)?.WasCompleted(this) ?? false;

    /// <summary>True on the frame the action ended without firing, or was cut off (see <see cref="ActionState.EndReason"/>).</summary>
    public bool WasCanceled(InputPlayer player = null) => PlayerOr(player)?.WasCanceled(this) ?? false;

    /// <summary>
    /// Input buffering: true once per activation, if the action became triggered within the last
    /// <paramref name="withinSeconds"/> (or is triggered now) — <c>if (IsOnFloor() &amp;&amp; jump.ConsumeTriggered(0.15)) Jump();</c>
    /// See <see cref="InputPlayer.ConsumeTriggered"/>.
    /// </summary>
    public bool ConsumeTriggered(double withinSeconds = 0.0, InputPlayer player = null) => PlayerOr(player)?.ConsumeTriggered(this, withinSeconds) ?? false;

    /// <summary>Whether the action became triggered within the last <paramref name="withinSeconds"/> and was not consumed (see <see cref="ConsumeTriggered"/>).</summary>
    public bool WasTriggeredWithin(double withinSeconds, InputPlayer player = null) => PlayerOr(player)?.WasTriggeredWithin(this, withinSeconds) ?? false;

    /// <summary>
    /// True if the input went down since the previous frame of a loop — read it in <c>_PhysicsProcess</c> with
    /// <see cref="InputLoop.Physics"/> so no press is missed or seen twice (see <see cref="InputFrameView"/>).
    /// </summary>
    public bool WasPressed(InputLoop loop, InputPlayer player = null) => PlayerOr(player)?.GetFrame(loop).WasPressed(this) ?? false;

    /// <summary>True if the action fired since the previous frame of a loop.</summary>
    public bool WasTriggered(InputLoop loop, InputPlayer player = null) => PlayerOr(player)?.GetFrame(loop).WasTriggered(this) ?? false;

    /// <summary>True if the action's input was let go since the previous frame of a loop.</summary>
    public bool WasReleased(InputLoop loop, InputPlayer player = null) => PlayerOr(player)?.GetFrame(loop).WasReleased(this) ?? false;

    /// <summary>True if the action started (left idle) since the previous frame of a loop.</summary>
    public bool WasStarted(InputLoop loop, InputPlayer player = null) => PlayerOr(player)?.GetFrame(loop).WasStarted(this) ?? false;

    /// <summary>True if the action completed (went idle after firing) since the previous frame of a loop.</summary>
    public bool WasCompleted(InputLoop loop, InputPlayer player = null) => PlayerOr(player)?.GetFrame(loop).WasCompleted(this) ?? false;

    /// <summary>True if the action ended without firing, or was cut off, since the previous frame of a loop.</summary>
    public bool WasCanceled(InputLoop loop, InputPlayer player = null) => PlayerOr(player)?.GetFrame(loop).WasCanceled(this) ?? false;

    /// <summary>The action's value.</summary>
    public ActionValue Read(InputPlayer player = null) => PlayerOr(player)?.GetValue(this) ?? ActionValue.Zero(ValueKind);

    /// <summary>The value as on/off.</summary>
    public bool ReadBool(InputPlayer player = null) => Read(player).AsBool();

    /// <summary>The value's first axis (a trigger, a throttle).</summary>
    public float ReadFloat(InputPlayer player = null) => Read(player).AsFloat();

    /// <summary>The value's first two axes (a stick, movement, mouse look).</summary>
    public Vector2 ReadVector2(InputPlayer player = null) => Read(player).AsVector2();

    /// <summary>The value's first three axes.</summary>
    public Vector3 ReadVector3(InputPlayer player = null) => Read(player).AsVector3();

    /// <summary>The value as a rotation (see <see cref="ActionValue.AsQuaternion"/>: an action of a kind that holds no rotation throws).</summary>
    public Quaternion ReadRotation(InputPlayer player = null) => Read(player).AsQuaternion();

    /// <summary>The value as a whole number (an Integer action, a count).</summary>
    public int ReadInt(InputPlayer player = null) => Read(player).AsInt();

    /// <summary>An Enum action's option index (its default when there is no player).</summary>
    public int ReadOption(InputPlayer player = null)
    {
        var target = PlayerOr(player);
        return target != null ? target.ReadOption(this) : DefaultOptionIndex;
    }

    /// <summary>An Enum action's option id (empty when it has no options).</summary>
    public string ReadOptionId(InputPlayer player = null) => GetOption(ReadOption(player))?.Id ?? string.Empty;

    /// <summary>The value as a 3D pose (see <see cref="ActionValue.AsPose"/>; other kinds throw).</summary>
    public InputPose ReadPose(InputPlayer player = null) => Read(player).AsPose();

    /// <summary>The value as a 2D pose (see <see cref="ActionValue.AsPose2D"/>; other kinds throw).</summary>
    public InputPose2D ReadPose2D(InputPlayer player = null) => Read(player).AsPose2D();

    /// <summary>The value as a ray (a Ray3D action; other kinds throw).</summary>
    public InputRay ReadRay(InputPlayer player = null) => Read(player).AsRay();

    /// <summary>The value as a touch contact (a TouchContact action; other kinds throw).</summary>
    public TouchContact ReadTouch(InputPlayer player = null) => Read(player).AsTouch();

    /// <summary>The value as a pen sample (a PenSample action; other kinds throw).</summary>
    public PenSample ReadPen(InputPlayer player = null) => Read(player).AsPen();

    /// <summary>The tracked hand or body (null when there is none).</summary>
    public InputSkeleton ReadSkeleton(InputPlayer player = null) => Read(player).AsSkeleton();

    /// <summary>A custom value's record as <typeparamref name="T"/> (null when there is none).</summary>
    public T ReadCustom<T>(InputPlayer player = null) where T : class => Read(player).AsCustom<T>();

    /// <summary>The value with whether it is a real reading (see <see cref="InputSample"/>).</summary>
    public InputSample ReadSample(InputPlayer player = null)
        => PlayerOr(player)?.GetSample(this) ?? new InputSample(ActionValue.Zero(ValueKind), false, false, 0);

    /// <summary>Calls <paramref name="callback"/> for the given events. Dispose the result to stop.</summary>
    public InputPlayer.ActionSubscription On(ActionEvents events, Action<ActionEventArgs> callback, InputPlayer player = null)
    {
        var target = PlayerOr(player) ?? throw new InvalidOperationException(
            $"No input player for '{Name}': enable the Godot Enhanced Input plugin (it adds the EnhancedInput autoload) or pass a player.");
        return target.Bind(this, events, callback);
    }

    /// <summary>Calls <paramref name="callback"/> each time the action fires.</summary>
    public InputPlayer.ActionSubscription OnTriggered(Action callback, InputPlayer player = null) => On(ActionEvents.Triggered, _ => callback(), player);

    /// <summary>Calls <paramref name="callback"/> when the action's input goes down.</summary>
    public InputPlayer.ActionSubscription OnStarted(Action callback, InputPlayer player = null) => On(ActionEvents.Started, _ => callback(), player);

    /// <summary>Calls <paramref name="callback"/> when the input is let go after the action fired.</summary>
    public InputPlayer.ActionSubscription OnCompleted(Action callback, InputPlayer player = null) => On(ActionEvents.Completed, _ => callback(), player);

    /// <summary>Calls <paramref name="callback"/> when the action ends without firing or is cut off.</summary>
    public InputPlayer.ActionSubscription OnCanceled(Action callback, InputPlayer player = null) => On(ActionEvents.Canceled, _ => callback(), player);
}
