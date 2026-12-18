using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The host's GDScript forms: what a host does, in snake_case. Reading actions is a user's
/// (<c>EnhancedInput.create_user(route, null)</c>, then the user's own snake_case members): no method here reads a
/// default user or takes a user index. The user and route forms are in <c>EnhancedInput.Users.cs</c>.
/// </summary>
public partial class EnhancedInput : IScriptCalls
{
    bool IScriptCalls.ScriptRefused(string method, Exception error)
    {
        GD.PushError($"[GodotEnhancedInput] {method}: {error.Message}");
        return true;
    }

    // ------------------------------------------------------------------
    //  The host's script forms are generated from its members (and, as host forwarders, from InputRoute's factories
    //  and InputMapBridge, D4); these adapters keep the forms whose arguments or answers scripts give differently.
    // ------------------------------------------------------------------

    // find_action: the resource, its id or its name; null, with an error for a name that matches several.
    [IgnoreMember]
    private EnhancedInputAction ScriptFindAction(Variant action, string method)
    {
        if (action.VariantType == Variant.Type.Object) return action.AsGodotObject() as EnhancedInputAction;
        var found = FindAction(action.AsString(), out bool ambiguous);
        if (ambiguous) GD.PushError($"[GodotEnhancedInput] {method}: \"{action}\" names more than one action: use its id.");
        return found;
    }

    // feed_event: offers an event to the users the routes give it to, at the Direct stage.
    [IgnoreMember]
    private bool ScriptFeedEvent(InputEvent @event, string method) => FeedEvent(@event);

    // get_user: the open user whose get_id() is id, or null (a closed user, another host's, no such id).
    [IgnoreMember]
    private InputUser ScriptGetUser(string id, string method)
    {
        if (string.IsNullOrEmpty(id)) return null;
        foreach (var state in _world.Open)
            if (state.IsOpen && state.Id.ToString() == id) return state.View();
        return null;
    }

    // get_custom_device: null for no device type.
    [IgnoreMember]
    private InputDeviceInfo ScriptGetCustomDevice(string deviceType, int index, string method)
        => string.IsNullOrEmpty(deviceType) ? null : GetCustomDevice(deviceType, index);

    // publish_frames: InputLoop.Physics (0) or Process (1); false, with an error, for anything else.
    [IgnoreMember]
    private bool ScriptPublishFrames(long loop, string method)
    {
        if (loop is not ((long)InputLoop.Process or (long)InputLoop.Physics))   // the long itself: never cut to its low bits
        {
            GD.PushError($"[GodotEnhancedInput] {method}: {loop} is not an InputLoop (0 physics, 1 process).");
            return false;
        }
        PublishFrames((InputLoop)loop);
        return true;
    }

    // reset_all_input: an InputEndReason as an int or by name ("FocusLost"), null for Cleared; false, with an error,
    // for no such reason (nothing is cut off then).
    [IgnoreMember]
    private bool ScriptResetAllInput(Variant reason, string method)
    {
        var why = reason.VariantType == Variant.Type.Nil ? InputEndReason.Cleared : ScriptReads.EndReason(reason, method);
        if (why is not { } given) return false;
        ResetAllInput(given);
        return true;
    }

    // notify_joypad_connection: "" for a GUID, serial or name not known (a connected pad's are then read from Godot);
    // false, with an error, for a negative index.
    [IgnoreMember]
    private bool ScriptNotifyJoypadConnection(int device, bool connected, string guid, string serial, string name, string method)
    {
        if (device < 0)
        {
            GD.PushError($"[GodotEnhancedInput] {method}: {device} is not a joypad index.");
            return false;
        }
        NotifyJoypadConnection(device, connected, NullIfEmpty(guid), NullIfEmpty(serial), NullIfEmpty(name));
        return true;
    }

    // set_device_control: a bool, a number, a Vector2, Vector3 or Vector4, or a Quaternion (as x, y, z, w); false, with
    // an error, for no device type or control name, a negative index or another value.
    [IgnoreMember]
    private bool ScriptSetDeviceControl(string deviceType, int index, string control, Variant value, string method)
    {
        if (!DeviceArguments(method, deviceType, index, control)) return false;
        if (!ScriptReads.Numbers(value, out var rotation, out var numbers))
        {
            GD.PushError($"[GodotEnhancedInput] {method}: expected a bool, a number, a Vector2, Vector3, Vector4 or a Quaternion; got {value.VariantType}.");
            return false;
        }
        SetDeviceControl(deviceType, index, control, rotation is { } r ? ActionValue.FromQuaternion(r) : numbers);
        return true;
    }

    // set_device_pose: a whole pose as one sample, from a dictionary with the keys get_pose returns (position, rotation,
    // linear_velocity, angular_velocity, tracking; missing keys are neutral; "present": false or no tracking clears it).
    // False, with an error, for no device type or pose name, a negative index or a key of the wrong type.
    [IgnoreMember]
    private bool ScriptSetDevicePose(string deviceType, int index, string poseName, Godot.Collections.Dictionary pose, string method)
    {
        if (!DeviceArguments(method, deviceType, index, poseName)) return false;
        if (!ScriptSamples.TryFrom(ActionValueKind.Pose3D, pose ?? new Godot.Collections.Dictionary(), out var value, out var error))
        {
            GD.PushError($"[GodotEnhancedInput] {method}: {error}.");
            return false;
        }
        value.TryAsPose(out var sample);   // a Pose3D always gives its fields; untracked ones clear the pose
        SetDevicePose(deviceType, index, poseName, sample);
        return true;
    }

    // A backend device's type, runtime index and control (or pose) name, as GDScript gives them.
    [IgnoreMember]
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

    [IgnoreMember]
    private static string NullIfEmpty(string text) => string.IsNullOrEmpty(text) ? null : text;
}
