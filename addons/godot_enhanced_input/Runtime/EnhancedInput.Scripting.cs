using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The GDScript-friendly API: snake_case methods on the autoload taking an action as an id or name (or the
/// resource) — <c>EnhancedInput.was_pressed("jump")</c>, <c>EnhancedInput.get_vector("move")</c>. GDScript
/// cannot use C# overloads or default arguments, so each method reads player 0 and has a <c>_for</c> variant
/// taking the player index. Actions are looked up among the player's active contexts and its config.
/// </summary>
public partial class EnhancedInput
{
#pragma warning disable IDE1006, CA1707 // snake_case on purpose: these are GDScript's names.

    /// <summary>The action for an id, name or resource, as seen by a player (null when unknown).</summary>
    public EnhancedInputAction find_action(Variant action) => Resolve(action, 0);

    /// <summary>Whether the action is triggered (held, for an action without triggers).</summary>
    public bool is_triggered(Variant action) => is_triggered_for(action, 0);

    /// <summary><see cref="is_triggered"/> for a player.</summary>
    public bool is_triggered_for(Variant action, int player) => Player(player)?.IsTriggered(Resolve(action, player)) ?? false;

    /// <summary>Whether the action's input went down this frame, whatever its triggers do.</summary>
    public bool was_pressed(Variant action) => was_pressed_for(action, 0);

    /// <summary><see cref="was_pressed"/> for a player.</summary>
    public bool was_pressed_for(Variant action, int player) => Player(player)?.WasPressed(Resolve(action, player)) ?? false;

    /// <summary>Whether the action's input was let go this frame (all of it; not when taken away).</summary>
    public bool was_released(Variant action) => was_released_for(action, 0);

    /// <summary><see cref="was_released"/> for a player.</summary>
    public bool was_released_for(Variant action, int player) => Player(player)?.WasReleased(Resolve(action, player)) ?? false;

    /// <summary>Whether the action started (left idle) this frame: its triggers' lifecycle.</summary>
    public bool was_started(Variant action) => was_started_for(action, 0);

    /// <summary><see cref="was_started"/> for a player.</summary>
    public bool was_started_for(Variant action, int player) => Player(player)?.WasStarted(Resolve(action, player)) ?? false;

    /// <summary>Whether the action completed (went idle after firing) this frame: its triggers' lifecycle.</summary>
    public bool was_completed(Variant action) => was_completed_for(action, 0);

    /// <summary><see cref="was_completed"/> for a player.</summary>
    public bool was_completed_for(Variant action, int player) => Player(player)?.WasCompleted(Resolve(action, player)) ?? false;

    /// <summary>Whether the action fired this frame.</summary>
    public bool was_triggered(Variant action) => was_triggered_for(action, 0);

    /// <summary><see cref="was_triggered"/> for a player.</summary>
    public bool was_triggered_for(Variant action, int player) => Player(player)?.WasTriggered(Resolve(action, player)) ?? false;

    /// <summary>Whether the input went down since the previous physics step (read it in <c>_physics_process</c>).</summary>
    public bool was_pressed_in_physics(Variant action) => was_pressed_in_physics_for(action, 0);

    /// <summary><see cref="was_pressed_in_physics"/> for a player.</summary>
    public bool was_pressed_in_physics_for(Variant action, int player) => Player(player)?.PhysicsFrame.WasPressed(Resolve(action, player)) ?? false;

    /// <summary>Whether the action's input was let go since the previous physics step.</summary>
    public bool was_released_in_physics(Variant action) => was_released_in_physics_for(action, 0);

    /// <summary><see cref="was_released_in_physics"/> for a player.</summary>
    public bool was_released_in_physics_for(Variant action, int player) => Player(player)?.PhysicsFrame.WasReleased(Resolve(action, player)) ?? false;

    /// <summary>The value's first axis (a trigger, a throttle, a 1D axis).</summary>
    public float get_axis(Variant action) => get_axis_for(action, 0);

    /// <summary><see cref="get_axis"/> for a player.</summary>
    public float get_axis_for(Variant action, int player) => Player(player)?.ReadFloat(Resolve(action, player)) ?? 0f;

    /// <summary>The value's first two axes (a stick, movement).</summary>
    public Vector2 get_vector(Variant action) => get_vector_for(action, 0);

    /// <summary><see cref="get_vector"/> for a player.</summary>
    public Vector2 get_vector_for(Variant action, int player) => Player(player)?.ReadVector2(Resolve(action, player)) ?? Vector2.Zero;

    /// <summary>The value's first three axes.</summary>
    public Vector3 get_vector3(Variant action) => get_vector3_for(action, 0);

    /// <summary><see cref="get_vector3"/> for a player.</summary>
    public Vector3 get_vector3_for(Variant action, int player) => Player(player)?.ReadVector3(Resolve(action, player)) ?? Vector3.Zero;

    /// <summary>The value as a rotation (identity when the action holds none).</summary>
    public Quaternion get_rotation(Variant action) => get_rotation_for(action, 0);

    /// <summary><see cref="get_rotation"/> for a player.</summary>
    public Quaternion get_rotation_for(Variant action, int player)
    {
        var value = Value(action, player, ActionValue.HoldsRotation, "a rotation", ActionValueKind.Quaternion);
        return value.TryAsQuaternion(out var rotation) ? rotation : Quaternion.Identity;
    }

    /// <summary>Input buffering: true once per activation within the window (see <see cref="InputPlayer.ConsumeTriggered"/>).</summary>
    public bool consume_triggered(Variant action, double within_seconds) => consume_triggered_for(action, within_seconds, 0);

    /// <summary><see cref="consume_triggered"/> for a player.</summary>
    public bool consume_triggered_for(Variant action, double within_seconds, int player)
        => Player(player)?.ConsumeTriggered(Resolve(action, player), within_seconds) ?? false;

    /// <summary>Activates a mapping context (an id or name from the config, or the resource) on player 0.</summary>
    public bool activate_context(Variant context) => activate_context_for(context, 0);

    /// <summary><see cref="activate_context"/> for a player.</summary>
    public bool activate_context_for(Variant context, int player)
    {
        var target = Player(player);
        if (target == null) return false;
        if (context.AsGodotObject() is EnhancedInputMappingContext resource)
        {
            target.AddContext(resource, resource.DefaultPriority);
            return true;
        }
        return target.ActivateContext(context.AsString());
    }

    /// <summary>Deactivates a mapping context on player 0.</summary>
    public bool deactivate_context(Variant context) => deactivate_context_for(context, 0);

    /// <summary><see cref="deactivate_context"/> for a player.</summary>
    public bool deactivate_context_for(Variant context, int player)
    {
        var target = Player(player);
        if (target == null) return false;
        return context.AsGodotObject() is EnhancedInputMappingContext resource ? target.RemoveContext(resource) : target.DeactivateContext(context.AsString());
    }

    /// <summary>A prompt for the action ("Space / A") on the player's current device.</summary>
    public string get_prompt(Variant action) => get_prompt_for(action, 0);

    /// <summary><see cref="get_prompt"/> for a player (on that player's current device).</summary>
    public string get_prompt_for(Variant action, int player) => Player(player)?.GetPromptText(Resolve(action, player)) ?? string.Empty;

    /// <summary>The player with an index (null when there is none).</summary>
    public InputPlayer get_player(int index) => GetPlayer(index);

    /// <summary>
    /// Switches the first player to a binding layout of the loaded config, by id or name ("" goes back to the base
    /// bindings). False, and nothing changes, when there is no such layout.
    /// </summary>
    public bool set_layout(string layout) => set_layout_for(layout, 0);

    /// <summary>Switches a player to a binding layout by id or name ("" : the base bindings).</summary>
    public bool set_layout_for(string layout, int player) => Player(player)?.SetLayout(layout) ?? false;

    /// <summary>The id of the first player's binding layout ("" : the base bindings).</summary>
    public string get_layout() => get_layout_for(0);

    /// <summary>The id of a player's binding layout ("" : the base bindings).</summary>
    public string get_layout_for(int player) => Player(player)?.LayoutId ?? string.Empty;

    // ------------------------------------------------------------------
    //  Structured values
    // ------------------------------------------------------------------

    /// <summary>An Integer action's whole number.</summary>
    public int get_int(Variant action) => get_int_for(action, 0);

    /// <summary><see cref="get_int"/> for a player.</summary>
    public int get_int_for(Variant action, int player) => Player(player)?.ReadInt(Resolve(action, player)) ?? 0;

    /// <summary>An Enum action's option index (its default when nothing selected one; −1 without options).</summary>
    public int get_option(Variant action) => get_option_for(action, 0);

    /// <summary><see cref="get_option"/> for a player.</summary>
    public int get_option_for(Variant action, int player)
    {
        var resolved = Resolve(action, player);
        var target = Player(player);
        return target != null ? target.ReadOption(resolved) : resolved?.DefaultOptionIndex ?? -1;
    }

    /// <summary>An Enum action's option id (empty without options).</summary>
    public string get_option_id(Variant action) => get_option_id_for(action, 0);

    /// <summary><see cref="get_option_id"/> for a player.</summary>
    public string get_option_id_for(Variant action, int player)
    {
        var resolved = Resolve(action, player);
        return resolved?.GetOption(get_option_for(action, player))?.Id ?? string.Empty;
    }

    /// <summary>A Pose3D action as a transform (identity when untracked; see <see cref="get_pose_data"/> for tracking).</summary>
    public Transform3D get_pose(Variant action) => get_pose_for(action, 0);

    /// <summary><see cref="get_pose"/> for a player.</summary>
    public Transform3D get_pose_for(Variant action, int player)
    {
        Value(action, player, IsPose3D, "a pose", ActionValueKind.Pose3D).TryAsPose(out var pose);
        return pose.Transform;
    }

    /// <summary>A Pose3D action as a dictionary: position, rotation, linear_velocity, angular_velocity, tracking (flags), state, present, valid, timestamp (seconds).</summary>
    public Godot.Collections.Dictionary get_pose_data(Variant action) => get_pose_data_for(action, 0);

    /// <summary><see cref="get_pose_data"/> for a player.</summary>
    public Godot.Collections.Dictionary get_pose_data_for(Variant action, int player)
    {
        var value = Value(action, player, IsPose3D, "a pose", ActionValueKind.Pose3D);
        value.TryAsPose(out var pose);
        var data = Common(value);
        data["position"] = pose.Position;
        data["rotation"] = pose.Rotation;
        data["linear_velocity"] = pose.LinearVelocity;
        data["angular_velocity"] = pose.AngularVelocity;
        data["tracking"] = (int)pose.Tracking;
        data["state"] = pose.State.ToString();
        return data;
    }

    /// <summary>A Pose2D action as a transform.</summary>
    public Transform2D get_pose2d(Variant action) => get_pose2d_for(action, 0);

    /// <summary><see cref="get_pose2d"/> for a player.</summary>
    public Transform2D get_pose2d_for(Variant action, int player)
    {
        Value(action, player, IsPose, "a pose", ActionValueKind.Pose2D).TryAsPose2D(out var pose);
        return pose.Transform;
    }

    /// <summary>A Pose2D action as a dictionary: position, heading (radians), velocity, angular_velocity, tracking, present, valid, timestamp.</summary>
    public Godot.Collections.Dictionary get_pose2d_data(Variant action) => get_pose2d_data_for(action, 0);

    /// <summary><see cref="get_pose2d_data"/> for a player.</summary>
    public Godot.Collections.Dictionary get_pose2d_data_for(Variant action, int player)
    {
        var value = Value(action, player, IsPose, "a pose", ActionValueKind.Pose2D);
        value.TryAsPose2D(out var pose);
        var data = Common(value);
        data["position"] = pose.Position;
        data["heading"] = pose.Heading;
        data["velocity"] = pose.Velocity;
        data["angular_velocity"] = pose.AngularVelocity;
        data["tracking"] = (int)pose.Tracking;
        return data;
    }

    /// <summary>A Ray3D action as a dictionary: origin, direction, valid, present, timestamp.</summary>
    public Godot.Collections.Dictionary get_ray(Variant action) => get_ray_for(action, 0);

    /// <summary><see cref="get_ray"/> for a player.</summary>
    public Godot.Collections.Dictionary get_ray_for(Variant action, int player)
    {
        var value = Value(action, player, k => k == ActionValueKind.Ray3D, "a ray", ActionValueKind.Ray3D);
        value.TryAsRay(out var ray);
        var data = Common(value);
        data["origin"] = ray.Origin;
        data["direction"] = ray.Direction;
        return data;
    }

    /// <summary>A TouchContact action as a dictionary: finger, position, delta, velocity, pressure, phase, present, valid, timestamp.</summary>
    public Godot.Collections.Dictionary get_touch(Variant action) => get_touch_for(action, 0);

    /// <summary><see cref="get_touch"/> for a player.</summary>
    public Godot.Collections.Dictionary get_touch_for(Variant action, int player)
    {
        var value = Value(action, player, k => k == ActionValueKind.TouchContact, "a touch contact", ActionValueKind.TouchContact);
        value.TryAsTouch(out var touch);
        var data = Common(value);
        data["finger"] = touch.FingerId;
        data["position"] = touch.Position;
        data["delta"] = touch.Delta;
        data["velocity"] = touch.Velocity;
        data["pressure"] = touch.Pressure;
        data["phase"] = touch.Phase.ToString();
        return data;
    }

    /// <summary>A PenSample action as a dictionary: position, delta, pressure, tilt, eraser, in_contact, hovering, barrel_rotation, present, valid, timestamp.</summary>
    public Godot.Collections.Dictionary get_pen(Variant action) => get_pen_for(action, 0);

    /// <summary><see cref="get_pen"/> for a player.</summary>
    public Godot.Collections.Dictionary get_pen_for(Variant action, int player)
    {
        var value = Value(action, player, k => k == ActionValueKind.PenSample, "a pen sample", ActionValueKind.PenSample);
        value.TryAsPen(out var pen);
        var data = Common(value);
        data["position"] = pen.Position;
        data["delta"] = pen.Delta;
        data["pressure"] = pen.Pressure;
        data["tilt"] = pen.Tilt;
        data["eraser"] = pen.Eraser;
        data["in_contact"] = pen.InContact;
        data["hovering"] = pen.Hovering;
        data["barrel_rotation"] = pen.BarrelRotation;
        return data;
    }

    /// <summary>
    /// A Skeleton action as a dictionary: present, valid, actuated, flags, timestamp, layout (name), root (Transform3D)
    /// and joints (an Array of {name, position, rotation, radius, tracked}).
    /// </summary>
    public Godot.Collections.Dictionary get_skeleton(Variant action) => get_skeleton_for(action, 0);

    /// <summary><see cref="get_skeleton"/> for a player.</summary>
    public Godot.Collections.Dictionary get_skeleton_for(Variant action, int player)
    {
        var value = Value(action, player, k => k == ActionValueKind.Skeleton, "a skeleton", ActionValueKind.Skeleton);
        var data = Common(value);
        var skeleton = value.AsSkeleton();
        var joints = new Godot.Collections.Array();
        if (skeleton != null)
            for (int i = 0; i < skeleton.JointCount; i++)
            {
                var joint = skeleton.GetJoint(i);
                joints.Add(new Godot.Collections.Dictionary
                {
                    ["name"] = joint.Name, ["position"] = joint.Position, ["rotation"] = joint.Rotation, ["radius"] = joint.Radius, ["tracked"] = joint.IsTracked,
                });
            }
        data["layout"] = skeleton?.Layout.Name ?? string.Empty;
        data["root"] = skeleton?.RootTransform ?? Transform3D.Identity;
        data["joints"] = joints;
        return data;
    }

    /// <summary>One joint of a Skeleton action by name, as a transform (identity when there is none).</summary>
    public Transform3D get_joint(Variant action, string joint) => get_joint_for(action, joint, 0);

    /// <summary><see cref="get_joint"/> for a player.</summary>
    public Transform3D get_joint_for(Variant action, string joint, int player)
    {
        var skeleton = Value(action, player, k => k == ActionValueKind.Skeleton, "a skeleton", ActionValueKind.Skeleton).AsSkeleton();
        return skeleton != null && skeleton.TryGetJoint(joint, out var j) && j.IsTracked ? j.Transform : Transform3D.Identity;
    }

    /// <summary>A Custom action as a dictionary: present, valid, actuated, flags, timestamp, type, lanes (four Vector4) and payload (its own Variant).</summary>
    public Godot.Collections.Dictionary get_custom(Variant action) => get_custom_for(action, 0);

    /// <summary><see cref="get_custom"/> for a player.</summary>
    public Godot.Collections.Dictionary get_custom_for(Variant action, int player)
    {
        var value = Value(action, player, k => k == ActionValueKind.Custom, "a custom record", ActionValueKind.Custom);
        var data = Common(value);
        var payload = value.AsCustom<ICustomInputPayload>();
        data["type"] = payload?.TypeId ?? string.Empty;
        data["lanes"] = new Godot.Collections.Array { value.Raw, value.Lane1, value.Lane2, value.Lane3 };
        data["payload"] = payload != null ? payload.ToVariant() : default;
        return data;
    }

    /// <summary>Whether the action's value is a reading at all (a tracked pose, a contact, a selected option; numeric values: non-zero).</summary>
    public bool is_present(Variant action) => is_present_for(action, 0);

    /// <summary><see cref="is_present"/> for a player.</summary>
    public bool is_present_for(Variant action, int player) => Value(action, player).IsPresent;

    /// <summary>Whether the action's value is present and its fields are real readings (coherent, tracked).</summary>
    public bool is_value_valid(Variant action) => is_value_valid_for(action, 0);

    /// <summary><see cref="is_value_valid"/> for a player.</summary>
    public bool is_value_valid_for(Variant action, int player) => Value(action, player).IsValid;

#pragma warning restore IDE1006, CA1707

    private InputPlayer Player(int index) => GetPlayer(index);

    private ActionValue Value(Variant action, int player)
    {
        var resolved = Resolve(action, player);
        return ValueOf(resolved, player, resolved?.ValueKind ?? ActionValueKind.Digital);
    }

    // A typed getter's value, the action resolved once: an action of a kind that does not hold that kind of value is an
    // error (reported, not an exception thrown into the script), and the getter gets an absent value of the kind it
    // asked for — never a dictionary that says "present" and "valid" about nothing.
    private ActionValue Value(Variant action, int player, System.Func<ActionValueKind, bool> holds, string what, ActionValueKind kind)
    {
        var resolved = Resolve(action, player);
        if (resolved != null && !holds(resolved.ValueKind))
        {
            GD.PushError($"[GodotEnhancedInput] {resolved} is a {resolved.ValueKind} action, not {what}.");
            return ActionValue.Zero(kind);
        }
        return ValueOf(resolved, player, kind);
    }

    private ActionValue ValueOf(EnhancedInputAction resolved, int player, ActionValueKind kindWhenNone)
        => resolved == null ? ActionValue.Zero(kindWhenNone) : Player(player)?.GetValue(resolved) ?? ActionValue.Zero(resolved.ValueKind);

    // What AsPose reads (a rotation is a rotation-only pose), and what AsPose2D reads.
    private static bool IsPose3D(ActionValueKind kind) => kind is ActionValueKind.Pose3D or ActionValueKind.Pose2D || ActionValue.HoldsRotation(kind);

    private static bool IsPose(ActionValueKind kind) => kind is ActionValueKind.Pose3D or ActionValueKind.Pose2D;

    private static Godot.Collections.Dictionary Common(in ActionValue value) => new()
    {
        ["present"] = value.IsPresent,
        ["valid"] = value.IsValid,
        ["actuated"] = value.IsActuated,
        ["flags"] = (int)value.Flags,
        ["timestamp"] = value.Sample.TimestampSeconds,
    };

    private EnhancedInputAction Resolve(Variant action, int player)
    {
        if (action.VariantType == Variant.Type.Object) return action.AsGodotObject() as EnhancedInputAction;
        var name = action.AsString();
        if (string.IsNullOrEmpty(name)) return null;
        return GetPlayer(player)?.FindAction(name) ?? Configuration?.FindAction(name);
    }
}
