using System.Linq;
using Godot;

namespace GodotEnhancedInput;

// GDScript's form of Output: an object with the output's methods in snake_case (IHapticsOutput is a C# interface).
public sealed partial class InputUserHaptics
{
    /// <summary>
    /// GDScript: the object effects are sent to, as <see cref="set_output"/> took it; null while the output is a C# one
    /// (Godot's joypad vibration, the default, or one set from C#).
    /// </summary>
    [UserRead]
    public GodotObject get_output() => Output is ScriptHapticsOutput script ? script.Target : null;

    /// <summary>
    /// GDScript: sends the user's effects to <paramref name="output"/> instead of Godot's joypad vibration (as setting
    /// <see cref="Output"/> does): an object with the <see cref="IHapticsOutput"/> methods in snake_case,
    /// <c>start_joypad(device, weak, strong, seconds)</c>, <c>stop_joypad(device)</c>,
    /// <c>set_joypad_light(device, color)</c> and <c>vibrate_handheld(milliseconds, amplitude)</c>, and optionally
    /// <c>start_triggers(device, left, right, seconds)</c>, <c>set_trigger_resistance(device, side, resistance)</c> (the
    /// <see cref="IAdaptiveTriggerOutput"/> method; the resistance is a Dictionary with the keys
    /// <see cref="set_trigger_resistance"/> takes) and <c>set_force_feedback(device, force)</c> (the
    /// <see cref="IForceFeedbackOutput"/> method; a Dictionary with the keys <see cref="set_force_feedback"/> takes).
    /// Null goes back to Godot's joypad vibration (C# sets a new <see cref="GodotHapticsOutput"/>). False, with an
    /// error, for an object without the four required methods, or on a closed user.
    /// </summary>
    [UserChange]
    public bool set_output(GodotObject output)
    {
        if (!_a.Open("set_output")) return false;
        if (output != null && ScriptHapticsOutput.Missing(output) is { Length: > 0 } missing)
        {
            _a.Error("set_output", $"the output has no {string.Join(", ", missing)} method.");
            return false;
        }
        return _a.Change("set_output", () => Output = output == null ? new GodotHapticsOutput() : ScriptHapticsOutput.For(output));
    }
}

/// <summary>An <see cref="IHapticsOutput"/> that calls a script object's snake_case methods.</summary>
internal class ScriptHapticsOutput : IHapticsOutput
{
    private static readonly StringName StartJoypadMethod = "start_joypad", StopJoypadMethod = "stop_joypad",
        SetJoypadLightMethod = "set_joypad_light", VibrateHandheldMethod = "vibrate_handheld", StartTriggersMethod = "start_triggers";
    internal static readonly StringName SetTriggerResistanceMethod = "set_trigger_resistance", SetForceFeedbackMethod = "set_force_feedback";
    private static readonly StringName[] Required = { StartJoypadMethod, StopJoypadMethod, SetJoypadLightMethod, VibrateHandheldMethod };

    public readonly GodotObject Target;

    protected ScriptHapticsOutput(GodotObject target) => Target = target;

    /// <summary>The required methods <paramref name="target"/> lacks.</summary>
    public static string[] Missing(GodotObject target) => Required.Where(m => !target.HasMethod(m)).Select(m => m.ToString()).ToArray();

    /// <summary>The output for a target: it drives adaptive triggers and force feedback only when it has their methods.</summary>
    public static ScriptHapticsOutput For(GodotObject target)
    {
        bool triggers = target.HasMethod(SetTriggerResistanceMethod), forces = target.HasMethod(SetForceFeedbackMethod);
        return triggers && forces ? new WithTriggersAndForces(target)
            : triggers ? new WithTriggers(target)
            : forces ? new WithForces(target)
            : new ScriptHapticsOutput(target);
    }

    protected void Send(StringName method, params Variant[] args)
    {
        // A freed node gets nothing (a RefCounted is kept alive by this reference).
        if (GodotObject.IsInstanceValid(Target)) Target.Call(method, args);
    }

    public void StartJoypad(int device, float weak, float strong, float seconds) => Send(StartJoypadMethod, device, weak, strong, seconds);
    public void StopJoypad(int device) => Send(StopJoypadMethod, device);
    public void SetJoypadLight(int device, Color color) => Send(SetJoypadLightMethod, device, color);
    public void VibrateHandheld(int milliseconds, float amplitude) => Send(VibrateHandheldMethod, milliseconds, amplitude);

    public void StartTriggers(int device, float left, float right, float seconds)
    {
        if (Target.HasMethod(StartTriggersMethod)) Send(StartTriggersMethod, device, left, right, seconds);
    }

    // The dictionaries the snake_case set_trigger_resistance and set_force_feedback take.
    protected static Godot.Collections.Dictionary Data(TriggerResistance r) => new()
    {
        ["mode"] = (int)r.Mode, ["start"] = r.Start, ["end"] = r.End, ["strength"] = r.Strength, ["frequency"] = r.Frequency,
    };

    protected static Godot.Collections.Dictionary Data(ForceFeedback f) => new()
    {
        ["constant"] = f.Constant, ["spring"] = f.Spring, ["damper"] = f.Damper, ["friction"] = f.Friction, ["center"] = f.Center, ["jolt"] = f.Jolt,
    };

    private sealed class WithTriggers(GodotObject target) : ScriptHapticsOutput(target), IAdaptiveTriggerOutput
    {
        public void SetTriggerResistance(int device, TriggerSide side, TriggerResistance resistance)
            => Send(SetTriggerResistanceMethod, device, (int)side, Data(resistance));
    }

    private sealed class WithForces(GodotObject target) : ScriptHapticsOutput(target), IForceFeedbackOutput
    {
        public void SetForceFeedback(int device, ForceFeedback force) => Send(SetForceFeedbackMethod, device, Data(force));
    }

    private sealed class WithTriggersAndForces(GodotObject target) : ScriptHapticsOutput(target), IAdaptiveTriggerOutput, IForceFeedbackOutput
    {
        public void SetTriggerResistance(int device, TriggerSide side, TriggerResistance resistance)
            => Send(SetTriggerResistanceMethod, device, (int)side, Data(resistance));

        public void SetForceFeedback(int device, ForceFeedback force) => Send(SetForceFeedbackMethod, device, Data(force));
    }
}
