using System.Globalization;
using System.Runtime.CompilerServices;
using Godot;

namespace GodotEnhancedInput.Tests.Api.Behavior;

// A user's feature objects: haptics and its handles, sensors, prompts, view, layouts, control schemes and settings.
public static partial class BehaviorCases
{
    // ------------------------------------------------------------------
    //  Shared helpers of the feature rows
    // ------------------------------------------------------------------

    // What a world's haptics output was asked to do, in order: the same on both sides when the calls agree.
    private sealed class HapticsLog : IHapticsOutput, IAdaptiveTriggerOutput, IForceFeedbackOutput
    {
        public readonly List<string> Calls = new();
        private static string N(float f) => f.ToString("0.###", CultureInfo.InvariantCulture);
        public void StartJoypad(int device, float weak, float strong, float seconds) => Calls.Add($"start {device} {N(weak)} {N(strong)}");
        public void StopJoypad(int device) => Calls.Add($"stop {device}");
        public void SetJoypadLight(int device, Color color) => Calls.Add($"light {device} {color.ToHtml()}");
        public void VibrateHandheld(int milliseconds, float amplitude) => Calls.Add($"handheld {milliseconds} {N(amplitude)}");
        public void SetTriggerResistance(int device, TriggerSide side, TriggerResistance r)
            => Calls.Add($"trigger {device} {side} {r.Mode} {N(r.Start)} {N(r.End)} {N(r.Strength)} {N(r.Frequency)}");
        public void SetForceFeedback(int device, ForceFeedback f)
            => Calls.Add($"force {device} {N(f.Constant)} {N(f.Spring)} {N(f.Damper)} {N(f.Friction)} {N(f.Center)} {N(f.Jolt)}");
    }

    private static readonly ConditionalWeakTable<ParityWorld, HapticsLog> _haptics = new();

    private static HapticsLog Log(ParityWorld w) => _haptics.TryGetValue(w, out var log) ? log : null;

    private static T Obj<T>(ParityWorld w, string name) where T : GodotObject => (T)w.Objects[name].AsGodotObject();

    // A world whose user drives a DualSense (index 2: light, adaptive triggers, motors) into a recording output, with
    // two effects (buzz plays for a second, bad has a NaN duration). The world's own pads are unknown models.
    private static void Haptic(ParityWorld w)
    {
        w.Host.NotifyJoypadConnection(2, true, "guid-ds", "serial-ds", "DualSense Wireless Controller");
        var ds = w.Host.GetJoypadDevice(2);
        w.User.SetRoute(InputRoute.ForDevices(ds));
        var log = new HapticsLog();
        _haptics.AddOrUpdate(w, log);
        w.User.Haptics.Output = log;
        w.Add("ds", ds)
            .Add("buzz", new HapticEffect { ResourceName = "buzz", Weak = 0.25f, Strong = 0.5f, Duration = 1f, Handheld = false })
            .Add("bad", new HapticEffect { ResourceName = "bad", Duration = float.NaN, Handheld = false });
        w.Tick();
        log.Calls.Clear();
    }

    // A backend wheel the log records too.
    private sealed class Wheel : InputBackend
    {
        public HapticsLog Log;
        public InputDeviceInfo Device;
        public override string Name => "parity wheel";
        public override string Namespace => "parity";
        public override void Attached() => Device = AddDevice("wheel", 0, "Wheel", null);
        public override void Rumble(InputDeviceInfo device, float weak, float strong, float seconds)
            => Log.Calls.Add($"wheel rumble {device.Id} {weak.ToString("0.###", CultureInfo.InvariantCulture)} {strong.ToString("0.###", CultureInfo.InvariantCulture)}");
        public override void SetForceFeedback(InputDeviceInfo device, ForceFeedback force)
            => Log.Calls.Add($"wheel force {device.Id} {force.Spring.ToString("0.###", CultureInfo.InvariantCulture)}");
    }

    // Haptic, and the user also drives a backend wheel (w.wheel).
    private static void HapticWheel(ParityWorld w)
    {
        Haptic(w);
        var wheel = new Wheel { Log = Log(w) };
        w.Host.AddBackend(wheel);
        w.User.SetRoute(InputRoute.ForDevices(Obj<InputDeviceInfo>(w, "ds"), wheel.Device));
        w.Add("wheel", wheel.Device);
        w.Tick();
        Log(w).Calls.Clear();
    }

    private static void HapticClosed(ParityWorld w)
    {
        Haptic(w);
        w.User.Close();
    }

    // A rumble playing on every device of the user's, as w.handle.
    private static void Rumbling(ParityWorld w)
    {
        Haptic(w);
        w.Add("handle", w.User.Haptics.Rumble(0.25f, 0.75f, 2f));
        w.Tick();
        Log(w).Calls.Clear();
    }

    // What the output was sent over the next tick, and what plays.
    private static object Sent(ParityWorld w)
    {
        w.Tick();
        return new object[] { Log(w)?.Calls ?? new List<string>(), w.User.Haptics.Playing.Count };
    }

    // A C# change that returns nothing: its GDScript form answers true when it went ahead (docs/gdscript.md, "Closed
    // users": a change reports an error and returns false or null, so a script can tell).
    private static object Ok(Action change)
    {
        change();
        return true;
    }

    // What GDScript can get wrong and C# cannot express (a dictionary key, an int for an enum): C# would not compile, so
    // the script must refuse it as a C# caller error is refused.
    private static object Refused(string why) => throw new ArgumentException(why);

    // ------------------------------------------------------------------
    //  Haptics
    // ------------------------------------------------------------------

    [CaseSet]
    private static IEnumerable<BehaviorCase> FeatureHaptics()
    {
        const string H = "InputUserHaptics.";
        Func<ParityWorld, object> sent = Sent;

        yield return Case.Same(H + "get_user", "haptics.get_user", w => w.User.Haptics.User, "return w.user.haptics.get_user()", Haptic);
        yield return Case.Same(H + "get_user", "haptics.get_user of a closed user", w => w.User.Haptics.User, "return w.user.haptics.get_user()", HapticClosed);

        // play
        yield return Case.Same(H + "play", "haptics.play reaches the user's pad",
            w => w.User.Haptics.Play(Obj<HapticEffect>(w, "buzz"), 0.5f, false), "return w.user.haptics.play(w.buzz, 0.5, false)", Haptic, sent);
        yield return Case.Same(H + "play", "haptics.play looped, strength above 1 clamped",
            w => w.User.Haptics.Play(Obj<HapticEffect>(w, "buzz"), 3f, true).Strength, "return w.user.haptics.play(w.buzz, 3.0, true).get_strength()", Haptic, sent);
        yield return Case.Same(H + "play", "haptics.play without an effect",
            w => w.User.Haptics.Play(null, 1f, false), "return w.user.haptics.play(null, 1.0, false)", Haptic, sent);
        yield return Case.Same(H + "play", "haptics.play of an effect with a NaN duration",
            w => w.User.Haptics.Play(Obj<HapticEffect>(w, "bad"), 1f, false), "return w.user.haptics.play(w.bad, 1.0, false)", Haptic, sent);
        yield return Case.Same(H + "play", "haptics.play on a closed user",
            w => w.User.Haptics.Play(Obj<HapticEffect>(w, "buzz"), 1f, false), "return w.user.haptics.play(w.buzz, 1.0, false)", HapticClosed);

        // play_on
        yield return Case.Same(H + "play_on", "haptics.play_on the user's pad",
            w => w.User.Haptics.Play(Obj<InputDeviceInfo>(w, "ds"), Obj<HapticEffect>(w, "buzz"), 1f, false),
            "return w.user.haptics.play_on(w.ds, w.buzz, 1.0, false)", Haptic, sent);
        yield return Case.Same(H + "play_on", "haptics.play_on a pad that is not the user's",
            w => w.User.Haptics.Play(w.Pad, Obj<HapticEffect>(w, "buzz"), 1f, false), "return w.user.haptics.play_on(w.pad, w.buzz, 1.0, false)", Haptic, sent);
        yield return Case.Same(H + "play_on", "haptics.play_on the keyboard",
            w => w.User.Haptics.Play(w.Keyboard, Obj<HapticEffect>(w, "buzz"), 1f, false), "return w.user.haptics.play_on(w.keyboard, w.buzz, 1.0, false)", Haptic, sent);
        yield return Case.Same(H + "play_on", "haptics.play_on no device",
            w => w.User.Haptics.Play((InputDeviceInfo)null, Obj<HapticEffect>(w, "buzz"), 1f, false), "return w.user.haptics.play_on(null, w.buzz, 1.0, false)", Haptic, sent);
        yield return Case.Same(H + "play_on", "haptics.play_on without an effect",
            w => w.User.Haptics.Play(Obj<InputDeviceInfo>(w, "ds"), null, 1f, false), "return w.user.haptics.play_on(w.ds, null, 1.0, false)", Haptic, sent);
        yield return Case.Same(H + "play_on", "haptics.play_on a skipped device with a NaN effect",
            w => w.User.Haptics.Play(w.Pad, Obj<HapticEffect>(w, "bad"), 1f, false), "return w.user.haptics.play_on(w.pad, w.bad, 1.0, false)", Haptic, sent);
        yield return Case.Same(H + "play_on", "haptics.play_on on a closed user",
            w => w.User.Haptics.Play(Obj<InputDeviceInfo>(w, "ds"), Obj<HapticEffect>(w, "buzz"), 1f, false),
            "return w.user.haptics.play_on(w.ds, w.buzz, 1.0, false)", HapticClosed);

        // bind: the subscription plays the effect on the action's events
        static object PressAndSend(ParityWorld w)
        {
            w.Press(w.User, Key.Space, true);
            return Sent(w);
        }
        yield return Case.Same(H + "bind", "haptics.bind by name plays on each trigger",
            w => w.User.Haptics.Bind(w.Jump, ActionEvents.Triggered, Obj<HapticEffect>(w, "buzz"), 1f),
            "return w.user.haptics.bind(\"jump\", \"triggered\", w.buzz, 1.0)", Haptic, PressAndSend);
        yield return Case.Same(H + "bind", "haptics.bind by flags",
            w => w.User.Haptics.Bind(w.Jump, ActionEvents.Started | ActionEvents.Triggered, Obj<HapticEffect>(w, "buzz"), 0.5f),
            $"return w.user.haptics.bind(w.jump, {(int)(ActionEvents.Started | ActionEvents.Triggered)}, w.buzz, 0.5)", Haptic, PressAndSend);
        yield return Case.Same(H + "bind", "haptics.bind an unknown action",
            w => w.User.Haptics.Bind(w.User.FindAction("no_such_action"), ActionEvents.Triggered, Obj<HapticEffect>(w, "buzz"), 1f),
            "return w.user.haptics.bind(\"no_such_action\", \"triggered\", w.buzz, 1.0)", Haptic, PressAndSend);
        yield return Case.Same(H + "bind", "haptics.bind without an effect",
            w => w.User.Haptics.Bind(w.Jump, ActionEvents.Triggered, null, 1f), "return w.user.haptics.bind(w.jump, \"triggered\", null, 1.0)", Haptic, PressAndSend);
        yield return Case.Same(H + "bind", "haptics.bind an effect with a NaN duration",
            w => w.User.Haptics.Bind(w.Jump, ActionEvents.Triggered, Obj<HapticEffect>(w, "bad"), 1f), "return w.user.haptics.bind(w.jump, \"triggered\", w.bad, 1.0)", Haptic, PressAndSend);
        yield return Case.Same(H + "bind", "haptics.bind an unknown event name",
            w => Refused("no such event"), "return w.user.haptics.bind(w.jump, \"jumped\", w.buzz, 1.0)", Haptic, PressAndSend);
        yield return Case.Same(H + "bind", "haptics.bind no events",
            w => w.User.Haptics.Bind(w.Jump, ActionEvents.None, Obj<HapticEffect>(w, "buzz"), 1f), "return w.user.haptics.bind(w.jump, 0, w.buzz, 1.0)", Haptic, PressAndSend);
        yield return Case.Same(H + "bind", "haptics.bind flags that are no events",
            w => w.User.Haptics.Bind(w.Jump, (ActionEvents)64, Obj<HapticEffect>(w, "buzz"), 1f), "return w.user.haptics.bind(w.jump, 64, w.buzz, 1.0)", Haptic, PressAndSend);
        yield return Case.Same(H + "bind", "haptics.bind an empty array of events",
            w => w.User.Haptics.Bind(w.Jump, ActionEvents.None, Obj<HapticEffect>(w, "buzz"), 1f), "return w.user.haptics.bind(w.jump, [], w.buzz, 1.0)", Haptic, PressAndSend);
        yield return Case.Same(H + "bind", "haptics.bind on a closed user",
            w => w.User.Haptics.Bind(w.Jump, ActionEvents.Triggered, Obj<HapticEffect>(w, "buzz"), 1f), "return w.user.haptics.bind(w.jump, \"triggered\", w.buzz, 1.0)", HapticClosed);

        // stop, stop_effect, stop_all
        yield return Case.Same(H + "stop", "haptics.stop a playing handle",
            w => Ok(() => w.User.Haptics.Stop(Obj<HapticHandle>(w, "handle"))), "return w.user.haptics.stop(w.handle)", Rumbling, sent);
        yield return Case.Same(H + "stop", "haptics.stop no handle",
            w => Ok(() => w.User.Haptics.Stop(null)), "return w.user.haptics.stop(null)", Rumbling, sent);
        yield return Case.Same(H + "stop", "haptics.stop another user's handle",
            w => Ok(() => w.User.Haptics.Stop(w.Other.Haptics.Rumble(1f, 1f, 1f))), "return w.user.haptics.stop(w.other.haptics.rumble(1.0, 1.0, 1.0))", Rumbling, sent);
        yield return Case.Same(H + "stop", "haptics.stop on a closed user",
            w => Ok(() => w.User.Haptics.Stop(Obj<HapticHandle>(w, "handle"))), "return w.user.haptics.stop(w.handle)",
            w => { Rumbling(w); w.User.Close(); });
        yield return Case.Same(H + "stop_effect", "haptics.stop_effect stops every instance",
            w => Ok(() => w.User.Haptics.StopEffect(Obj<HapticEffect>(w, "buzz"))), "return w.user.haptics.stop_effect(w.buzz)",
            w => { Haptic(w); w.User.Haptics.Play(Obj<HapticEffect>(w, "buzz")); w.User.Haptics.Play(Obj<HapticEffect>(w, "buzz"), 0.5f, true); w.User.Haptics.Rumble(0.1f, 0.1f, 5f); }, sent);
        yield return Case.Same(H + "stop_effect", "haptics.stop_effect no effect",
            w => Ok(() => w.User.Haptics.StopEffect(null)), "return w.user.haptics.stop_effect(null)", Rumbling, sent);
        yield return Case.Same(H + "stop_effect", "haptics.stop_effect on a closed user",
            w => Ok(() => w.User.Haptics.StopEffect(Obj<HapticEffect>(w, "buzz"))), "return w.user.haptics.stop_effect(w.buzz)", HapticClosed);
        yield return Case.Same(H + "stop_all", "haptics.stop_all",
            w => Ok(() => w.User.Haptics.StopAll()), "return w.user.haptics.stop_all()", Rumbling, sent);
        yield return Case.Same(H + "stop_all", "haptics.stop_all on a closed user",
            w => Ok(() => w.User.Haptics.StopAll()), "return w.user.haptics.stop_all()", HapticClosed);

        // get_playing
        yield return Case.Same(H + "get_playing", "haptics.get_playing",
            w => w.User.Haptics.Playing, "return w.user.haptics.get_playing()", Rumbling);
        yield return Case.Same(H + "get_playing", "haptics.get_playing of a closed user",
            w => w.User.Haptics.Playing, "return w.user.haptics.get_playing()", w => { Rumbling(w); w.User.Close(); });

        // rumble, rumble_on
        yield return Case.Same(H + "rumble", "haptics.rumble",
            w => w.User.Haptics.Rumble(0.2f, 0.9f, 1f), "return w.user.haptics.rumble(0.2, 0.9, 1.0)", Haptic, sent);
        yield return Case.Same(H + "rumble", "haptics.rumble until stopped, strengths clamped",
            w => w.User.Haptics.Rumble(-1f, 4f, 0f), "return w.user.haptics.rumble(-1.0, 4.0, 0.0)", Haptic, sent);
        yield return Case.Same(H + "rumble", "haptics.rumble for NaN seconds",
            w => w.User.Haptics.Rumble(1f, 1f, float.NaN), "return w.user.haptics.rumble(1.0, 1.0, NAN)", Haptic, sent);
        yield return Case.Same(H + "rumble", "haptics.rumble for infinite seconds",
            w => w.User.Haptics.Rumble(1f, 1f, float.PositiveInfinity), "return w.user.haptics.rumble(1.0, 1.0, INF)", Haptic, sent);
        yield return Case.Same(H + "rumble", "haptics.rumble on a closed user",
            w => w.User.Haptics.Rumble(1f, 1f, 1f), "return w.user.haptics.rumble(1.0, 1.0, 1.0)", HapticClosed);
        yield return Case.Same(H + "rumble_on", "haptics.rumble_on the user's pad",
            w => w.User.Haptics.Rumble(Obj<InputDeviceInfo>(w, "ds"), 0.4f, 0.6f, 1f), "return w.user.haptics.rumble_on(w.ds, 0.4, 0.6, 1.0)", Haptic, sent);
        yield return Case.Same(H + "rumble_on", "haptics.rumble_on a pad that is not the user's",
            w => w.User.Haptics.Rumble(w.Pad2, 0.4f, 0.6f, 1f), "return w.user.haptics.rumble_on(w.pad2, 0.4, 0.6, 1.0)", Haptic, sent);
        yield return Case.Same(H + "rumble_on", "haptics.rumble_on no device",
            w => w.User.Haptics.Rumble(null, 0.4f, 0.6f, 1f), "return w.user.haptics.rumble_on(null, 0.4, 0.6, 1.0)", Haptic, sent);
        yield return Case.Same(H + "rumble_on", "haptics.rumble_on a skipped device for NaN seconds",
            w => w.User.Haptics.Rumble(w.Pad2, 0.4f, 0.6f, float.NaN), "return w.user.haptics.rumble_on(w.pad2, 0.4, 0.6, NAN)", Haptic, sent);
        yield return Case.Same(H + "rumble_on", "haptics.rumble_on on a closed user",
            w => w.User.Haptics.Rumble(Obj<InputDeviceInfo>(w, "ds"), 0.4f, 0.6f, 1f), "return w.user.haptics.rumble_on(w.ds, 0.4, 0.6, 1.0)", HapticClosed);

        // stop_rumble, stop_rumble_on
        yield return Case.Same(H + "stop_rumble", "haptics.stop_rumble",
            w => Ok(() => w.User.Haptics.StopRumble()), "return w.user.haptics.stop_rumble()", Rumbling, sent);
        yield return Case.Same(H + "stop_rumble", "haptics.stop_rumble on a closed user",
            w => Ok(() => w.User.Haptics.StopRumble()), "return w.user.haptics.stop_rumble()", HapticClosed);
        yield return Case.Same(H + "stop_rumble_on", "haptics.stop_rumble_on the user's pad",
            w => w.User.Haptics.StopRumble(Obj<InputDeviceInfo>(w, "ds")), "return w.user.haptics.stop_rumble_on(w.ds)", Rumbling, sent);
        yield return Case.Same(H + "stop_rumble_on", "haptics.stop_rumble_on a pad that is not the user's",
            w => w.User.Haptics.StopRumble(w.Pad), "return w.user.haptics.stop_rumble_on(w.pad)", Rumbling, sent);
        yield return Case.Same(H + "stop_rumble_on", "haptics.stop_rumble_on no device",
            w => w.User.Haptics.StopRumble(null), "return w.user.haptics.stop_rumble_on(null)", Rumbling, sent);
        yield return Case.Same(H + "stop_rumble_on", "haptics.stop_rumble_on on a closed user",
            w => w.User.Haptics.StopRumble(Obj<InputDeviceInfo>(w, "ds")), "return w.user.haptics.stop_rumble_on(w.ds)", HapticClosed);

        // set_light, set_light_on
        yield return Case.Same(H + "set_light", "haptics.set_light",
            w => w.User.Haptics.SetLight(new Color(1, 0, 0)), "return w.user.haptics.set_light(Color(1, 0, 0))", Haptic, sent);
        yield return Case.Same(H + "set_light", "haptics.set_light with no pad that has one",
            w => w.User.Haptics.SetLight(new Color(1, 0, 0)), "return w.user.haptics.set_light(Color(1, 0, 0))",
            w => { Haptic(w); w.User.SetRoute(InputRoute.ForDevices(w.Pad)); }, sent);
        yield return Case.Same(H + "set_light", "haptics.set_light on a closed user",
            w => w.User.Haptics.SetLight(new Color(1, 0, 0)), "return w.user.haptics.set_light(Color(1, 0, 0))", HapticClosed);
        yield return Case.Same(H + "set_light_on", "haptics.set_light_on the user's pad",
            w => w.User.Haptics.SetLight(Obj<InputDeviceInfo>(w, "ds"), new Color(0, 0, 1)), "return w.user.haptics.set_light_on(w.ds, Color(0, 0, 1))", Haptic, sent);
        yield return Case.Same(H + "set_light_on", "haptics.set_light_on a pad that is not the user's",
            w => w.User.Haptics.SetLight(w.Pad, new Color(0, 0, 1)), "return w.user.haptics.set_light_on(w.pad, Color(0, 0, 1))", Haptic, sent);
        yield return Case.Same(H + "set_light_on", "haptics.set_light_on no device",
            w => w.User.Haptics.SetLight(null, new Color(0, 0, 1)), "return w.user.haptics.set_light_on(null, Color(0, 0, 1))", Haptic, sent);
        yield return Case.Same(H + "set_light_on", "haptics.set_light_on on a closed user",
            w => w.User.Haptics.SetLight(Obj<InputDeviceInfo>(w, "ds"), new Color(0, 0, 1)), "return w.user.haptics.set_light_on(w.ds, Color(0, 0, 1))", HapticClosed);

        // set_trigger_resistance(_on): a TriggerResistance is a C# struct, a Dictionary in GDScript
        yield return Case.Same(H + "set_trigger_resistance", "haptics.set_trigger_resistance weapon",
            w => w.User.Haptics.SetTriggerResistance(TriggerSide.Right, TriggerResistance.Weapon(0.2f, 0.6f, 0.8f)),
            "return w.user.haptics.set_trigger_resistance(1, {\"mode\": 2, \"start\": 0.2, \"end\": 0.6, \"strength\": 0.8})", Haptic, sent);
        yield return Case.Same(H + "set_trigger_resistance", "haptics.set_trigger_resistance vibration",
            w => w.User.Haptics.SetTriggerResistance(TriggerSide.Left, TriggerResistance.Vibration(0.1f, 0.5f, 30f)),
            "return w.user.haptics.set_trigger_resistance(0, {\"mode\": 3, \"start\": 0.1, \"strength\": 0.5, \"frequency\": 30})", Haptic, sent);
        yield return Case.Same(H + "set_trigger_resistance", "haptics.set_trigger_resistance feedback, as its factory",
            w => w.User.Haptics.SetTriggerResistance(TriggerSide.Left, TriggerResistance.Feedback(0.3f, 0.7f)),
            "return w.user.haptics.set_trigger_resistance(0, {\"start\": 0.3, \"strength\": 0.7})", Haptic, sent);
        yield return Case.Same(H + "set_trigger_resistance", "haptics.set_trigger_resistance off",
            w => w.User.Haptics.SetTriggerResistance(TriggerSide.Left, TriggerResistance.Off),
            "return w.user.haptics.set_trigger_resistance(0, null)", Haptic, sent);
        yield return Case.Same(H + "set_trigger_resistance", "haptics.set_trigger_resistance of an undefined side",
            w => w.User.Haptics.SetTriggerResistance((TriggerSide)5, TriggerResistance.Feedback(0.3f, 0.7f)),
            "return w.user.haptics.set_trigger_resistance(5, {\"start\": 0.3, \"strength\": 0.7})", Haptic, sent);
        yield return Case.Same(H + "set_trigger_resistance", "haptics.set_trigger_resistance of an undefined mode",
            w => w.User.Haptics.SetTriggerResistance(TriggerSide.Left, new TriggerResistance { Mode = (TriggerResistanceMode)9, End = 1f, Strength = 0.7f }),
            "return w.user.haptics.set_trigger_resistance(0, {\"mode\": 9, \"strength\": 0.7})", Haptic, sent);
        yield return Case.Same(H + "set_trigger_resistance", "haptics.set_trigger_resistance of a NaN strength",
            w => w.User.Haptics.SetTriggerResistance(TriggerSide.Left, TriggerResistance.Feedback(0.3f, float.NaN)),
            "return w.user.haptics.set_trigger_resistance(0, {\"start\": 0.3, \"strength\": NAN})", Haptic, sent);
        yield return Case.Same(H + "set_trigger_resistance", "haptics.set_trigger_resistance of an infinite start",
            w => w.User.Haptics.SetTriggerResistance(TriggerSide.Left, TriggerResistance.Feedback(float.PositiveInfinity, 0.5f)),
            "return w.user.haptics.set_trigger_resistance(0, {\"start\": INF, \"strength\": 0.5})", Haptic, sent);
        yield return Case.Same(H + "set_trigger_resistance", "haptics.set_trigger_resistance with an unknown key",
            w => Refused("unknown key"), "return w.user.haptics.set_trigger_resistance(0, {\"force\": 0.7})", Haptic, sent);
        yield return Case.Same(H + "set_trigger_resistance", "haptics.set_trigger_resistance with a value of the wrong type",
            w => Refused("wrong type"), "return w.user.haptics.set_trigger_resistance(0, {\"strength\": \"high\"})", Haptic, sent);
        yield return Case.Same(H + "set_trigger_resistance", "haptics.set_trigger_resistance of a number",
            w => Refused("not a dictionary"), "return w.user.haptics.set_trigger_resistance(0, 0.5)", Haptic, sent);
        yield return Case.Same(H + "set_trigger_resistance", "haptics.set_trigger_resistance on a closed user",
            w => w.User.Haptics.SetTriggerResistance(TriggerSide.Left, TriggerResistance.Off), "return w.user.haptics.set_trigger_resistance(0, null)", HapticClosed);
        yield return Case.Same(H + "set_trigger_resistance_on", "haptics.set_trigger_resistance_on the user's pad",
            w => w.User.Haptics.SetTriggerResistance(Obj<InputDeviceInfo>(w, "ds"), TriggerSide.Right, TriggerResistance.Weapon(0.2f, 0.6f, 0.8f)),
            "return w.user.haptics.set_trigger_resistance_on(w.ds, 1, {\"mode\": 2, \"start\": 0.2, \"end\": 0.6, \"strength\": 0.8})", Haptic, sent);
        yield return Case.Same(H + "set_trigger_resistance_on", "haptics.set_trigger_resistance_on a pad that is not the user's",
            w => w.User.Haptics.SetTriggerResistance(w.Pad, TriggerSide.Right, TriggerResistance.Off),
            "return w.user.haptics.set_trigger_resistance_on(w.pad, 1, null)", Haptic, sent);
        yield return Case.Same(H + "set_trigger_resistance_on", "haptics.set_trigger_resistance_on no device",
            w => w.User.Haptics.SetTriggerResistance(null, TriggerSide.Right, TriggerResistance.Off),
            "return w.user.haptics.set_trigger_resistance_on(null, 1, null)", Haptic, sent);
        yield return Case.Same(H + "set_trigger_resistance_on", "haptics.set_trigger_resistance_on with an unknown key",
            w => Refused("unknown key"), "return w.user.haptics.set_trigger_resistance_on(w.ds, 1, {\"Strength\": 1})", Haptic, sent);
        yield return Case.Same(H + "set_trigger_resistance_on", "haptics.set_trigger_resistance_on on a closed user",
            w => w.User.Haptics.SetTriggerResistance(Obj<InputDeviceInfo>(w, "ds"), TriggerSide.Right, TriggerResistance.Off),
            "return w.user.haptics.set_trigger_resistance_on(w.ds, 1, null)", HapticClosed);

        // vibrate_handheld: a manual route has no touchscreen; a window route does
        static void Windowed(ParityWorld w)
        {
            Haptic(w);
            w.User.SetRoute(InputRoute.ForWindow(((SceneTree)Engine.GetMainLoop()).Root));
        }
        yield return Case.Same(H + "vibrate_handheld", "haptics.vibrate_handheld with the touchscreen",
            w => w.User.Haptics.VibrateHandheld(150, 0.5f), "return w.user.haptics.vibrate_handheld(150, 0.5)", Windowed, sent);
        yield return Case.Same(H + "vibrate_handheld", "haptics.vibrate_handheld at the default amplitude",
            w => w.User.Haptics.VibrateHandheld(), "return w.user.haptics.vibrate_handheld(200, -1.0)", Windowed, sent);
        yield return Case.Same(H + "vibrate_handheld", "haptics.vibrate_handheld without the touchscreen",
            w => w.User.Haptics.VibrateHandheld(150, 0.5f), "return w.user.haptics.vibrate_handheld(150, 0.5)", Haptic, sent);
        yield return Case.Same(H + "vibrate_handheld", "haptics.vibrate_handheld on a closed user",
            w => w.User.Haptics.VibrateHandheld(150, 0.5f), "return w.user.haptics.vibrate_handheld(150, 0.5)", HapticClosed);

        // set_force_feedback(_on): a ForceFeedback is a C# struct, a Dictionary in GDScript
        yield return Case.Same(H + "set_force_feedback", "haptics.set_force_feedback",
            w => w.User.Haptics.SetForceFeedback(new ForceFeedback { Constant = -0.5f, Spring = 0.4f, Damper = 0.2f, Friction = 0.1f, Center = 0.3f, Jolt = 0.9f }),
            "return w.user.haptics.set_force_feedback({\"constant\": -0.5, \"spring\": 0.4, \"damper\": 0.2, \"friction\": 0.1, \"center\": 0.3, \"jolt\": 0.9})", Haptic, sent);
        yield return Case.Same(H + "set_force_feedback", "haptics.set_force_feedback none",
            w => w.User.Haptics.SetForceFeedback(ForceFeedback.None), "return w.user.haptics.set_force_feedback(null)", Haptic, sent);
        yield return Case.Same(H + "set_force_feedback", "haptics.set_force_feedback of a NaN spring",
            w => w.User.Haptics.SetForceFeedback(new ForceFeedback { Spring = float.NaN }), "return w.user.haptics.set_force_feedback({\"spring\": NAN})", Haptic, sent);
        yield return Case.Same(H + "set_force_feedback", "haptics.set_force_feedback with an unknown key",
            w => Refused("unknown key"), "return w.user.haptics.set_force_feedback({\"springs\": 0.4})", Haptic, sent);
        yield return Case.Same(H + "set_force_feedback", "haptics.set_force_feedback with a value of the wrong type",
            w => Refused("wrong type"), "return w.user.haptics.set_force_feedback({\"spring\": true})", Haptic, sent);
        yield return Case.Same(H + "set_force_feedback", "haptics.set_force_feedback on a closed user",
            w => w.User.Haptics.SetForceFeedback(ForceFeedback.None), "return w.user.haptics.set_force_feedback(null)", HapticClosed);
        yield return Case.Same(H + "set_force_feedback_on", "haptics.set_force_feedback_on the user's pad",
            w => w.User.Haptics.SetForceFeedback(Obj<InputDeviceInfo>(w, "ds"), ForceFeedback.Centering(0.5f, 0.2f)),
            "return w.user.haptics.set_force_feedback_on(w.ds, {\"spring\": 0.5, \"damper\": 0.2})", Haptic, sent);
        yield return Case.Same(H + "set_force_feedback_on", "haptics.set_force_feedback_on a pad that is not the user's",
            w => w.User.Haptics.SetForceFeedback(w.Pad, ForceFeedback.Centering(0.5f, 0.2f)),
            "return w.user.haptics.set_force_feedback_on(w.pad, {\"spring\": 0.5, \"damper\": 0.2})", Haptic, sent);
        yield return Case.Same(H + "set_force_feedback_on", "haptics.set_force_feedback_on no device",
            w => w.User.Haptics.SetForceFeedback(null, ForceFeedback.None), "return w.user.haptics.set_force_feedback_on(null, null)", Haptic, sent);
        yield return Case.Same(H + "set_force_feedback_on", "haptics.set_force_feedback_on on a closed user",
            w => w.User.Haptics.SetForceFeedback(Obj<InputDeviceInfo>(w, "ds"), ForceFeedback.None), "return w.user.haptics.set_force_feedback_on(w.ds, null)", HapticClosed);

        // the strength settings' names and the refresh period
        static object Scaled(ParityWorld w)
        {
            w.User.Settings.SetValue("rumble_scale", 0.5);
            w.User.Haptics.Rumble(1f, 1f, 1f);
            return new object[] { w.User.Haptics.VibrationStrengthSetting, Sent(w) };
        }
        yield return Case.Same(H + "get_vibration_strength_setting", "haptics.get_vibration_strength_setting",
            w => w.User.Haptics.VibrationStrengthSetting, "return w.user.haptics.get_vibration_strength_setting()", Haptic);
        yield return Case.Same(H + "get_vibration_strength_setting", "haptics.get_vibration_strength_setting of a closed user",
            w => w.User.Haptics.VibrationStrengthSetting, "return w.user.haptics.get_vibration_strength_setting()", HapticClosed);
        yield return Case.Same(H + "set_vibration_strength_setting", "haptics.set_vibration_strength_setting scales the rumble",
            w => Ok(() => w.User.Haptics.VibrationStrengthSetting = "rumble_scale"), "return w.user.haptics.set_vibration_strength_setting(\"rumble_scale\")", Haptic, Scaled);
        yield return Case.Same(H + "set_vibration_strength_setting", "haptics.set_vibration_strength_setting empty",
            w => Ok(() => w.User.Haptics.VibrationStrengthSetting = ""), "return w.user.haptics.set_vibration_strength_setting(\"\")", Haptic, Scaled);
        yield return Case.Same(H + "set_vibration_strength_setting", "haptics.set_vibration_strength_setting on a closed user",
            w => Ok(() => w.User.Haptics.VibrationStrengthSetting = "rumble_scale"), "return w.user.haptics.set_vibration_strength_setting(\"rumble_scale\")", HapticClosed);
        static object ForceScaled(ParityWorld w)
        {
            w.User.Settings.SetValue("wheel_scale", 0.5);
            w.User.Haptics.SetForceFeedback(ForceFeedback.Centering(1f, 1f));
            return new object[] { w.User.Haptics.ForceFeedbackStrengthSetting, Sent(w) };
        }
        yield return Case.Same(H + "get_force_feedback_strength_setting", "haptics.get_force_feedback_strength_setting",
            w => w.User.Haptics.ForceFeedbackStrengthSetting, "return w.user.haptics.get_force_feedback_strength_setting()", Haptic);
        yield return Case.Same(H + "get_force_feedback_strength_setting", "haptics.get_force_feedback_strength_setting of a closed user",
            w => w.User.Haptics.ForceFeedbackStrengthSetting, "return w.user.haptics.get_force_feedback_strength_setting()", HapticClosed);
        yield return Case.Same(H + "set_force_feedback_strength_setting", "haptics.set_force_feedback_strength_setting scales the force",
            w => Ok(() => w.User.Haptics.ForceFeedbackStrengthSetting = "wheel_scale"), "return w.user.haptics.set_force_feedback_strength_setting(\"wheel_scale\")", Haptic, ForceScaled);
        yield return Case.Same(H + "set_force_feedback_strength_setting", "haptics.set_force_feedback_strength_setting on a closed user",
            w => Ok(() => w.User.Haptics.ForceFeedbackStrengthSetting = "wheel_scale"), "return w.user.haptics.set_force_feedback_strength_setting(\"wheel_scale\")", HapticClosed);
        yield return Case.Same(H + "get_refresh_seconds", "haptics.get_refresh_seconds",
            w => w.User.Haptics.RefreshSeconds, "return w.user.haptics.get_refresh_seconds()", Haptic);
        yield return Case.Same(H + "get_refresh_seconds", "haptics.get_refresh_seconds of a closed user",
            w => w.User.Haptics.RefreshSeconds, "return w.user.haptics.get_refresh_seconds()", HapticClosed);
        yield return Case.Same(H + "set_refresh_seconds", "haptics.set_refresh_seconds",
            w => Ok(() => w.User.Haptics.RefreshSeconds = 0.05f), "return w.user.haptics.set_refresh_seconds(0.05)", Haptic, w => w.User.Haptics.RefreshSeconds);
        yield return Case.Same(H + "set_refresh_seconds", "haptics.set_refresh_seconds NaN",
            w => Ok(() => w.User.Haptics.RefreshSeconds = float.NaN), "return w.user.haptics.set_refresh_seconds(NAN)", Haptic, w => w.User.Haptics.RefreshSeconds);
        yield return Case.Same(H + "set_refresh_seconds", "haptics.set_refresh_seconds on a closed user",
            w => Ok(() => w.User.Haptics.RefreshSeconds = 0.05f), "return w.user.haptics.set_refresh_seconds(0.05)", HapticClosed);

        // a backend device: the commands for every device reach it, and the _on forms that take one
        yield return Case.Same(H + "play_on", "haptics.play_on a backend wheel",
            w => w.User.Haptics.Play(Obj<InputDeviceInfo>(w, "wheel"), Obj<HapticEffect>(w, "buzz"), 1f, false),
            "return w.user.haptics.play_on(w.wheel, w.buzz, 1.0, false)", HapticWheel, sent);
        yield return Case.Same(H + "rumble", "haptics.rumble reaches a backend wheel",
            w => w.User.Haptics.Rumble(0.3f, 0.6f, 1f), "return w.user.haptics.rumble(0.3, 0.6, 1.0)", HapticWheel, sent);
        yield return Case.Same(H + "rumble_on", "haptics.rumble_on a backend wheel, strengths clamped",
            w => w.User.Haptics.Rumble(Obj<InputDeviceInfo>(w, "wheel"), 2f, 0.6f, 1f), "return w.user.haptics.rumble_on(w.wheel, 2.0, 0.6, 1.0)", HapticWheel, sent);
        yield return Case.Same(H + "stop_rumble_on", "haptics.stop_rumble_on a backend wheel",
            w => w.User.Haptics.StopRumble(Obj<InputDeviceInfo>(w, "wheel")), "return w.user.haptics.stop_rumble_on(w.wheel)",
            w => { HapticWheel(w); w.User.Haptics.Rumble(0.3f, 0.6f, 5f); w.Tick(); Log(w).Calls.Clear(); }, sent);
        yield return Case.Same(H + "set_force_feedback", "haptics.set_force_feedback reaches a backend wheel",
            w => w.User.Haptics.SetForceFeedback(ForceFeedback.Centering(0.5f, 0.1f)), "return w.user.haptics.set_force_feedback({\"spring\": 0.5, \"damper\": 0.1})", HapticWheel, sent);
        yield return Case.Same(H + "set_force_feedback_on", "haptics.set_force_feedback_on a backend wheel",
            w => w.User.Haptics.SetForceFeedback(Obj<InputDeviceInfo>(w, "wheel"), ForceFeedback.Centering(0.5f, 0.1f)),
            "return w.user.haptics.set_force_feedback_on(w.wheel, {\"spring\": 0.5, \"damper\": 0.1})", HapticWheel, sent);
    }

    // ------------------------------------------------------------------
    //  HapticHandle
    // ------------------------------------------------------------------

    [CaseSet]
    private static IEnumerable<BehaviorCase> FeatureHapticHandle()
    {
        const string P = "HapticHandle.";
        Func<ParityWorld, object> sent = Sent;
        static HapticHandle Handle(ParityWorld w) => Obj<HapticHandle>(w, "handle");
        static void OnPad(ParityWorld w)
        {
            Haptic(w);
            w.Add("handle", w.User.Haptics.Play(Obj<InputDeviceInfo>(w, "ds"), Obj<HapticEffect>(w, "buzz"), 0.5f, true));
            w.Tick(0.25);
            Log(w).Calls.Clear();
        }
        static void Ended(ParityWorld w)
        {
            Rumbling(w);
            Handle(w).Stop();
        }

        yield return Case.Same(P + "get_device", "handle.get_device on every device", w => Handle(w).Device, "return w.handle.get_device()", Rumbling);
        yield return Case.Same(P + "get_device", "handle.get_device on a pad", w => Handle(w).Device, "return w.handle.get_device()", OnPad);
        yield return Case.Same(P + "get_effect", "handle.get_effect", w => Handle(w).Effect, "return w.handle.get_effect()", OnPad);
        yield return Case.Same(P + "get_strength", "handle.get_strength", w => Handle(w).Strength, "return w.handle.get_strength()", OnPad);
        yield return Case.Same(P + "get_time", "handle.get_time after a quarter second", w => Handle(w).Time, "return w.handle.get_time()", OnPad);
        yield return Case.Same(P + "is_looping", "handle.is_looping", w => Handle(w).IsLooping, "return w.handle.is_looping()", OnPad);
        yield return Case.Same(P + "is_looping", "handle.is_looping of a rumble", w => Handle(w).IsLooping, "return w.handle.is_looping()", Rumbling);
        yield return Case.Same(P + "is_playing", "handle.is_playing", w => Handle(w).IsPlaying, "return w.handle.is_playing()", OnPad);
        yield return Case.Same(P + "is_playing", "handle.is_playing once stopped", w => Handle(w).IsPlaying, "return w.handle.is_playing()", Ended);
        yield return Case.Same(P + "is_playing", "handle.is_playing once its user closed", w => Handle(w).IsPlaying, "return w.handle.is_playing()",
            w => { Rumbling(w); w.User.Close(); });
        yield return Case.Same(P + "set_strength", "handle.set_strength while playing",
            w => Case.Do(() => Handle(w).Strength = 0.25f), "return w.handle.set_strength(0.25)", OnPad, w => new object[] { Handle(w).Strength, Sent(w) });
        yield return Case.Same(P + "set_strength", "handle.set_strength clamped",
            w => Case.Do(() => Handle(w).Strength = 7f), "return w.handle.set_strength(7.0)", OnPad, w => new object[] { Handle(w).Strength, Sent(w) });
        yield return Case.Same(P + "set_strength", "handle.set_strength NaN is silence",
            w => Case.Do(() => Handle(w).Strength = float.NaN), "return w.handle.set_strength(NAN)", OnPad, w => new object[] { Handle(w).Strength, Sent(w) });
        yield return Case.Same(P + "stop", "handle.stop", w => Case.Do(() => Handle(w).Stop()), "return w.handle.stop()", OnPad,
            w => new object[] { Handle(w).IsPlaying, Sent(w) });
        yield return Case.Same(P + "stop", "handle.stop again", w => Case.Do(() => Handle(w).Stop()), "return w.handle.stop()", Ended, sent);
        yield return Case.Same(P + "stop", "handle.stop once its user closed", w => Case.Do(() => Handle(w).Stop()), "return w.handle.stop()",
            w => { Rumbling(w); w.User.Close(); });
    }

    // ------------------------------------------------------------------
    //  A configured user: control schemes, layouts, icons and settings defaults
    // ------------------------------------------------------------------

    // The user loads a configuration with two schemes (kbm, pad_scheme), two layouts (alt; child, which inherits alt),
    // an icon set (Space has an icon with a file, the pad's A one without) and a default setting. In alt, Space becomes
    // J, gets the rebind id jump_alt, the groups kbm and alt, the Xbox Series controllers and a glyph; jump sums its
    // bindings. child adds a Hold trigger to it. w.jump_key is jump's Space binding, w.jump_pad its A binding.
    private static void Configured(ParityWorld w)
    {
        foreach (var b in w.Game.Bindings) b.EnsureId();
        foreach (var b in w.Menu.Bindings) b.EnsureId();
        var jumpKey = w.Game.Bindings[0];
        var jumpPad = w.Game.Bindings[1];
        jumpKey.Groups = new[] { "kbm" };
        jumpKey.RebindId = "jump_key";
        jumpPad.Groups = new[] { "pad" };
        var glyph = new PlaceholderTexture2D { ResourceName = "alt_glyph", Size = new Vector2(8, 8) };
        var alt = new InputBindingLayout { ResourceName = "alt", Id = "alt", DisplayName = "Alternative" };
        alt.ContextOverride(w.Game, true).Bindings.Add(new BindingLayoutOverride
        {
            BindingId = jumpKey.Id,
            Fields = BindingOverrideFields.Source | BindingOverrideFields.RebindId | BindingOverrideFields.Groups | BindingOverrideFields.Controllers | BindingOverrideFields.Glyph,
            Source = InputSource.ForKey(Key.J), RebindId = "jump_alt", Groups = new[] { "kbm", "alt" }, Controllers = ControllerFamilies.XboxSeries, PromptGlyph = glyph,
        });
        alt.Actions.Add(new ActionLayoutOverride { ActionId = w.Jump.Id, Fields = ActionOverrideFields.Accumulation, Accumulation = ValueAccumulation.Sum });
        var child = new InputBindingLayout { ResourceName = "child", Id = "child", Parent = alt };
        var hold = new HoldTrigger { ResourceName = "hold" };
        child.ContextOverride(w.Game, true).Bindings.Add(new BindingLayoutOverride
        {
            BindingId = jumpKey.Id, Fields = BindingOverrideFields.Triggers, Triggers = new Godot.Collections.Array<InputTrigger> { hold },
        });
        child.Actions.Add(new ActionLayoutOverride { ActionId = w.Jump.Id, Fields = ActionOverrideFields.Triggers, Triggers = new Godot.Collections.Array<InputTrigger> { new PressedTrigger { ResourceName = "pressed" } } });
        var kbm = InputControlScheme.Create("kbm", DeviceKinds.KeyboardMouse, new[] { "kbm" }, DeviceKinds.KeyboardMouse);
        kbm.SettingDefaults["look"] = 2.0;
        var padScheme = InputControlScheme.Create("pad", DeviceKinds.Joypad, new[] { "pad" }, DeviceKinds.Joypad);
        var icons = new PromptIconSet { ResourceName = "icons" };
        icons.Icons["key_space"] = GD.Load<Texture2D>("res://addons/godot_enhanced_input/icon.svg");
        icons.Icons["joy_a"] = new PlaceholderTexture2D { ResourceName = "joy_a_icon", Size = new Vector2(8, 8) };
        var config = new EnhancedInputConfig
        {
            Actions = new() { w.Jump, w.Fire, w.Throttle, w.Move }, Contexts = new() { w.Game, w.Menu },
            ControlSchemes = new() { kbm, padScheme }, Layouts = new() { alt, child }, PromptIcons = icons,
        };
        config.DefaultSettings["deadzone"] = 0.25;
        w.User.LoadConfiguration(config, false);
        w.Add("alt", alt).Add("child", child).Add("kbm", kbm).Add("pad_scheme", padScheme).Add("jump_key", jumpKey).Add("jump_pad", jumpPad)
            .Add("icons", icons).Add("other_icons", new PromptIconSet { ResourceName = "other" }).Add("glyph", glyph).Add("stray_layout", new InputBindingLayout { ResourceName = "stray", Id = "stray" })
            .Add("stray_scheme", InputControlScheme.Create("stray", DeviceKinds.Touch, new[] { "touch" }));
        w.Tick();
    }

    private static void ConfiguredClosed(ParityWorld w)
    {
        Configured(w);
        w.User.Close();
    }

    // Configured, the user's route giving it the keyboard and pad 0, and jump pressed on the pad then on the keyboard.
    private static void Used(ParityWorld w)
    {
        Configured(w);
        w.User.SetRoute(InputRoute.ForWindow(((SceneTree)Engine.GetMainLoop()).Root).WithDevices(w.Pad));
        w.User.Feed(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.A, Pressed = true });
        w.Tick();
        w.User.Feed(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.A, Pressed = false });
        w.Tick();
    }

    private static void UsedPad(ParityWorld w)
    {
        Used(w);
        w.User.Feed(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.B, Pressed = true });
        w.Tick();
    }

    private static void UsedKeys(ParityWorld w)
    {
        Used(w);
        w.Press(w.User, Key.Space, true);
    }

    // What the GDScript forms give for C#'s structs: the same fields, by snake_case name.
    private static Godot.Collections.Dictionary PromptData(ActionPrompt p) => new()
    {
        ["text"] = p.Text, ["source_text"] = p.SourceText, ["chord_text"] = p.ChordText, ["icon_key"] = p.IconKey,
        ["device_kind"] = (int)p.DeviceKind, ["style"] = (int)p.Style, ["binding"] = p.Binding, ["context"] = p.Context,
        ["action"] = p.Action, ["source"] = p.Source, ["controllers"] = (long)p.Controllers, ["layout_sets_glyph"] = p.LayoutSetsGlyph,
        ["layout_glyph"] = p.LayoutGlyph,
    };

    // Every public property of a resolved binding or action, by reflection, so a field C# adds must reach the script's
    // dictionary too: snake_case keys, enums as numbers, "" or an empty array for a null string or string array.
    private static Dictionary<string, object> BindingData(ResolvedBinding r) => StructData(r);

    private static Dictionary<string, object> ActionData(ResolvedAction r) => StructData(r);

    private static Dictionary<string, object> StructData(object value)
    {
        var data = new Dictionary<string, object>();
        foreach (var p in value.GetType().GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
        {
            var key = System.Text.RegularExpressions.Regex.Replace(p.Name, "(?<=[a-z0-9])([A-Z])", "_$1").ToLowerInvariant();
            var v = p.GetValue(value);
            data[key] = v switch
            {
                null when p.PropertyType == typeof(string) => "",
                null when p.PropertyType == typeof(string[]) => System.Array.Empty<string>(),
                System.Enum e => System.Convert.ToInt64(e, System.Globalization.CultureInfo.InvariantCulture),
                _ => v,
            };
        }
        return data;
    }

    private static InputDeviceKind? KindOf(int kind) => kind < 0 ? null : (InputDeviceKind)kind;

    // ------------------------------------------------------------------
    //  Prompts
    // ------------------------------------------------------------------

    [CaseSet]
    private static IEnumerable<BehaviorCase> FeaturePrompts()
    {
        const string P = "InputUserPrompts.";
        Func<ParityWorld, object> version = w => { w.Tick(); return w.User.Prompts.Version; };

        yield return Case.Same(P + "get_user", "prompts.get_user", w => w.User.Prompts.User, "return w.user.prompts.get_user()", Configured);

        foreach (var (arrange, on) in new (Action<ParityWorld>, string)[] { (UsedKeys, "the keyboard"), (UsedPad, "the pad"), (ConfiguredClosed, "a closed user") })
        {
            yield return Case.Same(P + "list", $"prompts.list of jump, last used on {on}",
                w => w.User.Prompts.List(w.Jump).Select(PromptData).ToList(), "return w.user.prompts.list(w.jump, null)", arrange);
            yield return Case.Same(P + "text", $"prompts.text of jump, last used on {on}", w => w.User.Prompts.Text(w.Jump), "return w.user.prompts.text(\"jump\")", arrange);
            yield return Case.Same(P + "icon", $"prompts.icon of jump, last used on {on}", w => w.User.Prompts.Icon(w.Jump), "return w.user.prompts.icon(w.jump)", arrange);
            yield return Case.Same(P + "bbcode", $"prompts.bbcode of jump, last used on {on}", w => w.User.Prompts.BBCode(w.Jump), "return w.user.prompts.bbcode(w.jump, 0)", arrange);
            yield return Case.Same(P + "bbcode", $"prompts.bbcode of jump 24 high, last used on {on}",
                w => w.User.Prompts.BBCode(w.Jump, null, " / ", 24), "return w.user.prompts.bbcode(w.jump, 24)", arrange);
        }
        // every device kind (null in GDScript, −1 here: the last used one) and joypad style (null: the detected one)
        static string G(int v) => v < 0 ? "null" : v.ToString(System.Globalization.CultureInfo.InvariantCulture);
        foreach (int kind in new[] { -1, 0, 1, 2, 3, 4, 5 })
        {
            yield return Case.Same(P + "list", $"prompts.list of move for kind {kind}",
                w => w.User.Prompts.List(w.Move, KindOf(kind)).Select(PromptData).ToList(), $"return w.user.prompts.list(w.move, {G(kind)})", UsedPad);
            yield return Case.Same(P + "text_for", $"prompts.text_for of jump for kind {kind}",
                w => w.User.Prompts.Text(w.Jump, KindOf(kind), " | "), $"return w.user.prompts.text_for(w.jump, {G(kind)}, \" | \")", UsedKeys);
            yield return Case.Same(P + "icon_for", $"prompts.icon_for of jump for kind {kind}",
                w => w.User.Prompts.Icon(w.Jump, KindOf(kind)), $"return w.user.prompts.icon_for(w.jump, {G(kind)})", UsedKeys);
            yield return Case.Same(P + "bbcode_for", $"prompts.bbcode_for of jump for kind {kind}",
                w => w.User.Prompts.BBCode(w.Jump, KindOf(kind), " or ", 16), $"return w.user.prompts.bbcode_for(w.jump, {G(kind)}, \" or \", 16)", UsedKeys);
            foreach (int style in new[] { -1, 0, 1, 2, 3, 4 })
                yield return Case.Same(P + "list_for", $"prompts.list_for of jump for kind {kind}, style {style}",
                    w => w.User.Prompts.List(w.Jump, KindOf(kind), style < 0 ? null : (JoypadStyle)style).Select(PromptData).ToList(),
                    $"return w.user.prompts.list_for(w.jump, {G(kind)}, {G(style)})", UsedPad);
        }
        yield return Case.Same(P + "text_for", "prompts.text_for of move with no separator",
            w => w.User.Prompts.Text(w.Move, InputDeviceKind.KeyboardMouse, ""), "return w.user.prompts.text_for(w.move, 1, \"\")", UsedKeys);
        yield return Case.Same(P + "text_for", "prompts.text_for of jump in the alt layout",
            w => w.User.Prompts.Text(w.Jump, null, " / "), "return w.user.prompts.text_for(w.jump, null, \" / \")", w => { UsedKeys(w); w.User.Layouts.Set("alt"); });
        yield return Case.Same(P + "list", "prompts.list of jump in the alt layout (its glyph)",
            w => w.User.Prompts.List(w.Jump, InputDeviceKind.KeyboardMouse).Select(PromptData).ToList(), "return w.user.prompts.list(w.jump, 1)",
            w => { UsedKeys(w); w.User.Layouts.Set("alt"); });
        yield return Case.Same(P + "icon", "prompts.icon of jump in the alt layout (its glyph)",
            w => w.User.Prompts.Icon(w.Jump), "return w.user.prompts.icon(w.jump)", w => { UsedKeys(w); w.User.Layouts.Set("alt"); });
        // refusals: an unknown action, an undefined kind or style
        yield return Case.Same(P + "list", "prompts.list of an unknown action", w => w.User.Prompts.List(w.User.FindAction("no_such_action")), "return w.user.prompts.list(\"no_such_action\", null)", UsedKeys);
        yield return Case.Same(P + "list", "prompts.list refuses -1, which is no kind (null is the last used)", w => w.User.Prompts.List(w.Jump, (InputDeviceKind)(-1)), "return w.user.prompts.list(w.jump, -1)", UsedKeys);
        yield return Case.Same(P + "list_for", "prompts.list_for refuses -1 as a style", w => w.User.Prompts.List(w.Jump, null, (JoypadStyle)(-1)), "return w.user.prompts.list_for(w.jump, null, -1)", UsedKeys);
        yield return Case.Same(P + "text_for", "prompts.text_for refuses a kind by name", w => w.User.Prompts.Text(w.Jump, (InputDeviceKind)(-1), " / "), "return w.user.prompts.text_for(w.jump, \"keyboard\", \" / \")", UsedKeys);
        yield return Case.Same(P + "list", "prompts.list of an undefined kind", w => w.User.Prompts.List(w.Jump, (InputDeviceKind)9), "return w.user.prompts.list(w.jump, 9)", UsedKeys);
        yield return Case.Same(P + "list_for", "prompts.list_for of an unknown action", w => w.User.Prompts.List(null, null, null), "return w.user.prompts.list_for(\"no_such_action\", null, null)", UsedKeys);
        yield return Case.Same(P + "list_for", "prompts.list_for of an undefined style",
            w => w.User.Prompts.List(w.Jump, InputDeviceKind.Joypad, (JoypadStyle)9), "return w.user.prompts.list_for(w.jump, 2, 9)", UsedKeys);
        yield return Case.Same(P + "text", "prompts.text of an unknown action", w => w.User.Prompts.Text(null), "return w.user.prompts.text(\"no_such_action\")", UsedKeys);
        yield return Case.Same(P + "text", "prompts.text of a context (not an action)", w => w.User.Prompts.Text(null), "return w.user.prompts.text(w.game)", UsedKeys);
        yield return Case.Same(P + "text_for", "prompts.text_for of an unknown action", w => w.User.Prompts.Text(null, null, " / "), "return w.user.prompts.text_for(\"no_such_action\", null, \" / \")", UsedKeys);
        yield return Case.Same(P + "text_for", "prompts.text_for of an undefined kind", w => w.User.Prompts.Text(w.Jump, (InputDeviceKind)9, " / "), "return w.user.prompts.text_for(w.jump, 9, \" / \")", UsedKeys);
        yield return Case.Same(P + "icon", "prompts.icon of an unknown action", w => w.User.Prompts.Icon(null), "return w.user.prompts.icon(\"no_such_action\")", UsedKeys);
        yield return Case.Same(P + "icon_for", "prompts.icon_for of an unknown action", w => w.User.Prompts.Icon(null, null), "return w.user.prompts.icon_for(\"no_such_action\", null)", UsedKeys);
        yield return Case.Same(P + "icon_for", "prompts.icon_for of an undefined kind", w => w.User.Prompts.Icon(w.Jump, (InputDeviceKind)9), "return w.user.prompts.icon_for(w.jump, 9)", UsedKeys);
        yield return Case.Same(P + "bbcode", "prompts.bbcode of an unknown action", w => w.User.Prompts.BBCode(null), "return w.user.prompts.bbcode(\"no_such_action\", 0)", UsedKeys);
        yield return Case.Same(P + "bbcode_for", "prompts.bbcode_for of an unknown action", w => w.User.Prompts.BBCode(null, null, " / ", 0), "return w.user.prompts.bbcode_for(\"no_such_action\", null, \" / \", 0)", UsedKeys);
        yield return Case.Same(P + "bbcode_for", "prompts.bbcode_for of an undefined kind", w => w.User.Prompts.BBCode(w.Jump, (InputDeviceKind)9, " / ", 0), "return w.user.prompts.bbcode_for(w.jump, 9, \" / \", 0)", UsedKeys);
        yield return Case.Same(P + "bbcode_for", "prompts.bbcode_for with a negative height", w => w.User.Prompts.BBCode(w.Jump, null, " / ", -5), "return w.user.prompts.bbcode_for(w.jump, null, \" / \", -5)", UsedKeys);

        // the device in use
        foreach (var (arrange, on) in new (Action<ParityWorld>, string)[] { (UsedKeys, "the keyboard"), (UsedPad, "the pad"), (Configured, "nothing yet"), (ConfiguredClosed, "a closed user") })
        {
            yield return Case.Same(P + "get_current_device", $"prompts.get_current_device after {on}", w => w.User.Prompts.CurrentDevice, "return w.user.prompts.get_current_device()", arrange);
            yield return Case.Same(P + "get_last_device_kind", $"prompts.get_last_device_kind after {on}", w => w.User.Prompts.LastDeviceKind, "return w.user.prompts.get_last_device_kind()", arrange);
            yield return Case.Same(P + "get_last_joypad", $"prompts.get_last_joypad after {on}", w => w.User.Prompts.LastJoypad, "return w.user.prompts.get_last_joypad()", arrange);
            yield return Case.Same(P + "get_joypad_style", $"prompts.get_joypad_style after {on}", w => w.User.Prompts.JoypadStyle, "return w.user.prompts.get_joypad_style()", arrange);
            yield return Case.Same(P + "get_version", $"prompts.get_version after {on}", w => w.User.Prompts.Version, "return w.user.prompts.get_version()", arrange);
        }

        // the icon set
        yield return Case.Same(P + "get_icon_set", "prompts.get_icon_set", w => w.User.Prompts.IconSet, "return w.user.prompts.get_icon_set()", Configured);
        yield return Case.Same(P + "get_icon_set", "prompts.get_icon_set of a closed user", w => w.User.Prompts.IconSet, "return w.user.prompts.get_icon_set()", ConfiguredClosed);
        yield return Case.Same(P + "set_icon_set", "prompts.set_icon_set none",
            w => Ok(() => w.User.Prompts.IconSet = null), "return w.user.prompts.set_icon_set(null)", UsedKeys, w => new object[] { w.User.Prompts.BBCode(w.Jump), version(w) });
        yield return Case.Same(P + "set_icon_set", "prompts.set_icon_set another",
            w => Ok(() => w.User.Prompts.IconSet = Obj<PromptIconSet>(w, "other_icons")), "return w.user.prompts.set_icon_set(w.other_icons)", UsedKeys,
            w => new object[] { w.User.Prompts.Icon(w.Jump), version(w) });
        yield return Case.Same(P + "set_icon_set", "prompts.set_icon_set on a closed user", w => Ok(() => w.User.Prompts.IconSet = null), "return w.user.prompts.set_icon_set(null)", ConfiguredClosed);

        // the joypad style override
        yield return Case.Same(P + "get_joypad_style_override", "prompts.get_joypad_style_override unset", w => w.User.Prompts.JoypadStyleOverride, "return w.user.prompts.get_joypad_style_override()", UsedPad);
        yield return Case.Same(P + "get_joypad_style_override", "prompts.get_joypad_style_override set",
            w => w.User.Prompts.JoypadStyleOverride, "return w.user.prompts.get_joypad_style_override()", w => { UsedPad(w); w.User.Prompts.JoypadStyleOverride = JoypadStyle.Nintendo; });
        yield return Case.Same(P + "get_joypad_style_override", "prompts.get_joypad_style_override of a closed user",
            w => w.User.Prompts.JoypadStyleOverride, "return w.user.prompts.get_joypad_style_override()", w => { UsedPad(w); w.User.Prompts.JoypadStyleOverride = JoypadStyle.Nintendo; w.User.Close(); });
        Func<ParityWorld, object> styled = w => new object[] { w.User.Prompts.JoypadStyle, w.User.Prompts.Text(w.Jump, InputDeviceKind.Joypad), version(w) };
        yield return Case.Same(P + "set_joypad_style_override", "prompts.set_joypad_style_override PlayStation",
            w => Ok(() => w.User.Prompts.JoypadStyleOverride = JoypadStyle.PlayStation), "return w.user.prompts.set_joypad_style_override(2)", UsedPad, styled);
        yield return Case.Same(P + "set_joypad_style_override", "prompts.set_joypad_style_override none",
            w => Ok(() => w.User.Prompts.JoypadStyleOverride = null), "return w.user.prompts.set_joypad_style_override(null)",
            w => { UsedPad(w); w.User.Prompts.JoypadStyleOverride = JoypadStyle.Nintendo; }, styled);
        yield return Case.Same(P + "set_joypad_style_override", "prompts.set_joypad_style_override undefined",
            w => Ok(() => w.User.Prompts.JoypadStyleOverride = (JoypadStyle)9), "return w.user.prompts.set_joypad_style_override(9)", UsedPad, styled);
        yield return Case.Same(P + "set_joypad_style_override", "prompts.set_joypad_style_override by name",
            w => Refused("a name"), "return w.user.prompts.set_joypad_style_override(\"xbox\")", UsedPad, styled);
        yield return Case.Same(P + "set_joypad_style_override", "prompts.set_joypad_style_override on a closed user",
            w => Ok(() => w.User.Prompts.JoypadStyleOverride = JoypadStyle.PlayStation), "return w.user.prompts.set_joypad_style_override(2)", ConfiguredClosed);

        // thresholds
        yield return Case.Same(P + "get_mouse_motion_threshold", "prompts.get_mouse_motion_threshold", w => w.User.Prompts.MouseMotionThreshold, "return w.user.prompts.get_mouse_motion_threshold()", Configured);
        yield return Case.Same(P + "get_mouse_motion_threshold", "prompts.get_mouse_motion_threshold of a closed user", w => w.User.Prompts.MouseMotionThreshold, "return w.user.prompts.get_mouse_motion_threshold()", ConfiguredClosed);
        yield return Case.Same(P + "set_mouse_motion_threshold", "prompts.set_mouse_motion_threshold",
            w => Ok(() => w.User.Prompts.MouseMotionThreshold = 12f), "return w.user.prompts.set_mouse_motion_threshold(12)", Configured, w => w.User.Prompts.MouseMotionThreshold);
        yield return Case.Same(P + "set_mouse_motion_threshold", "prompts.set_mouse_motion_threshold negative",
            w => Ok(() => w.User.Prompts.MouseMotionThreshold = -3f), "return w.user.prompts.set_mouse_motion_threshold(-3.0)", Configured, w => w.User.Prompts.MouseMotionThreshold);
        yield return Case.Same(P + "set_mouse_motion_threshold", "prompts.set_mouse_motion_threshold NaN",
            w => Ok(() => w.User.Prompts.MouseMotionThreshold = float.NaN), "return w.user.prompts.set_mouse_motion_threshold(NAN)", Configured, w => w.User.Prompts.MouseMotionThreshold);
        yield return Case.Same(P + "set_mouse_motion_threshold", "prompts.set_mouse_motion_threshold on a closed user",
            w => Ok(() => w.User.Prompts.MouseMotionThreshold = 12f), "return w.user.prompts.set_mouse_motion_threshold(12)", ConfiguredClosed);
        yield return Case.Same(P + "get_joy_axis_threshold", "prompts.get_joy_axis_threshold", w => w.User.Prompts.JoyAxisThreshold, "return w.user.prompts.get_joy_axis_threshold()", Configured);
        yield return Case.Same(P + "get_joy_axis_threshold", "prompts.get_joy_axis_threshold of a closed user", w => w.User.Prompts.JoyAxisThreshold, "return w.user.prompts.get_joy_axis_threshold()", ConfiguredClosed);
        yield return Case.Same(P + "set_joy_axis_threshold", "prompts.set_joy_axis_threshold",
            w => Ok(() => w.User.Prompts.JoyAxisThreshold = 0.6f), "return w.user.prompts.set_joy_axis_threshold(0.6)", Configured, w => w.User.Prompts.JoyAxisThreshold);
        yield return Case.Same(P + "set_joy_axis_threshold", "prompts.set_joy_axis_threshold NaN",
            w => Ok(() => w.User.Prompts.JoyAxisThreshold = float.NaN), "return w.user.prompts.set_joy_axis_threshold(NAN)", Configured, w => w.User.Prompts.JoyAxisThreshold);
        yield return Case.Same(P + "set_joy_axis_threshold", "prompts.set_joy_axis_threshold on a closed user",
            w => Ok(() => w.User.Prompts.JoyAxisThreshold = 0.6f), "return w.user.prompts.set_joy_axis_threshold(0.6)", ConfiguredClosed);

        // refresh: Changed at the end of the next tick
        yield return Case.Same(P + "refresh", "prompts.refresh", w => Ok(() => w.User.Prompts.Refresh()), "return w.user.prompts.refresh()", Configured, version);
        yield return Case.Same(P + "refresh", "prompts.refresh on a closed user", w => Ok(() => w.User.Prompts.Refresh()), "return w.user.prompts.refresh()", ConfiguredClosed);
        yield return Case.Same(P + "get_version", "prompts.get_version after a refresh", w => w.User.Prompts.Version, "return w.user.prompts.get_version()",
            w => { Configured(w); w.User.Prompts.Refresh(); w.Tick(); });
    }

    // ------------------------------------------------------------------
    //  Control schemes
    // ------------------------------------------------------------------

    [CaseSet]
    private static IEnumerable<BehaviorCase> FeatureControlSchemes()
    {
        const string C = "InputUserControlSchemes.";
        static InputControlScheme S(ParityWorld w, string name) => Obj<InputControlScheme>(w, name);
        Func<ParityWorld, object> state = w => new object[] { w.User.ControlSchemes.Active, w.User.ControlSchemes.IsLocked, w.User.ControlSchemes.AutoSwitch };
        Func<ParityWorld, object> afterKeys = w => { w.Press(w.User, Key.Space, true); return state(w); };

        yield return Case.Same(C + "get_user", "control_schemes.get_user", w => w.User.ControlSchemes.User, "return w.user.control_schemes.get_user()", Configured);
        foreach (var (arrange, on) in new (Action<ParityWorld>, string)[] { (UsedKeys, "the keyboard"), (UsedPad, "the pad"), (ConfiguredClosed, "a closed user") })
        {
            yield return Case.Same(C + "get_available", $"control_schemes.get_available, {on}", w => w.User.ControlSchemes.Available, "return w.user.control_schemes.get_available()", arrange);
            yield return Case.Same(C + "get_active", $"control_schemes.get_active, {on}", w => w.User.ControlSchemes.Active, "return w.user.control_schemes.get_active()", arrange);
            yield return Case.Same(C + "get_auto_switch", $"control_schemes.get_auto_switch, {on}", w => w.User.ControlSchemes.AutoSwitch, "return w.user.control_schemes.get_auto_switch()", arrange);
            yield return Case.Same(C + "is_locked", $"control_schemes.is_locked, {on}", w => w.User.ControlSchemes.IsLocked, "return w.user.control_schemes.is_locked()", arrange);
            yield return Case.Same(C + "is_binding_active", $"control_schemes.is_binding_active of jump's key, {on}",
                w => w.User.ControlSchemes.IsBindingActive(w.Game, Obj<ActionBinding>(w, "jump_key")), "return w.user.control_schemes.is_binding_active(\"game\", w.jump_key)", arrange);
            yield return Case.Same(C + "is_binding_active", $"control_schemes.is_binding_active of jump's pad button, {on}",
                w => w.User.ControlSchemes.IsBindingActive(w.Game, Obj<ActionBinding>(w, "jump_pad")), "return w.user.control_schemes.is_binding_active(w.game, w.jump_pad)", arrange);
            yield return Case.Same(C + "required_devices_available", $"control_schemes.required_devices_available of the pad scheme, {on}",
                w => w.User.ControlSchemes.RequiredDevicesAvailable(S(w, "pad_scheme")), "return w.user.control_schemes.required_devices_available(w.pad_scheme)", arrange);
            yield return Case.Same(C + "required_devices_available", $"control_schemes.required_devices_available of a touch scheme, {on}",
                w => w.User.ControlSchemes.RequiredDevicesAvailable(S(w, "stray_scheme")), "return w.user.control_schemes.required_devices_available(w.stray_scheme)", arrange);
        }
        yield return Case.Same(C + "is_binding_active", "control_schemes.is_binding_active in the alt layout",
            w => w.User.ControlSchemes.IsBindingActive(w.Game, Obj<ActionBinding>(w, "jump_key")), "return w.user.control_schemes.is_binding_active(\"game\", w.jump_key)",
            w => { UsedKeys(w); w.User.Layouts.Set("alt"); w.User.ControlSchemes.Active = null; });
        yield return Case.Same(C + "is_binding_active", "control_schemes.is_binding_active without a binding",
            w => w.User.ControlSchemes.IsBindingActive(w.Game, null), "return w.user.control_schemes.is_binding_active(\"game\", null)", UsedKeys);
        yield return Case.Same(C + "is_binding_active", "control_schemes.is_binding_active in an unknown context",
            w => w.User.ControlSchemes.IsBindingActive(w.User.FindContext("no_such_context"), Obj<ActionBinding>(w, "jump_key")),
            "return w.user.control_schemes.is_binding_active(\"no_such_context\", w.jump_key)", UsedKeys);
        yield return Case.Same(C + "required_devices_available", "control_schemes.required_devices_available without a scheme",
            w => w.User.ControlSchemes.RequiredDevicesAvailable(null), "return w.user.control_schemes.required_devices_available(null)", UsedKeys);

        // switching
        yield return Case.Same(C + "set_active", "control_schemes.set_active the pad scheme",
            w => Ok(() => w.User.ControlSchemes.Active = S(w, "pad_scheme")), "return w.user.control_schemes.set_active(w.pad_scheme)", UsedKeys, afterKeys);
        yield return Case.Same(C + "set_active", "control_schemes.set_active the active one",
            w => Ok(() => w.User.ControlSchemes.Active = w.User.ControlSchemes.Active), "return w.user.control_schemes.set_active(w.user.control_schemes.get_active())", UsedKeys, state);
        yield return Case.Same(C + "set_active", "control_schemes.set_active none",
            w => Ok(() => w.User.ControlSchemes.Active = null), "return w.user.control_schemes.set_active(null)", UsedKeys, state);
        yield return Case.Same(C + "set_active", "control_schemes.set_active a scheme the configuration does not have",
            w => Ok(() => w.User.ControlSchemes.Active = S(w, "stray_scheme")), "return w.user.control_schemes.set_active(w.stray_scheme)", UsedKeys, state);
        yield return Case.Same(C + "set_active", "control_schemes.set_active on a closed user",
            w => Ok(() => w.User.ControlSchemes.Active = S(w, "pad_scheme")), "return w.user.control_schemes.set_active(w.pad_scheme)", ConfiguredClosed);
        yield return Case.Same(C + "set_auto_switch", "control_schemes.set_auto_switch off",
            w => Ok(() => w.User.ControlSchemes.AutoSwitch = false), "return w.user.control_schemes.set_auto_switch(false)", UsedPad, afterKeys);
        yield return Case.Same(C + "set_auto_switch", "control_schemes.set_auto_switch on a closed user",
            w => Ok(() => w.User.ControlSchemes.AutoSwitch = false), "return w.user.control_schemes.set_auto_switch(false)", ConfiguredClosed);
        yield return Case.Same(C + "lock", "control_schemes.lock the pad scheme",
            w => Ok(() => w.User.ControlSchemes.Lock(S(w, "pad_scheme"))), "return w.user.control_schemes.lock(w.pad_scheme)", UsedKeys, afterKeys);
        yield return Case.Same(C + "lock", "control_schemes.lock none",
            w => Ok(() => w.User.ControlSchemes.Lock(null)), "return w.user.control_schemes.lock(null)", UsedKeys, afterKeys);
        yield return Case.Same(C + "lock", "control_schemes.lock on a closed user",
            w => Ok(() => w.User.ControlSchemes.Lock(S(w, "pad_scheme"))), "return w.user.control_schemes.lock(w.pad_scheme)", ConfiguredClosed);
        yield return Case.Same(C + "unlock", "control_schemes.unlock follows the device used last",
            w => Ok(() => w.User.ControlSchemes.Unlock()), "return w.user.control_schemes.unlock()",
            w => { UsedKeys(w); w.User.ControlSchemes.Lock(S(w, "pad_scheme")); }, state);
        yield return Case.Same(C + "unlock", "control_schemes.unlock when not locked",
            w => Ok(() => w.User.ControlSchemes.Unlock()), "return w.user.control_schemes.unlock()", UsedPad, state);
        yield return Case.Same(C + "unlock", "control_schemes.unlock on a closed user",
            w => Ok(() => w.User.ControlSchemes.Unlock()), "return w.user.control_schemes.unlock()", ConfiguredClosed);
        yield return Case.Same(C + "get_active", "control_schemes.get_active after the pad was used",
            w => w.User.ControlSchemes.Active, "return w.user.control_schemes.get_active()", w => { UsedKeys(w); w.User.Feed(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.X, Pressed = true }); w.Tick(); });
    }

    // ------------------------------------------------------------------
    //  Settings
    // ------------------------------------------------------------------

    [CaseSet]
    private static IEnumerable<BehaviorCase> FeatureSettings()
    {
        const string S = "InputUserSettings.";
        static void Set(ParityWorld w)
        {
            Configured(w);
            w.User.Settings.SetValue("sensitivity", 1.75);
            w.User.Settings.SetFlag("invert_y", true);
            w.User.Settings.SetValue("half", 0.5);
        }
        Func<ParityWorld, object> stored = w => new object[]
        {
            w.User.Settings.GetValue("sensitivity", -1), w.User.Settings.GetFlag("invert_y", false), w.User.Settings.GetValue("look", -1),
            w.User.Settings.GetValue("new", -1), w.User.Settings.GetValue("deadzone", -1),
        };

        yield return Case.Same(S + "get_user", "settings.get_user", w => w.User.Settings.User, "return w.user.settings.get_user()", Configured);
        foreach (var (arrange, on) in new (Action<ParityWorld>, string)[] { (Set, "set"), (ConfiguredClosed, "a closed user") })
        {
            yield return Case.Same(S + "get_value", $"settings.get_value of a profile setting, {on}", w => w.User.Settings.GetValue("sensitivity", -1), "return w.user.settings.get_value(\"sensitivity\", -1)", arrange);
            yield return Case.Same(S + "get_value", $"settings.get_value of a flag, {on}", w => w.User.Settings.GetValue("invert_y", -1), "return w.user.settings.get_value(\"invert_y\", -1)", arrange);
            yield return Case.Same(S + "get_value", $"settings.get_value of the scheme's default, {on}", w => w.User.Settings.GetValue("look", -1), "return w.user.settings.get_value(\"look\", -1)", arrange);
            yield return Case.Same(S + "get_value", $"settings.get_value of the configuration's default, {on}", w => w.User.Settings.GetValue("deadzone", -1), "return w.user.settings.get_value(\"deadzone\", -1)", arrange);
            yield return Case.Same(S + "get_value", $"settings.get_value of an unknown name, {on}", w => w.User.Settings.GetValue("no_such_setting", 4.5), "return w.user.settings.get_value(\"no_such_setting\", 4.5)", arrange);
            yield return Case.Same(S + "get_value", $"settings.get_value of an empty name, {on}", w => w.User.Settings.GetValue("", 4.5), "return w.user.settings.get_value(\"\", 4.5)", arrange);
            yield return Case.Same(S + "get_flag", $"settings.get_flag of a flag, {on}", w => w.User.Settings.GetFlag("invert_y", false), "return w.user.settings.get_flag(\"invert_y\", false)", arrange);
            yield return Case.Same(S + "get_flag", $"settings.get_flag of a value of one half, {on}", w => w.User.Settings.GetFlag("half", false), "return w.user.settings.get_flag(\"half\", false)", arrange);
            yield return Case.Same(S + "get_flag", $"settings.get_flag of an unknown name, {on}", w => w.User.Settings.GetFlag("no_such_setting", true), "return w.user.settings.get_flag(\"no_such_setting\", true)", arrange);
            yield return Case.Same(S + "get_flag", $"settings.get_flag of an empty name, {on}", w => w.User.Settings.GetFlag("", true), "return w.user.settings.get_flag(\"\", true)", arrange);
        }
        yield return Case.Same(S + "set_value", "settings.set_value a float", w => Ok(() => w.User.Settings.SetValue("new", 0.125)), "return w.user.settings.set_value(\"new\", 0.125)", Set, stored);
        yield return Case.Same(S + "set_value", "settings.set_value an int", w => Ok(() => w.User.Settings.SetValue("new", 3)), "return w.user.settings.set_value(\"new\", 3)", Set, stored);
        yield return Case.Same(S + "set_value", "settings.set_value a bool", w => Ok(() => w.User.Settings.SetValue("new", 1)), "return w.user.settings.set_value(\"new\", true)", Set, stored);
        yield return Case.Same(S + "set_value", "settings.set_value over the scheme's default", w => Ok(() => w.User.Settings.SetValue("look", 9)), "return w.user.settings.set_value(\"look\", 9.0)", Set, stored);
        yield return Case.Same(S + "set_value", "settings.set_value an empty name", w => Ok(() => w.User.Settings.SetValue("", 1)), "return w.user.settings.set_value(\"\", 1.0)", Set, stored);
        yield return Case.Same(S + "set_value", "settings.set_value NaN", w => Ok(() => w.User.Settings.SetValue("new", double.NaN)), "return w.user.settings.set_value(\"new\", NAN)", Set, stored);
        yield return Case.Same(S + "set_value", "settings.set_value infinity", w => Ok(() => w.User.Settings.SetValue("new", double.NegativeInfinity)), "return w.user.settings.set_value(\"new\", -INF)", Set, stored);
        yield return Case.Same(S + "set_value", "settings.set_value on a closed user", w => Ok(() => w.User.Settings.SetValue("new", 1)), "return w.user.settings.set_value(\"new\", 1.0)", ConfiguredClosed, stored);
        yield return Case.Same(S + "set_flag", "settings.set_flag", w => Ok(() => w.User.Settings.SetFlag("new", true)), "return w.user.settings.set_flag(\"new\", true)", Set, stored);
        yield return Case.Same(S + "set_flag", "settings.set_flag off", w => Ok(() => w.User.Settings.SetFlag("invert_y", false)), "return w.user.settings.set_flag(\"invert_y\", false)", Set, stored);
        yield return Case.Same(S + "set_flag", "settings.set_flag an empty name", w => Ok(() => w.User.Settings.SetFlag("", true)), "return w.user.settings.set_flag(\"\", true)", Set, stored);
        yield return Case.Same(S + "set_flag", "settings.set_flag on a closed user", w => Ok(() => w.User.Settings.SetFlag("new", true)), "return w.user.settings.set_flag(\"new\", true)", ConfiguredClosed, stored);
        yield return Case.Same(S + "remove", "settings.remove a setting", w => w.User.Settings.Remove("sensitivity"), "return w.user.settings.remove(\"sensitivity\")", Set, stored);
        yield return Case.Same(S + "remove", "settings.remove back to the scheme's default", w => w.User.Settings.Remove("look"), "return w.user.settings.remove(\"look\")",
            w => { Set(w); w.User.Settings.SetValue("look", 9); }, stored);
        yield return Case.Same(S + "remove", "settings.remove an unknown name", w => w.User.Settings.Remove("no_such_setting"), "return w.user.settings.remove(\"no_such_setting\")", Set, stored);
        yield return Case.Same(S + "remove", "settings.remove a default it does not store", w => w.User.Settings.Remove("deadzone"), "return w.user.settings.remove(\"deadzone\")", Set, stored);
        yield return Case.Same(S + "remove", "settings.remove an empty name", w => w.User.Settings.Remove(""), "return w.user.settings.remove(\"\")", Set, stored);
        yield return Case.Same(S + "remove", "settings.remove on a closed user", w => w.User.Settings.Remove("sensitivity"), "return w.user.settings.remove(\"sensitivity\")", ConfiguredClosed, stored);

        // hold-to-toggle
        Func<ParityWorld, object> toggles = w => new object[] { w.User.Settings.IsHoldToToggle(w.Jump), w.User.Settings.GetFlag("toggle:jump") };
        yield return Case.Same(S + "set_hold_to_toggle", "settings.set_hold_to_toggle by name", w => Ok(() => w.User.Settings.SetHoldToToggle(w.Jump, true)), "return w.user.settings.set_hold_to_toggle(\"jump\", true)", Set, toggles);
        yield return Case.Same(S + "set_hold_to_toggle", "settings.set_hold_to_toggle off", w => Ok(() => w.User.Settings.SetHoldToToggle(w.Jump, false)), "return w.user.settings.set_hold_to_toggle(w.jump, false)",
            w => { Set(w); w.User.Settings.SetHoldToToggle(w.Jump, true); }, toggles);
        yield return Case.Same(S + "set_hold_to_toggle", "settings.set_hold_to_toggle an unknown action",
            w => Ok(() => w.User.Settings.SetHoldToToggle(w.User.FindAction("no_such_action"), true)), "return w.user.settings.set_hold_to_toggle(\"no_such_action\", true)", Set, toggles);
        yield return Case.Same(S + "set_hold_to_toggle", "settings.set_hold_to_toggle on a closed user",
            w => Ok(() => w.User.Settings.SetHoldToToggle(w.Jump, true)), "return w.user.settings.set_hold_to_toggle(w.jump, true)", ConfiguredClosed);
        yield return Case.Same(S + "is_hold_to_toggle", "settings.is_hold_to_toggle", w => w.User.Settings.IsHoldToToggle(w.Jump), "return w.user.settings.is_hold_to_toggle(\"jump\")",
            w => { Set(w); w.User.Settings.SetHoldToToggle(w.Jump, true); });
        yield return Case.Same(S + "is_hold_to_toggle", "settings.is_hold_to_toggle an unknown action",
            w => w.User.Settings.IsHoldToToggle(w.User.FindAction("no_such_action")), "return w.user.settings.is_hold_to_toggle(\"no_such_action\")", Set);
        yield return Case.Same(S + "is_hold_to_toggle", "settings.is_hold_to_toggle of a closed user", w => w.User.Settings.IsHoldToToggle(w.Jump), "return w.user.settings.is_hold_to_toggle(w.jump)",
            w => { Set(w); w.User.Settings.SetHoldToToggle(w.Jump, true); w.User.Close(); });
    }

    // ------------------------------------------------------------------
    //  Layouts
    // ------------------------------------------------------------------

    [CaseSet]
    private static IEnumerable<BehaviorCase> FeatureLayouts()
    {
        const string L = "InputUserLayouts.";
        static ActionBinding Key(ParityWorld w) => Obj<ActionBinding>(w, "jump_key");
        static void Alt(ParityWorld w) { Configured(w); w.User.Layouts.Set("alt"); }
        static void Child(ParityWorld w) { Configured(w); w.User.Layouts.Set("child"); }
        static void Rebound(ParityWorld w) { Alt(w); w.User.Profiles.Current.SetOverride("jump_alt", InputSource.ForKey(Godot.Key.K)); w.Tick(); }
        Func<ParityWorld, object> layout = w => { w.Tick(); return new object[] { w.User.Layouts.Id, w.User.Layouts.Layout, w.User.Prompts.Text(w.Jump, InputDeviceKind.KeyboardMouse) }; };

        yield return Case.Same(L + "get_user", "layouts.get_user", w => w.User.Layouts.User, "return w.user.layouts.get_user()", Configured);
        foreach (var (arrange, on) in new (Action<ParityWorld>, string)[] { (Configured, "the base"), (Alt, "alt"), (Child, "child"), (Rebound, "alt, rebound"), (ConfiguredClosed, "a closed user") })
        {
            yield return Case.Same(L + "get_layout", $"layouts.get_layout, {on}", w => w.User.Layouts.Layout, "return w.user.layouts.get_layout()", arrange);
            yield return Case.Same(L + "get_id", $"layouts.get_id, {on}", w => w.User.Layouts.Id, "return w.user.layouts.get_id()", arrange);
            yield return Case.Same(L + "get_available", $"layouts.get_available, {on}", w => w.User.Layouts.Available, "return w.user.layouts.get_available()", arrange);
            yield return Case.Same(L + "resolve", $"layouts.resolve by context name, {on}",
                w => BindingData(w.User.Layouts.Resolve(w.Game, Key(w))), "return w.user.layouts.resolve(\"game\", w.jump_key)", arrange);
            yield return Case.Same(L + "resolve", $"layouts.resolve by context, {on}",
                w => BindingData(w.User.Layouts.Resolve(w.Game, Key(w))), "return w.user.layouts.resolve(w.game, w.jump_key)", arrange);
            yield return Case.Same(L + "get_bindings", $"layouts.get_bindings, {on}", w => w.User.Layouts.GetBindings(w.Game), "return w.user.layouts.get_bindings(\"game\")", arrange);
            yield return Case.Same(L + "resolve_action", $"layouts.resolve_action, {on}",
                w => ActionData(w.User.Layouts.ResolveAction(w.Jump)), "return w.user.layouts.resolve_action(\"jump\")", arrange);
        }
        // a binding a context does not have, the other context
        yield return Case.Same(L + "resolve", "layouts.resolve in another context",
            w => BindingData(w.User.Layouts.Resolve(w.Menu, Key(w))), "return w.user.layouts.resolve(\"menu\", w.jump_key)", Alt);
        yield return Case.Same(L + "get_bindings", "layouts.get_bindings of the menu", w => w.User.Layouts.GetBindings(w.Menu), "return w.user.layouts.get_bindings(w.menu)", Alt);
        // refusals: no binding, an unknown context or action
        yield return Case.Same(L + "resolve", "layouts.resolve without a binding", w => w.User.Layouts.Resolve(w.Game, null), "return w.user.layouts.resolve(\"game\", null)", Alt);
        yield return Case.Same(L + "resolve", "layouts.resolve in an unknown context",
            w => w.User.Layouts.Resolve(w.User.FindContext("no_such_context"), Key(w)), "return w.user.layouts.resolve(\"no_such_context\", w.jump_key)", Alt);
        yield return Case.Same(L + "resolve", "layouts.resolve of a closed user", w => BindingData(w.User.Layouts.Resolve(w.Game, Key(w))), "return w.user.layouts.resolve(\"game\", w.jump_key)", ConfiguredClosed);
        yield return Case.Same(L + "get_bindings", "layouts.get_bindings of an unknown context",
            w => w.User.Layouts.GetBindings(w.User.FindContext("no_such_context")), "return w.user.layouts.get_bindings(\"no_such_context\")", Alt);
        yield return Case.Same(L + "resolve_action", "layouts.resolve_action of an unknown action",
            w => w.User.Layouts.ResolveAction(w.User.FindAction("no_such_action")), "return w.user.layouts.resolve_action(\"no_such_action\")", Alt);

        // set_layout, use_base
        yield return Case.Same(L + "set_layout", "layouts.set_layout by id", w => w.User.Layouts.TrySet("alt"), "return w.user.layouts.set_layout(\"alt\")", Configured, layout);
        yield return Case.Same(L + "set_layout", "layouts.set_layout by display name", w => w.User.Layouts.TrySet("Alternative"), "return w.user.layouts.set_layout(\"Alternative\")", Configured, layout);
        yield return Case.Same(L + "set_layout", "layouts.set_layout by resource", w => Ok(() => w.User.Layouts.Set(Obj<InputBindingLayout>(w, "child"))), "return w.user.layouts.set_layout(w.child)", Alt, layout);
        yield return Case.Same(L + "set_layout", "layouts.set_layout the one in use", w => w.User.Layouts.TrySet("alt"), "return w.user.layouts.set_layout(\"alt\")", Alt, layout);
        yield return Case.Same(L + "set_layout", "layouts.set_layout empty", w => w.User.Layouts.TrySet(""), "return w.user.layouts.set_layout(\"\")", Alt, layout);
        yield return Case.Same(L + "set_layout", "layouts.set_layout null", w => Ok(() => w.User.Layouts.Set((InputBindingLayout)null)), "return w.user.layouts.set_layout(null)", Alt, layout);
        yield return Case.Same(L + "set_layout", "layouts.set_layout an unknown id", w => Ok(() => w.User.Layouts.Set("no_such_layout")), "return w.user.layouts.set_layout(\"no_such_layout\")", Alt, layout);
        yield return Case.Same(L + "set_layout", "layouts.set_layout a layout the configuration does not have",
            w => Ok(() => w.User.Layouts.Set(Obj<InputBindingLayout>(w, "stray_layout"))), "return w.user.layouts.set_layout(w.stray_layout)", Alt, layout);
        yield return Case.Same(L + "set_layout", "layouts.set_layout of a number", w => Refused("a number"), "return w.user.layouts.set_layout(3)", Alt, layout);
        yield return Case.Same(L + "set_layout", "layouts.set_layout of another resource", w => Refused("a context"), "return w.user.layouts.set_layout(w.game)", Alt, layout);
        yield return Case.Same(L + "set_layout", "layouts.set_layout on a closed user", w => Ok(() => w.User.Layouts.Set("alt")), "return w.user.layouts.set_layout(\"alt\")", ConfiguredClosed);
        yield return Case.Same(L + "use_base", "layouts.use_base", w => Ok(() => w.User.Layouts.UseBase()), "return w.user.layouts.use_base()", Alt, layout);
        yield return Case.Same(L + "use_base", "layouts.use_base on the base", w => Ok(() => w.User.Layouts.UseBase()), "return w.user.layouts.use_base()", Configured, layout);
        yield return Case.Same(L + "use_base", "layouts.use_base on a closed user", w => Ok(() => w.User.Layouts.UseBase()), "return w.user.layouts.use_base()", ConfiguredClosed);
    }

    // ------------------------------------------------------------------
    //  View
    // ------------------------------------------------------------------

    [CaseSet]
    private static IEnumerable<BehaviorCase> FeatureView()
    {
        const string V = "InputUserView.";
        static void Viewed(ParityWorld w)
        {
            w.Add("camera", w.Own(new Camera3D { Name = "Cam", Fov = 55 }));
            w.Add("viewport", w.Own(new SubViewport { Name = "Port", Size = new Vector2I(320, 200) }));
        }
        static void Overridden(ParityWorld w)
        {
            Viewed(w);
            var v = w.User.View;
            v.Camera = Obj<Camera3D>(w, "camera");
            v.BasisOverride = new Basis(Vector3.Up, 0.5f);
            v.FovOverride = 80f;
            v.ScreenDpiOverride = 220f;
            v.PointerViewport = Obj<SubViewport>(w, "viewport");
            v.ViewportSizeOverride = new Vector2(640, 360);
            v.CanvasTransformOverride = new Transform2D(0.25f, new Vector2(10, 20));
        }
        static void OverriddenClosed(ParityWorld w) { Overridden(w); w.User.Close(); }
        Func<ParityWorld, object> all = w =>
        {
            var v = w.User.View;
            return new object[] { v.Camera, v.BasisOverride, v.FovOverride, v.ScreenDpiOverride, v.PointerViewport, v.ViewportSizeOverride, v.CanvasTransformOverride,
                                  v.ResolveCamera(), v.ResolveBasis(), v.ResolveFov(), v.ResolveViewportSize(), v.ResolveCanvasTransform() };
        };

        yield return Case.Same(V + "get_user", "view.get_user", w => w.User.View.User, "return w.user.view.get_user()", Viewed);
        foreach (var (arrange, on) in new (Action<ParityWorld>, string)[] { (Viewed, "unset"), (Overridden, "overridden"), (OverriddenClosed, "a closed user") })
        {
            yield return Case.Same(V + "get_camera", $"view.get_camera, {on}", w => w.User.View.Camera, "return w.user.view.get_camera()", arrange);
            yield return Case.Same(V + "get_basis_override", $"view.get_basis_override, {on}", w => w.User.View.BasisOverride, "return w.user.view.get_basis_override()", arrange);
            yield return Case.Same(V + "get_fov_override", $"view.get_fov_override, {on}", w => w.User.View.FovOverride, "return w.user.view.get_fov_override()", arrange);
            yield return Case.Same(V + "get_screen_dpi_override", $"view.get_screen_dpi_override, {on}", w => w.User.View.ScreenDpiOverride, "return w.user.view.get_screen_dpi_override()", arrange);
            yield return Case.Same(V + "get_pointer_viewport", $"view.get_pointer_viewport, {on}", w => w.User.View.PointerViewport, "return w.user.view.get_pointer_viewport()", arrange);
            yield return Case.Same(V + "get_viewport_size_override", $"view.get_viewport_size_override, {on}", w => w.User.View.ViewportSizeOverride, "return w.user.view.get_viewport_size_override()", arrange);
            yield return Case.Same(V + "get_canvas_transform_override", $"view.get_canvas_transform_override, {on}", w => w.User.View.CanvasTransformOverride, "return w.user.view.get_canvas_transform_override()", arrange);
            yield return Case.Same(V + "resolve_camera", $"view.resolve_camera, {on}", w => w.User.View.ResolveCamera(), "return w.user.view.resolve_camera()", arrange);
            yield return Case.Same(V + "resolve_basis", $"view.resolve_basis, {on}", w => w.User.View.ResolveBasis(), "return w.user.view.resolve_basis()", arrange);
            yield return Case.Same(V + "resolve_fov", $"view.resolve_fov, {on}", w => w.User.View.ResolveFov(), "return w.user.view.resolve_fov()", arrange);
            yield return Case.Same(V + "resolve_viewport_size", $"view.resolve_viewport_size, {on}", w => w.User.View.ResolveViewportSize(), "return w.user.view.resolve_viewport_size()", arrange);
            yield return Case.Same(V + "resolve_canvas_transform", $"view.resolve_canvas_transform, {on}", w => w.User.View.ResolveCanvasTransform(), "return w.user.view.resolve_canvas_transform()", arrange);
        }
        yield return Case.Same(V + "resolve_fov", "view.resolve_fov of the camera", w => w.User.View.ResolveFov(), "return w.user.view.resolve_fov()",
            w => { Viewed(w); w.User.View.Camera = Obj<Camera3D>(w, "camera"); });

        // each setter: a value, null (clears), the wrong type, and a closed user
        yield return Case.Same(V + "set_camera", "view.set_camera", w => Ok(() => w.User.View.Camera = Obj<Camera3D>(w, "camera")), "return w.user.view.set_camera(w.camera)", Viewed, all);
        yield return Case.Same(V + "set_camera", "view.set_camera null", w => Ok(() => w.User.View.Camera = null), "return w.user.view.set_camera(null)", Overridden, all);
        yield return Case.Same(V + "set_camera", "view.set_camera on a closed user", w => Ok(() => w.User.View.Camera = Obj<Camera3D>(w, "camera")), "return w.user.view.set_camera(w.camera)", OverriddenClosed, all);
        yield return Case.Same(V + "set_pointer_viewport", "view.set_pointer_viewport", w => Ok(() => w.User.View.PointerViewport = Obj<SubViewport>(w, "viewport")), "return w.user.view.set_pointer_viewport(w.viewport)", Viewed, all);
        yield return Case.Same(V + "set_pointer_viewport", "view.set_pointer_viewport null", w => Ok(() => w.User.View.PointerViewport = null), "return w.user.view.set_pointer_viewport(null)", Overridden, all);
        yield return Case.Same(V + "set_pointer_viewport", "view.set_pointer_viewport on a closed user", w => Ok(() => w.User.View.PointerViewport = null), "return w.user.view.set_pointer_viewport(null)", OverriddenClosed, all);
        yield return Case.Same(V + "set_basis_override", "view.set_basis_override", w => Ok(() => w.User.View.BasisOverride = new Basis(Vector3.Right, 1f)),
            "return w.user.view.set_basis_override(Basis(Vector3.RIGHT, 1.0))", Viewed, all);
        yield return Case.Same(V + "set_basis_override", "view.set_basis_override null", w => Ok(() => w.User.View.BasisOverride = null), "return w.user.view.set_basis_override(null)", Overridden, all);
        yield return Case.Same(V + "set_basis_override", "view.set_basis_override of a Vector3", w => Refused("a Vector3"), "return w.user.view.set_basis_override(Vector3.UP)", Overridden, all);
        yield return Case.Same(V + "set_basis_override", "view.set_basis_override on a closed user", w => Ok(() => w.User.View.BasisOverride = null), "return w.user.view.set_basis_override(null)", OverriddenClosed, all);
        yield return Case.Same(V + "set_fov_override", "view.set_fov_override", w => Ok(() => w.User.View.FovOverride = 62.5f), "return w.user.view.set_fov_override(62.5)", Viewed, all);
        yield return Case.Same(V + "set_fov_override", "view.set_fov_override an int", w => Ok(() => w.User.View.FovOverride = 70f), "return w.user.view.set_fov_override(70)", Viewed, all);
        yield return Case.Same(V + "set_fov_override", "view.set_fov_override NaN", w => Ok(() => w.User.View.FovOverride = float.NaN), "return w.user.view.set_fov_override(NAN)", Viewed, all);
        yield return Case.Same(V + "set_fov_override", "view.set_fov_override null", w => Ok(() => w.User.View.FovOverride = null), "return w.user.view.set_fov_override(null)", Overridden, all);
        yield return Case.Same(V + "set_fov_override", "view.set_fov_override of a string", w => Refused("a string"), "return w.user.view.set_fov_override(\"70\")", Overridden, all);
        yield return Case.Same(V + "set_fov_override", "view.set_fov_override on a closed user", w => Ok(() => w.User.View.FovOverride = 70f), "return w.user.view.set_fov_override(70.0)", OverriddenClosed, all);
        yield return Case.Same(V + "set_screen_dpi_override", "view.set_screen_dpi_override", w => Ok(() => w.User.View.ScreenDpiOverride = 96f), "return w.user.view.set_screen_dpi_override(96)", Viewed, all);
        yield return Case.Same(V + "set_screen_dpi_override", "view.set_screen_dpi_override null", w => Ok(() => w.User.View.ScreenDpiOverride = null), "return w.user.view.set_screen_dpi_override(null)", Overridden, all);
        yield return Case.Same(V + "set_screen_dpi_override", "view.set_screen_dpi_override of a bool", w => Refused("a bool"), "return w.user.view.set_screen_dpi_override(true)", Overridden, all);
        yield return Case.Same(V + "set_screen_dpi_override", "view.set_screen_dpi_override on a closed user", w => Ok(() => w.User.View.ScreenDpiOverride = 96f), "return w.user.view.set_screen_dpi_override(96.0)", OverriddenClosed, all);
        yield return Case.Same(V + "set_viewport_size_override", "view.set_viewport_size_override", w => Ok(() => w.User.View.ViewportSizeOverride = new Vector2(1280, 720)),
            "return w.user.view.set_viewport_size_override(Vector2(1280, 720))", Viewed, all);
        yield return Case.Same(V + "set_viewport_size_override", "view.set_viewport_size_override null", w => Ok(() => w.User.View.ViewportSizeOverride = null), "return w.user.view.set_viewport_size_override(null)", Overridden, all);
        yield return Case.Same(V + "set_viewport_size_override", "view.set_viewport_size_override of a Vector2i", w => Refused("a Vector2I"), "return w.user.view.set_viewport_size_override(Vector2i(1280, 720))", Overridden, all);
        yield return Case.Same(V + "set_viewport_size_override", "view.set_viewport_size_override on a closed user", w => Ok(() => w.User.View.ViewportSizeOverride = null), "return w.user.view.set_viewport_size_override(null)", OverriddenClosed, all);
        yield return Case.Same(V + "set_canvas_transform_override", "view.set_canvas_transform_override", w => Ok(() => w.User.View.CanvasTransformOverride = new Transform2D(1f, new Vector2(3, 4))),
            "return w.user.view.set_canvas_transform_override(Transform2D(1.0, Vector2(3, 4)))", Viewed, all);
        yield return Case.Same(V + "set_canvas_transform_override", "view.set_canvas_transform_override null", w => Ok(() => w.User.View.CanvasTransformOverride = null), "return w.user.view.set_canvas_transform_override(null)", Overridden, all);
        yield return Case.Same(V + "set_canvas_transform_override", "view.set_canvas_transform_override of a Transform3D", w => Refused("a Transform3D"), "return w.user.view.set_canvas_transform_override(Transform3D())", Overridden, all);
        yield return Case.Same(V + "set_canvas_transform_override", "view.set_canvas_transform_override on a closed user", w => Ok(() => w.User.View.CanvasTransformOverride = null), "return w.user.view.set_canvas_transform_override(null)", OverriddenClosed, all);
    }

    // ------------------------------------------------------------------
    //  Sensors
    // ------------------------------------------------------------------

    [CaseSet]
    private static IEnumerable<BehaviorCase> FeatureSensors()
    {
        const string S = "InputUserSensors.";
        static void Padded(ParityWorld w) => w.User.SetRoute(InputRoute.ForDevices(w.Pad));
        static void Closed(ParityWorld w) { Padded(w); w.User.Close(); }
        Func<ParityWorld, object> state = w => new object[] { w.User.Sensors.Poll, w.User.Sensors.OrientationGravityRate, w.User.Sensors.GetOrientation(0) };

        yield return Case.Same(S + "get_user", "sensors.get_user", w => w.User.Sensors.User, "return w.user.sensors.get_user()", Padded);
        foreach (var (arrange, on) in new (Action<ParityWorld>, string)[] { (Padded, "open"), (Closed, "a closed user") })
        {
            yield return Case.Same(S + "get_poll", $"sensors.get_poll, {on}", w => w.User.Sensors.Poll, "return w.user.sensors.get_poll()", arrange);
            yield return Case.Same(S + "get_orientation_gravity_rate", $"sensors.get_orientation_gravity_rate, {on}", w => w.User.Sensors.OrientationGravityRate, "return w.user.sensors.get_orientation_gravity_rate()", arrange);
            yield return Case.Same(S + "get_orientation", $"sensors.get_orientation of the user's pad, {on}", w => w.User.Sensors.GetOrientation(0), "return w.user.sensors.get_orientation(0)", arrange);
        }
        yield return Case.Same(S + "get_orientation", "sensors.get_orientation of every pad", w => w.User.Sensors.GetOrientation(-1), "return w.user.sensors.get_orientation(-1)", Padded);
        yield return Case.Same(S + "get_orientation", "sensors.get_orientation of a pad that is not the user's", w => w.User.Sensors.GetOrientation(1), "return w.user.sensors.get_orientation(1)", Padded);
        yield return Case.Same(S + "set_poll", "sensors.set_poll", w => Ok(() => w.User.Sensors.Poll = !w.User.Sensors.Poll), "return w.user.sensors.set_poll(not w.user.sensors.get_poll())", Padded, state);
        yield return Case.Same(S + "set_poll", "sensors.set_poll on a closed user", w => Ok(() => w.User.Sensors.Poll = true), "return w.user.sensors.set_poll(true)", Closed);
        yield return Case.Same(S + "set_orientation_gravity_rate", "sensors.set_orientation_gravity_rate", w => Ok(() => w.User.Sensors.OrientationGravityRate = 0.75f), "return w.user.sensors.set_orientation_gravity_rate(0.75)", Padded, state);
        yield return Case.Same(S + "set_orientation_gravity_rate", "sensors.set_orientation_gravity_rate negative", w => Ok(() => w.User.Sensors.OrientationGravityRate = -1f), "return w.user.sensors.set_orientation_gravity_rate(-1.0)", Padded, state);
        yield return Case.Same(S + "set_orientation_gravity_rate", "sensors.set_orientation_gravity_rate NaN", w => Ok(() => w.User.Sensors.OrientationGravityRate = float.NaN), "return w.user.sensors.set_orientation_gravity_rate(NAN)", Padded, state);
        yield return Case.Same(S + "set_orientation_gravity_rate", "sensors.set_orientation_gravity_rate on a closed user", w => Ok(() => w.User.Sensors.OrientationGravityRate = 0.75f), "return w.user.sensors.set_orientation_gravity_rate(0.75)", Closed);
        yield return Case.Same(S + "reset_orientation", "sensors.reset_orientation of every pad", w => Ok(() => w.User.Sensors.ResetOrientation()), "return w.user.sensors.reset_orientation(-1)", Padded, state);
        yield return Case.Same(S + "reset_orientation", "sensors.reset_orientation of the user's pad", w => Ok(() => w.User.Sensors.ResetOrientation(0)), "return w.user.sensors.reset_orientation(0)", Padded, state);
        yield return Case.Same(S + "reset_orientation", "sensors.reset_orientation of an unknown index", w => Ok(() => w.User.Sensors.ResetOrientation(42)), "return w.user.sensors.reset_orientation(42)", Padded, state);
        yield return Case.Same(S + "reset_orientation", "sensors.reset_orientation on a closed user", w => Ok(() => w.User.Sensors.ResetOrientation(0)), "return w.user.sensors.reset_orientation(0)", Closed);
    }
}
