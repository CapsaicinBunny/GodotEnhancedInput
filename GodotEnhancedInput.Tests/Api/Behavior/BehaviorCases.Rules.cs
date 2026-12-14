using Godot;

namespace GodotEnhancedInput.Tests.Api.Behavior;

// RuleScope through the approved API (owner's Step 4 final decision 1): RuleScope's functions are script-only entry
// points with no C# member of their own, so they are reached the way a game reaches them, through a RuleCondition's
// rule (an Expression run against the scope), never through PR 100's unapproved set_callable. Each row sets rules on
// probe actions, ticks once (or a few times, changing the world between steps), and returns which probes fired.
// Each check carries its expected answer, specified here from the world below (an independent expectation, since no
// C# member returns what the script function returns); the C# side also asks the same rules through the canonical C#
// RuleCondition and checks the world against the expectation with the canonical C# reads, and throws when any of the
// three disagree. The script side must then give the same answers.
public static partial class BehaviorCases
{
    private const int RuleProbes = 8;

    /// <summary>
    /// The rows below: script-specific behavior checked against independently specified expectations (no C# member
    /// returns what a RuleScope function returns), counted apart from exact C#/GDScript agreement by
    /// <see cref="ParityCategoryTests"/>.
    /// </summary>
    internal static readonly HashSet<string> ScriptSpecificRows = new(StringComparer.Ordinal);

    // Kinds' held values (move (0.6, -0.8), throttle 0.25, a pen, a pose, a skeleton, an Enum action "mode" on "run"),
    // Space held since Kinds' first tick, the settings sensitivity 0.75 and precision on, a dash action whose id
    // ("act_dash") differs from its name, held on G, an action "dormant" in a context that is not pushed, and probe
    // actions probe0…probe7 on P, each behind a ConditionTrigger asking its own RuleCondition (rule0…rule7, "false"
    // until a row sets them). P, G and Z are held for four ticks before a row runs: seven ticks of 1/60 s in all.
    private static void RuleWorld(ParityWorld w)
    {
        Kinds(w, held: true);
        w.User.Settings.SetValue("sensitivity", 0.75);
        w.User.Settings.SetFlag("precision", true);
        var dash = Make.Action("dash");
        dash.Id = "act_dash";
        var dormant = Make.Action("dormant");
        var bindings = new List<ActionBinding> { Make.Bind(dash, Key.G) };
        for (int i = 0; i < RuleProbes; i++)
        {
            var rule = new RuleCondition { Rule = "false" };
            var probe = Make.Action("probe" + i);
            bindings.Add(Make.Bind(probe, Key.P, new ConditionTrigger { Condition = rule }));
            w.Add("rule" + i, rule).Add("probe" + i, probe);
        }
        w.User.PushContext(Make.Context("probing", bindings.ToArray()));
        var sleeping = Make.Context("sleeping", Make.Bind(dormant, Key.Z));
        w.Add("dash", dash).Add("dormant", dormant).Add("sleeping", sleeping);
        w.User.Feed(Rig.KeyEvent(Key.P, true));
        w.User.Feed(Rig.KeyEvent(Key.G, true));
        w.User.Feed(Rig.KeyEvent(Key.Z, true));
        for (int i = 0; i < 4; i++) w.Tick();
    }

    /// <summary>One rule, the answer it must give, and (optional) the same fact read through the canonical C# API.</summary>
    private sealed record RuleCheck(string Rule, bool Expected, Func<ParityWorld, bool> Canonical = null);

    private static RuleCheck Check(string rule, bool expected, Func<ParityWorld, bool> canonical = null) => new(rule, expected, canonical);

    private static string GdString(string s) => "\"" + s.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    private static EnhancedInputAction RuleProbe(ParityWorld w, int i) => w.Objects["probe" + i].As<EnhancedInputAction>();
    private static RuleCondition RuleOf(ParityWorld w, int i) => w.Objects["rule" + i].As<RuleCondition>();

    /// <summary>
    /// A row of rule checks over one or more steps: <paramref name="steps"/>[k] are the checks of step k, and
    /// <paramref name="between"/>[k] (C#) and <paramref name="gdBetween"/>[k] (script) change the world before step
    /// k + 1. The answer is, per step, whether each probe fired.
    /// </summary>
    private static BehaviorCase RuleRow(string[] covers, string name, RuleCheck[][] steps,
                                        Action<ParityWorld>[] between = null, string[] gdBetween = null, Action<ParityWorld> arrange = null)
    {
        object CSharp(ParityWorld w)
        {
            var answers = new List<List<bool>>();
            for (int k = 0; k < steps.Length; k++)
            {
                var checks = steps[k];
                if (checks.Length > RuleProbes) throw new InvalidOperationException($"{name}: at most {RuleProbes} rules a step");
                for (int i = 0; i < RuleProbes; i++) RuleOf(w, i).Rule = i < checks.Length ? checks[i].Rule : "false";
                w.Tick();
                var fired = new List<bool>();
                for (int i = 0; i < checks.Length; i++)
                {
                    bool got = w.User.IsTriggered(RuleProbe(w, i));
                    if (got != checks[i].Expected)
                        throw new InvalidOperationException($"{name}, step {k}: the C# RuleCondition {checks[i].Rule} gave {got}, expected {checks[i].Expected}");
                    if (checks[i].Canonical is { } canonical && canonical(w) != checks[i].Expected)
                        throw new InvalidOperationException($"{name}, step {k}: the canonical C# read for {checks[i].Rule} is {!checks[i].Expected}, expected {checks[i].Expected}");
                    fired.Add(got);
                }
                answers.Add(fired);
                if (k < steps.Length - 1) between?[k]?.Invoke(w);
            }
            return answers;
        }

        var gd = new List<string> { "var answers := []" };
        for (int k = 0; k < steps.Length; k++)
        {
            for (int i = 0; i < RuleProbes; i++) gd.Add($"w.rule{i}.Rule = {GdString(i < steps[k].Length ? steps[k][i].Rule : "false")}");
            gd.Add("w.host.tick(1.0 / 60)");
            gd.Add("answers.append([" + string.Join(", ", Enumerable.Range(0, steps[k].Length).Select(i => $"w.user.is_triggered(w.probe{i})")) + "])");
            if (k < steps.Length - 1 && gdBetween?[k] is { } change) gd.Add(change);
        }
        gd.Add("return answers");
        ScriptSpecificRows.Add("rule condition " + name);
        return Case.Many(covers.Select(c => "RuleScope." + c).ToArray(), "rule condition " + name, CSharp, string.Join("\n", gd),
            arrange == null ? RuleWorld : w => { RuleWorld(w); arrange(w); });
    }

    private static BehaviorCase RuleRow(string[] covers, string name, params RuleCheck[] checks) => RuleRow(covers, name, new[] { checks });

    private static bool Near(double a, double b, double tolerance = 1e-4) => Math.Abs(a - b) <= tolerance;

    [CaseSet]
    private static IEnumerable<BehaviorCase> RuleConditionScopes()
    {
        // held: by name and by id; a key that is up; an unknown name; a name built while the rule runs (reads nothing,
        // as the RuleCondition documents); an action of a context that is not pushed.
        yield return RuleRow(new[] { "held" }, "held: by name, by id, up, unknown, built, not pushed",
            Check("held(\"jump\")", true, w => w.User.IsInputDown(w.Jump)),
            Check("held(\"dash\")", true, w => w.User.IsInputDown(w.User.FindAction("dash"))),
            Check("held(\"act_dash\")", true, w => w.User.FindAction("act_dash") == w.User.FindAction("dash")),
            Check("held(\"fire\")", false, w => w.User.IsInputDown(w.Fire)),
            Check($"held(\"{NoAction}\")", false, w => w.User.FindAction(NoAction) != null),
            Check("held(\"ju\" + \"mp\")", false),
            Check("held(\"dormant\")", false, w => w.User.FindAction("dormant") != null),
            Check("not held(\"fire\") and held(\"jump\")", true));

        // triggered: a button and an axis that fire, one that does not, an unknown one.
        yield return RuleRow(new[] { "triggered" }, "triggered: fired, an axis, not fired, unknown",
            Check("triggered(\"jump\")", true, w => w.User.IsTriggered(w.Jump)),
            Check("triggered(\"throttle\")", true, w => w.User.IsTriggered(w.Throttle)),
            Check("triggered(\"fire\")", false, w => w.User.IsTriggered(w.Fire)),
            Check($"triggered(\"{NoAction}\")", false));

        // value: a stick's length (0.6, -0.8 is 1), a trigger's 0.25, a button's 1 and 0, an unknown action's 0.
        yield return RuleRow(new[] { "value" }, "value: a stick's length, an axis, a button, unknown",
            Check("abs(value(\"move\") - 1.0) < 0.0001", true, w => Near(w.User.Read(w.Move).Magnitude, 1)),
            Check("abs(value(\"throttle\") - 0.25) < 0.0001", true, w => Near(w.User.Read(w.Throttle).Magnitude, 0.25)),
            Check("value(\"jump\") == 1.0", true, w => w.User.Read(w.Jump).Magnitude == 1f),
            Check("value(\"fire\") == 0.0", true, w => w.User.Read(w.Fire).Magnitude == 0f),
            Check($"value(\"{NoAction}\") == 0.0", true),
            Check("value(\"move\") > 1.001", false));

        // axis: each component, and the out-of-range components 4 and -1 (0).
        yield return RuleRow(new[] { "axis" }, "axis: components, and out of range",
            Check("abs(axis(\"move\", 0) - 0.6) < 0.0001", true, w => Near(w.User.Read(w.Move).Raw.X, 0.6)),
            Check("abs(axis(\"move\", 1) + 0.8) < 0.0001", true, w => Near(w.User.Read(w.Move).Raw.Y, -0.8)),
            Check("axis(\"move\", 2) == 0.0 and axis(\"move\", 3) == 0.0", true),
            Check("abs(axis(\"lean\", 2) - 0.3) < 0.0001", true, w => Near(w.User.Read(A(w, "lean")).Raw.Z, 0.3)),
            Check("abs(axis(\"tint\", 3) - 0.4) < 0.0001", true, w => Near(w.User.Read(A(w, "tint")).Raw.W, 0.4)),
            Check("axis(\"move\", 4) == 0.0 and axis(\"move\", -1) == 0.0", true),
            Check($"axis(\"{NoAction}\", 0) == 0.0", true));

        // option: an Enum action's option id; "" for an action that is no Enum action and for an unknown one.
        yield return RuleRow(new[] { "option" }, "option: an Enum action, not an Enum action, unknown",
            Check("option(\"mode\") == \"run\"", true, w => w.User.Read<string>(A(w, "mode")) == "run"),
            Check("option(\"mode\") == \"walk\"", false),
            Check("option(\"jump\") == \"\"", true),
            Check($"option(\"{NoAction}\") == \"\"", true));

        // Timing: Space has been held since Kinds' first tick, so jump has been under way and triggered for six steps
        // (0.1 s, within a step) when the seventh asks; fire never was. since_triggered is very large for an action that
        // never fired.
        yield return RuleRow(new[] { "held_for", "triggered_for", "since_triggered" }, "held_for, triggered_for, since_triggered: under way and idle",
            Check("held_for(\"jump\") > 0.08 and held_for(\"jump\") < 0.12", true,
                w => w.User.GetState(w.Jump).ElapsedSeconds is > 0.08 and < 0.14),
            Check("triggered_for(\"jump\") > 0.08 and triggered_for(\"jump\") < 0.12", true,
                w => w.User.GetState(w.Jump).TriggeredSeconds is > 0.08 and < 0.14),
            Check("since_triggered(\"jump\") > 0.08 and since_triggered(\"jump\") < 0.12", true),
            Check("held_for(\"fire\") == 0.0 and triggered_for(\"fire\") == 0.0", true, w => !w.User.IsTriggered(w.Fire)),
            Check("since_triggered(\"fire\") > 1e300", true),
            Check($"held_for(\"{NoAction}\") == 0.0 and triggered_for(\"{NoAction}\") == 0.0 and since_triggered(\"{NoAction}\") > 1e300", true));

        // Changes between steps: Space released after the first step: jump is no longer held or triggered, its times
        // drop to 0, and since_triggered keeps counting from when it last started firing; the time advances one step.
        yield return RuleRow(new[] { "held", "triggered", "held_for", "triggered_for", "since_triggered", "time" }, "a release between two steps",
            new[]
            {
                new[]
                {
                    Check("held(\"jump\")", true), Check("triggered(\"jump\")", true), Check("held_for(\"jump\") > 0.08", true),
                    Check("triggered_for(\"jump\") > 0.08", true), Check("since_triggered(\"jump\") < 0.12", true),
                    Check("time() > 0.11 and time() < 0.125", true),
                },
                new[]
                {
                    Check("held(\"jump\")", false, w => w.User.IsInputDown(w.Jump)), Check("triggered(\"jump\")", false, w => w.User.IsTriggered(w.Jump)),
                    Check("held_for(\"jump\") == 0.0", true), Check("triggered_for(\"jump\") == 0.0", true),
                    Check("since_triggered(\"jump\") > 0.12 and since_triggered(\"jump\") < 0.14", true),
                    Check("time() > 0.13 and time() < 0.14", true),
                },
            },
            new Action<ParityWorld>[] { w => w.User.Feed(Rig.KeyEvent(Key.Space, false)) },
            new[] { "var up := InputEventKey.new()\nup.keycode = KEY_SPACE\nup.physical_keycode = KEY_SPACE\nup.pressed = false\nw.user.feed(up)" });

        // A context pushed between steps: its held action is found and held from the next step; context() follows it.
        yield return RuleRow(new[] { "held", "context" }, "a context pushed between two steps",
            new[]
            {
                new[] { Check("held(\"dormant\")", false), Check("context(\"sleeping\")", false, w => w.User.Contexts.Contains(w.Objects["sleeping"].As<EnhancedInputMappingContext>())) },
                new[] { Check("held(\"dormant\")", true, w => w.User.IsInputDown(A(w, "dormant"))), Check("context(\"sleeping\")", true, w => w.User.Contexts.Contains(w.Objects["sleeping"].As<EnhancedInputMappingContext>())) },
            },
            new Action<ParityWorld>[] { w => w.User.PushContext(w.Objects["sleeping"].As<EnhancedInputMappingContext>()) },
            new[] { "w.user.push_context(w.sleeping)" });

        // has: statuses of the pen (in contact, the eraser end) and the pose (position and rotation tracked); an unknown
        // status, and joint_tracked (asked through joint_tracked, not has), are false.
        yield return RuleRow(new[] { "has" }, "has: a pen's and a pose's statuses, unknown",
            Check("has(\"stylus\", \"eraser\")", true, w => ActionStatusCondition.Holds(w.User.Read(A(w, "stylus")), ActionStatus.Eraser)),
            Check("has(\"stylus\", \"hovering\")", false, w => ActionStatusCondition.Holds(w.User.Read(A(w, "stylus")), ActionStatus.Hovering)),
            Check("has(\"head\", \"position_tracked\")", true, w => ActionStatusCondition.Holds(w.User.Read(A(w, "head")), ActionStatus.PositionTracked)),
            Check("has(\"plane\", \"rotation_tracked\")", false, w => ActionStatusCondition.Holds(w.User.Read(A(w, "plane")), ActionStatus.RotationTracked)),
            Check("has(\"stylus\", \"sparkly\")", false),
            Check("has(\"hand\", \"joint_tracked\")", false),
            Check($"has(\"{NoAction}\", \"eraser\")", false));

        // field and field_axis: a pen's pressure 0.8, a pose's position (0, 1.7, 0): length 1.7, height 1.7; an unknown
        // field, a component out of range and an unknown action give 0.
        yield return RuleRow(new[] { "field", "field_axis" }, "field, field_axis: a pen's pressure, a pose's position, unknown",
            Check("abs(field(\"stylus\", \"pressure\") - 0.8) < 0.0001", true, w => Near(w.User.Read(A(w, "stylus")).GetField(ValueField.Pressure).Length(), 0.8)),
            Check("abs(field(\"head\", \"position\") - 1.7) < 0.0001", true, w => Near(w.User.Read(A(w, "head")).GetField(ValueField.Position).Length(), 1.7)),
            Check("abs(field_axis(\"head\", \"position\", 1) - 1.7) < 0.0001 and field_axis(\"head\", \"position\", 0) == 0.0", true),
            Check("field(\"head\", \"sparkle\") == 0.0", true),
            Check("field_axis(\"head\", \"position\", 4) == 0.0 and field_axis(\"head\", \"position\", -1) == 0.0", true),
            Check($"field(\"{NoAction}\", \"pressure\") == 0.0 and field_axis(\"{NoAction}\", \"position\", 1) == 0.0", true));

        // joint_tracked: the skeleton's wrist is tracked, its index tip is not, an unknown action is not.
        yield return RuleRow(new[] { "joint_tracked" }, "joint_tracked: tracked, untracked, unknown",
            Check("joint_tracked(\"hand\", \"wrist\")", true, w => ActionStatusCondition.Holds(w.User.Read(A(w, "hand")), ActionStatus.JointTracked, "wrist")),
            Check("joint_tracked(\"hand\", \"index_tip\")", false, w => ActionStatusCondition.Holds(w.User.Read(A(w, "hand")), ActionStatus.JointTracked, "index_tip")),
            Check($"joint_tracked(\"{NoAction}\", \"wrist\")", false));

        // setting and flag: sensitivity 0.75, precision on, an unset name 0 and off.
        yield return RuleRow(new[] { "setting", "flag" }, "setting, flag: set and unset",
            Check("setting(\"sensitivity\") == 0.75", true, w => w.User.Settings.GetValue("sensitivity") == 0.75),
            Check("setting(\"nothing\") == 0.0", true),
            Check("flag(\"precision\")", true, w => w.User.Settings.GetFlag("precision")),
            Check("flag(\"nothing\")", false, w => w.User.Settings.GetFlag("nothing")));

        // A setting changed between steps reaches the next step's rule.
        yield return RuleRow(new[] { "setting", "flag" }, "a setting changed between two steps",
            new[]
            {
                new[] { Check("setting(\"sensitivity\") == 0.75", true), Check("flag(\"precision\")", true) },
                new[] { Check("setting(\"sensitivity\") == 0.5", true, w => w.User.Settings.GetValue("sensitivity") == 0.5), Check("flag(\"precision\")", false, w => w.User.Settings.GetFlag("precision")) },
            },
            new Action<ParityWorld>[] { w => { w.User.Settings.SetValue("sensitivity", 0.5); w.User.Settings.SetFlag("precision", false); } },
            new[] { "w.user.settings.set_value(\"sensitivity\", 0.5)\nw.user.settings.set_flag(\"precision\", false)" });

        // device, family, scheme: the keyboard was used last (no controller family), and no control scheme is active.
        yield return RuleRow(new[] { "device", "family", "scheme" }, "device, family, scheme: the keyboard, no scheme",
            Check("device() == \"KeyboardMouse\"", true, w => w.User.Prompts.LastDeviceKind == InputDeviceKind.KeyboardMouse),
            Check("family() == \"Unknown\"", true, w => (w.User.Prompts.CurrentDevice?.Family ?? ControllerFamily.Unknown) == ControllerFamily.Unknown),
            Check("scheme() == \"\"", true, w => w.User.ControlSchemes.Active == null));

        // context: by name; a context of the other user is not this user's; an unknown one.
        yield return RuleRow(new[] { "context" }, "context: active, the other user's, unknown",
            new[]
            {
                new[]
                {
                    Check("context(\"game\")", true, w => w.User.Contexts.Contains(w.Game)),
                    Check("context(\"kinds\")", true),
                    Check("context(\"menu\")", false, w => w.User.Contexts.Contains(w.Menu)),
                    Check("context(\"nowhere\")", false),
                },
            },
            arrange: w => w.Other.PushContext(w.Menu));

        // context: a context the user knows (its loaded configuration has it) but has not activated is not active.
        // FindContext finds such a context, so the rule must still ask whether it is active.
        yield return RuleRow(new[] { "context" }, "context: known from the configuration but not active",
            new[]
            {
                new[]
                {
                    Check("context(\"stored\")", false, w => w.User.FindContext("stored") is { } found && w.User.Contexts.Contains(found)),
                    Check("context(\"probing\")", true),
                    Check("held(\"jump\")", true),
                },
            },
            arrange: w =>
            {
                // Every context the user holds stays (a configuration that lacks one removes it), and "stored" is only known.
                var config = new EnhancedInputConfig();
                foreach (var context in w.User.Contexts) config.Contexts.Add(context);
                config.Contexts.Add(Make.Context("stored", Make.Bind(Make.Action("kept"), Key.K)));
                w.User.LoadConfiguration(config, activateStartupContexts: false);
                if (w.User.FindContext("stored") == null) throw new InvalidOperationException("the configuration's context is not known");
            });

        // Isolation: the other user holding a key does not make this user's action held or triggered.
        yield return RuleRow(new[] { "held", "triggered" }, "another user's input is not this user's",
            new[] { new[] { Check("held(\"fire\")", false, w => w.User.IsInputDown(w.Fire)), Check("triggered(\"fire\")", false), Check("held(\"jump\")", true) } },
            arrange: w => w.Other.Feed(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true }));

        // user and time: the user the rule is asked about (its name), and the input time (seven steps of 1/60 s).
        yield return RuleRow(new[] { "user", "time" }, "user, time: the user asked about, the input time",
            Check("user() != null", true),
            Check("user().get_name() == \"p1\"", true, w => w.User.Name == "p1"),
            Check("user().get_name() == \"p2\"", false),
            Check("time() > 0.11 and time() < 0.125", true));
    }
}
