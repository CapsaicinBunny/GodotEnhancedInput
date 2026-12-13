using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The host's GDScript forms (api-proposal.md §5): what a host does, in snake_case. Reading actions is a user's
/// (<c>EnhancedInput.create_user(route, null)</c>, then the user's own snake_case members): no method here reads a
/// default user or takes a player index. The user and route forms are in <c>EnhancedInput.Users.cs</c>.
/// </summary>
public partial class EnhancedInput
{
    /// <summary>GDScript: an action of the host's configuration (the resource, its id or its name), or null (with an error for a name that matches several).</summary>
    public EnhancedInputAction find_action(Variant action)
    {
        if (action.VariantType == Variant.Type.Object) return action.AsGodotObject() as EnhancedInputAction;
        var found = FindAction(action.AsString(), out bool ambiguous);
        if (ambiguous) GD.PushError($"[GodotEnhancedInput] find_action: \"{action}\" names more than one action: use its id.");
        return found;
    }

    /// <summary>GDScript: offers an event to the users the routes give it to (<see cref="FeedEvent(InputEvent, IntakeStage)"/>).</summary>
    public bool feed_event(InputEvent @event) => FeedEvent(@event);

    /// <summary>GDScript: ticks every user (<see cref="TickMode.Manual"/>).</summary>
    public void tick(double delta) => Tick(delta);

    /// <summary>GDScript: the users a just-connected pad could belong to (<see cref="GetReconnectCandidates"/>).</summary>
    public Godot.Collections.Array<InputUser> get_reconnect_candidates(InputDeviceInfo device) => new(GetReconnectCandidates(device));

    /// <summary>GDScript: whether a pad waits for <see cref="ResolveJoypadReconnect"/>.</summary>
    public bool is_joypad_reconnect_pending(InputDeviceInfo device) => IsJoypadReconnectPending(device);

    /// <summary>GDScript: whether a pad that went back on its own can still be given to another candidate (<see cref="IsJoypadReconnectCorrectable"/>).</summary>
    public bool is_joypad_reconnect_correctable(InputDeviceInfo device) => IsJoypadReconnectCorrectable(device);

    /// <summary>GDScript: says whose pad a doubtful reconnection is (<see cref="ResolveJoypadReconnect"/>).</summary>
    public bool resolve_joypad_reconnect(InputDeviceInfo device, InputUser user) => ResolveJoypadReconnect(device, user);

    /// <summary>
    /// GDScript: the open user whose <c>get_id()</c> is <paramref name="id"/>, or null (a closed user, another host's,
    /// no such id) (<see cref="GetUser"/>).
    /// </summary>
    public InputUser get_user(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        foreach (var state in _world.Open)
            if (state.IsOpen && state.Id.ToString() == id) return state.View();
        return null;
    }

    /// <summary>GDScript: the joypad device at a Godot device index, the connected one first, or null (<see cref="GetJoypadDevice"/>).</summary>
    public InputDeviceInfo get_joypad_device(int index) => GetJoypadDevice(index);

    /// <summary>GDScript: a backend device by its type and runtime index, the connected one first, or null (<see cref="GetCustomDevice"/>).</summary>
    public InputDeviceInfo get_custom_device(string device_type, int index)
        => string.IsNullOrEmpty(device_type) ? null : GetCustomDevice(device_type, index);

    /// <summary>GDScript: the joypad indices connected now (<see cref="ConnectedJoypads"/>), a copy.</summary>
    public Godot.Collections.Array<int> get_connected_joypads() => new(ConnectedJoypads);

    /// <summary>GDScript: how many stuck keys or buttons the host has released (<see cref="StuckInputReleased"/>).</summary>
    [ApiTier(ApiTier.Tooling)]
    public int get_stuck_input_released() => StuckInputReleased;

    /// <summary>GDScript: every open user's state as text, plus the host's settings (<see cref="DescribeState"/>).</summary>
    [ApiTier(ApiTier.Tooling)]
    public string describe_state(bool only_active) => DescribeState(only_active);

    /// <summary>
    /// GDScript: starts a new frame of a loop for every user (<see cref="PublishFrames"/>): with
    /// <see cref="TickMode.Manual"/>, after <c>tick</c>. <paramref name="loop"/> is an <see cref="InputLoop"/>
    /// (<c>0</c> physics, <c>1</c> process); false, with an error, for anything else.
    /// </summary>
    public bool publish_frames(InputLoop loop)
    {
        if (loop is not (InputLoop.Process or InputLoop.Physics))
        {
            GD.PushError($"[GodotEnhancedInput] publish_frames: {(int)loop} is not an InputLoop (0 physics, 1 process).");
            return false;
        }
        PublishFrames(loop);
        return true;
    }

    /// <summary>
    /// GDScript: cuts off all held input of every user (<see cref="ResetAllInput(InputEndReason)"/>): the reason is an
    /// <see cref="InputEndReason"/> as an int or by name ("FocusLost"), null for <see cref="InputEndReason.Cleared"/>.
    /// False, with an error, for no such reason (nothing is cut off then).
    /// </summary>
    public bool reset_all_input(Variant reason)
    {
        var why = reason.VariantType == Variant.Type.Nil ? InputEndReason.Cleared : ScriptReads.EndReason(reason, "reset_all_input");
        if (why is not { } given) return false;
        ResetAllInput(given);
        return true;
    }

    /// <summary>GDScript: checks the device registry against the joypads Godot reports now (<see cref="VerifyConnectedDevices"/>).</summary>
    public void verify_connected_devices() => VerifyConnectedDevices();

    /// <summary>
    /// GDScript: a joypad connecting or disconnecting (<see cref="NotifyJoypadConnection(int, bool, string, string, string)"/>),
    /// for tests and tools; Godot's own pads are followed without it. <c>""</c> for a GUID, serial or name not known (a
    /// connected pad's are then read from Godot). False, with an error, for a negative index.
    /// </summary>
    [ApiTier(ApiTier.Extension)]
    public bool notify_joypad_connection(int device, bool connected, string guid, string serial, string name)
    {
        if (device < 0)
        {
            GD.PushError($"[GodotEnhancedInput] notify_joypad_connection: {device} is not a joypad index.");
            return false;
        }
        NotifyJoypadConnection(device, connected, NullIfEmpty(guid), NullIfEmpty(serial), NullIfEmpty(name));
        return true;
    }

    /// <summary>
    /// GDScript: sets a control of a backend device by its type and runtime index (<see cref="SetDeviceControl(string, int, string, Vector4)"/>):
    /// a bool, a number, a Vector2, Vector3 or Vector4, or a Quaternion (as x, y, z, w). False, with an error, for no
    /// device type or control name, a negative index or another value.
    /// </summary>
    [ApiTier(ApiTier.Extension)]
    public bool set_device_control(string device_type, int index, string control, Variant value)
    {
        if (!DeviceArguments("set_device_control", device_type, index, control)) return false;
        if (!ScriptReads.Numbers(value, out var rotation, out var numbers))
        {
            GD.PushError($"[GodotEnhancedInput] set_device_control: expected a bool, a number, a Vector2, Vector3, Vector4 or a Quaternion; got {value.VariantType}.");
            return false;
        }
        SetDeviceControl(device_type, index, control, rotation is { } r ? ActionValue.FromQuaternion(r) : numbers);
        return true;
    }

    /// <summary>
    /// GDScript: commits a whole pose of a backend device as one sample (<see cref="SetDevicePose"/>), from a dictionary
    /// with the keys <c>get_pose</c> returns (<c>position</c>, <c>rotation</c>, <c>linear_velocity</c>,
    /// <c>angular_velocity</c>, <c>tracking</c>; missing keys are neutral; <c>"present": false</c> or no tracking clears
    /// it). False, with an error, for no device type or pose name, a negative index or a key of the wrong type.
    /// </summary>
    [ApiTier(ApiTier.Extension)]
    public bool set_device_pose(string device_type, int index, string pose_name, Godot.Collections.Dictionary pose)
    {
        if (!DeviceArguments("set_device_pose", device_type, index, pose_name)) return false;
        if (!ScriptSamples.TryFrom(ActionValueKind.Pose3D, pose ?? new Godot.Collections.Dictionary(), out var value, out var error))
        {
            GD.PushError($"[GodotEnhancedInput] set_device_pose: {error}.");
            return false;
        }
        value.TryAsPose(out var sample);   // a Pose3D always gives its fields; untracked ones clear the pose
        SetDevicePose(device_type, index, pose_name, sample);
        return true;
    }

    // A backend device's type, runtime index and control (or pose) name, as GDScript gives them.
    private static bool DeviceArguments(string method, string deviceType, int index, string control)
    {
        string problem = string.IsNullOrEmpty(deviceType) ? "no device type"
            : index < 0 ? $"{index} is not a device index"
            : string.IsNullOrEmpty(control) ? "no control name"
            : null;
        if (problem == null) return true;
        GD.PushError($"[GodotEnhancedInput] {method}: {problem}.");
        return false;
    }

    private static string NullIfEmpty(string text) => string.IsNullOrEmpty(text) ? null : text;
}
