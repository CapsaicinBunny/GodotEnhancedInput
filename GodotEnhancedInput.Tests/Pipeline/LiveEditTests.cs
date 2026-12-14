using System.Globalization;
using System.Text;
using FluentAssertions;
using Godot;
using Godot.Collections;
using Xunit;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// The live-edit contract (docs/ownership.md): an edit to a binding resource that is in use takes effect at the next
/// tick, exactly as if the resource had been built that way. Generated from Godot's own list of saved properties: for
/// every stored property of every resource type below, the same edit is made once on a context that is already active
/// (live) and once before the context is added (fresh), and both must then read the same input the same way. A new
/// saved property is covered the day it is added; one the script cannot tell apart must be listed in
/// <see cref="Inert"/> with a reason, so nothing joins the saved format unchecked.
/// </summary>
[Collection("Godot")]
public class LiveEditTests
{
    // ---- the configuration every edit is made on -----------------------------------------------------------------

    private sealed class Setup
    {
        public EnhancedInputAction Jump, Fire, Aim, Steer, Move, Other;
        public ActionBinding JumpBinding, FireBinding, AimBinding, SteerBinding, MoveBinding;
        public EnhancedInputMappingContext Context, Low;
        public EnhancedInputAction[] Actions;
    }

    private static Setup Build()
    {
        var s = new Setup
        {
            Jump = Make.Action("jump"),
            Fire = Make.Action("fire"),
            Aim = Make.Action("aim"),
            Steer = Make.Action("steer", ActionValueKind.Axis1D),
            Move = Make.Action("move", ActionValueKind.Axis2D),
            Other = Make.Action("other"),
        };
        s.JumpBinding = Make.Bind(s.Jump, Key.A);
        s.FireBinding = Make.Bind(s.Fire, InputSource.ForJoyButton(JoyButton.A));
        s.AimBinding = Make.Bind(s.Aim, InputSource.ForMouseButton(MouseButton.Left));
        s.SteerBinding = Make.Bind(s.Steer, InputSource.ForJoyAxis(JoyAxis.LeftX));
        s.MoveBinding = Make.Bind(s.Move, InputSource.ForKeyAxis2D(Key.I, Key.Comma, Key.J, Key.L));
        s.Context = Make.Context("live", s.JumpBinding, s.FireBinding, s.AimBinding, s.SteerBinding, s.MoveBinding,
            Make.Bind(s.Move, InputSource.ForJoyStick(JoyStickSide.Left)));
        // A lower context that also reads A (consumption shows in it) and B (blocking does).
        s.Low = Make.Context("low", Make.Bind(s.Other, Key.A), Make.Bind(s.Other, Key.B));
        s.Actions = new[] { s.Jump, s.Fire, s.Aim, s.Steer, s.Move, s.Other };
        return s;
    }

    // The resource a subject edits, in a setup.
    private sealed record Subject(string Name, System.Func<Setup, GodotObject> Pick);

    private static readonly Subject[] Subjects =
    {
        new("EnhancedInputAction", s => s.Jump),
        new("EnhancedInputAction(Axis2D)", s => s.Move),
        new("ActionBinding", s => s.JumpBinding),
        new("ActionBinding(Axis1D)", s => s.SteerBinding),
        new("EnhancedInputMappingContext", s => s.Context),
        new("InputSource(Key)", s => s.JumpBinding.Source),
        new("InputSource(JoyButton)", s => s.FireBinding.Source),
        new("InputSource(MouseButton)", s => s.AimBinding.Source),
        new("InputSource(JoyAxis)", s => s.SteerBinding.Source),
        new("InputSource(KeyAxis2D)", s => s.MoveBinding.Source),
    };

    // ---- the input both runtimes read ---------------------------------------------------------------------------

    private static InputEvent KeyEv(Key key, bool down) => Rig.KeyEvent(key, down);
    private static InputEvent PadButton(JoyButton button, bool down, int device = 0) => new InputEventJoypadButton { Device = device, ButtonIndex = button, Pressed = down, Pressure = down ? 1f : 0f };
    private static InputEvent PadAxis(JoyAxis axis, float value) => new InputEventJoypadMotion { Device = 0, Axis = axis, AxisValue = value };
    private static InputEvent Mouse(MouseButton button, bool down) => new InputEventMouseButton { ButtonIndex = button, Pressed = down, ButtonMask = down ? (MouseButtonMask)(1 << ((int)button - 1)) : 0 };

    // Every input a mutated property can be moved to: the keys the edits choose, the next pad buttons, axes and mouse
    // buttons, each pressed, held past the hold the edits add, and released.
    private static readonly InputEvent[][] Script = BuildScript();

    private static InputEvent[][] BuildScript()
    {
        var steps = new List<InputEvent[]>();
        void Tap(int hold, params (InputEvent Down, InputEvent Up)[] inputs)
        {
            steps.Add(inputs.Select(i => i.Down).ToArray());
            for (int i = 0; i < hold; i++) steps.Add(System.Array.Empty<InputEvent>());
            steps.Add(inputs.Select(i => i.Up).ToArray());
            for (int i = 0; i < 3; i++) steps.Add(System.Array.Empty<InputEvent>());
        }
        foreach (var key in new[] { Key.A, Key.B, Key.K, Key.I, Key.Comma, Key.J, Key.L, Key.D, Key.W, Key.S })
        {
            Tap(1, (KeyEv(key, true), KeyEv(key, false)));
            Tap(20, (KeyEv(key, true), KeyEv(key, false)));
        }
        foreach (var button in new[] { JoyButton.A, JoyButton.B })
        {
            Tap(1, (PadButton(button, true), PadButton(button, false)));
            Tap(20, (PadButton(button, true), PadButton(button, false)));
            Tap(2, (PadButton(button, true, 1), PadButton(button, false, 1)));   // another pad
        }
        // Several at once: opposing keys, and a key with the stick on one action (accumulation).
        Tap(4, (KeyEv(Key.J, true), KeyEv(Key.J, false)), (KeyEv(Key.L, true), KeyEv(Key.L, false)));
        Tap(4, (KeyEv(Key.I, true), KeyEv(Key.I, false)), (KeyEv(Key.Comma, true), KeyEv(Key.Comma, false)));
        Tap(4, (KeyEv(Key.L, true), KeyEv(Key.L, false)), (PadAxis(JoyAxis.LeftX, 0.5f), PadAxis(JoyAxis.LeftX, 0f)));
        foreach (var axis in new[] { JoyAxis.LeftX, JoyAxis.LeftY })
        {
            Tap(2, (PadAxis(axis, 0.8f), PadAxis(axis, 0f)));
            Tap(20, (PadAxis(axis, -0.35f), PadAxis(axis, 0f)));
        }
        foreach (var button in new[] { MouseButton.Left, MouseButton.Right })
        {
            Tap(1, (Mouse(button, true), Mouse(button, false)));
            Tap(20, (Mouse(button, true), Mouse(button, false)));
        }
        return steps.ToArray();
    }

    // Before the edit: some input, then long enough at rest for every hold, tap and pulse to end.
    private static void Warmup(Rig rig)
    {
        rig.Player.FeedEvent(KeyEv(Key.A, true));
        rig.Player.FeedEvent(PadButton(JoyButton.A, true));
        rig.Tick(2);
        rig.Player.FeedEvent(KeyEv(Key.A, false));
        rig.Player.FeedEvent(PadButton(JoyButton.A, false));
        rig.Tick(400);   // past every window a stage remembers (a shake's, a tap's), so no history tells the runs apart
    }

    private static string Run(Rig rig, Setup s)
    {
        var text = new StringBuilder();
        // What the callbacks were told this tick: the evaluation policy and end reasons show only here.
        var raised = new System.Collections.Generic.Dictionary<EnhancedInputAction, StringBuilder>();
        var subscriptions = new List<ActionSubscription>();
        foreach (var action in s.Actions)
        {
            var log = raised[action] = new StringBuilder();
            foreach (var (flag, letter) in new[] { (ActionEvents.Started, 'S'), (ActionEvents.Ongoing, 'O'), (ActionEvents.Triggered, 'T'), (ActionEvents.Completed, 'C'), (ActionEvents.Canceled, 'X') })
                subscriptions.Add(rig.Player.Bind(action, flag, e => log.Append(letter).Append(e.EndReason?.ToString() ?? "")));
        }
        for (int step = 0; step < Script.Length; step++)
        {
            foreach (var e in Script[step]) rig.Player.FeedEvent(e);
            rig.Tick();
            text.Append(step).Append(':');
            foreach (var action in s.Actions)
            {
                var state = rig.Player.GetState(action);
                var v = state.Value.Raw;
                text.Append(' ').Append(action.Name).Append('=').Append(state.Phase).Append('/').Append((int)state.Events)
                    .Append(string.Create(CultureInfo.InvariantCulture, $"({v.X:0.###},{v.Y:0.###},{v.Z:0.###},{v.W:0.###})"))
                    .Append('[').Append(raised[action]).Append(']');
                raised[action].Clear();
            }
            text.Append('\n');
        }
        foreach (var subscription in subscriptions) subscription.Dispose();
        return text.ToString();
    }

    // ---- the edits ----------------------------------------------------------------------------------------------

    /// <summary>One edit of one stored property: how it is made, given the setup it is made in.</summary>
    private sealed record Edit(string Property, string How, System.Action<Setup, GodotObject> Apply);

    // The saved properties: what Godot stores, and every [Export] (a list Godot leaves unsaved while empty is still one).
    // A property the type hides in the Inspector for this setup (another source kind's field) is skipped: Hidden.
    private static IEnumerable<Edit> EditsOf(GodotObject sample)
    {
        var exported = new HashSet<string>();
        for (var t = sample.GetType(); t != null && t != typeof(Resource); t = t.BaseType)
            foreach (var p in t.GetProperties(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly))
                if (p.IsDefined(typeof(ExportAttribute), inherit: false)) exported.Add(p.Name);
        foreach (var property in sample.GetPropertyList())
        {
            string name = property["name"].AsString();
            long usage = property["usage"].AsInt64();
            bool stored = (usage & (long)PropertyUsageFlags.Storage) != 0;
            if (!(stored || exported.Contains(name)) || name.StartsWith("resource_") || name.StartsWith("metadata/") || name == "script") continue;
            if ((usage & (long)PropertyUsageFlags.Editor) == 0)
            {
                yield return new(name, "hidden", null);
                continue;
            }
            var type = (Variant.Type)property["type"].AsInt32();
            var hint = (PropertyHint)property["hint"].AsInt32();
            string hintString = property["hint_string"].AsString();
            var clr = FindProperty(sample.GetType(), name)?.PropertyType;
            if (clr != null && typeof(GodotObject).IsAssignableFrom(clr)) hintString = clr.Name;
            else if (clr is { IsGenericType: true } && clr.GetGenericTypeDefinition() == typeof(Array<>)) hintString = "24/17:" + clr.GetGenericArguments()[0].Name;
            foreach (var edit in EditsFor(name, type, hint, hintString)) yield return edit;
        }
    }

    private static System.Reflection.PropertyInfo FindProperty(System.Type type, string name)
    {
        for (var t = type; t != null; t = t.BaseType)
            if (t.GetProperty(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly) is { } p) return p;
        return null;
    }

    private static IEnumerable<Edit> EditsFor(string name, Variant.Type type, PropertyHint hint, string hintString)
    {
        switch (type)
        {
            case Variant.Type.Bool:
                yield return new(name, "toggle", (_, o) => o.Set(name, !o.Get(name).AsBool()));
                break;
            case Variant.Type.Int when hint == PropertyHint.Enum && hintString.Contains(",K:", System.StringComparison.Ordinal):
                yield return new(name, "set to K", (_, o) => o.Set(name, (long)Key.K));
                break;
            case Variant.Type.Int when hint == PropertyHint.Enum:
                yield return new(name, "next value", (_, o) => o.Set(name, NextEnum(hintString, o.Get(name).AsInt64())));
                break;
            case Variant.Type.Int when hint == PropertyHint.Flags:
                yield return new(name, "flip the first flag", (_, o) => o.Set(name, o.Get(name).AsInt64() ^ FirstFlag(hintString)));
                break;
            case Variant.Type.Int:
                yield return new(name, "+1", (_, o) => o.Set(name, o.Get(name).AsInt64() + 1));
                break;
            case Variant.Type.Float:
                yield return new(name, "+0.37", (_, o) => o.Set(name, o.Get(name).AsDouble() + 0.37));
                break;
            case Variant.Type.String or Variant.Type.StringName:
                yield return new(name, "append", (_, o) => o.Set(name, o.Get(name).AsString() + "_edited"));
                break;
            case Variant.Type.PackedStringArray:
                yield return new(name, "append an item", (_, o) => o.Set(name, o.Get(name).AsStringArray().Append("edited").ToArray()));
                break;
            case Variant.Type.Vector2:
                yield return new(name, "+0.37", (_, o) => o.Set(name, o.Get(name).AsVector2() + new Vector2(0.37f, 0.37f)));
                break;
            case Variant.Type.Vector3:
                yield return new(name, "+0.37", (_, o) => o.Set(name, o.Get(name).AsVector3() + new Vector3(0.37f, 0.37f, 0.37f)));
                break;
            case Variant.Type.Vector4:
                yield return new(name, "+0.37", (_, o) => o.Set(name, o.Get(name).AsVector4() + new Vector4(0.37f, 0.37f, 0.37f, 0.37f)));
                break;
            case Variant.Type.Color:
                yield return new(name, "invert", (_, o) => o.Set(name, o.Get(name).AsColor().Inverted()));
                break;
            case Variant.Type.Object:
                if (ReplacementFor(hintString) is { } replace)
                    yield return new(name, "replace", (s, o) => o.Set(name, replace(s)));
                else yield return new(name, $"untested ({hintString})", null);
                break;
            case Variant.Type.Array when ElementType(hintString) is { } element:
                if (ElementFor(element) is { } make)
                {
                    yield return new(name, "replace the list", (s, o) =>
                    {
                        var list = new Godot.Collections.Array();
                        foreach (var item in o.Get(name).AsGodotArray()) list.Add(item);
                        list.Add(make(s));
                        o.Set(name, list);
                    });
                    yield return new(name, "add in place", (s, o) => o.Get(name).AsGodotArray().Add(make(s)));
                }
                else yield return new(name, $"untested (list of {element})", null);
                break;
            default:
                yield return new(name, $"untested ({type})", null);
                break;
        }
    }

    private static long NextEnum(string hintString, long current)
    {
        var values = new List<long>();
        long implicitValue = 0;
        foreach (var part in hintString.Split(','))
        {
            int colon = part.LastIndexOf(':');
            long value = colon >= 0 ? long.Parse(part[(colon + 1)..], CultureInfo.InvariantCulture) : implicitValue;
            values.Add(value);
            implicitValue = value + 1;
        }
        int index = values.IndexOf(current);
        return values[(index + 1) % values.Count];
    }

    private static long FirstFlag(string hintString)
    {
        foreach (var part in hintString.Split(','))
        {
            int colon = part.LastIndexOf(':');
            long value = colon >= 0 ? long.Parse(part[(colon + 1)..], CultureInfo.InvariantCulture) : 1;
            if (value != 0) return value;
        }
        return 1;
    }

    private static string ElementType(string hintString)
    {
        // "24/17:InputModifier": an Object (24) resource (17) of a class.
        int colon = hintString.IndexOf(':');
        return colon < 0 ? null : hintString[(colon + 1)..];
    }

    private static System.Func<Setup, Variant> ReplacementFor(string className) => className switch
    {
        nameof(InputSource) => _ => InputSource.ForKey(Key.K),
        nameof(EnhancedInputAction) => s => s.Other,
        _ => null,
    };

    private static System.Func<Setup, Variant> ElementFor(string className) => className switch
    {
        nameof(InputModifier) => _ => new NegateModifier(),
        nameof(InputTrigger) => _ => new HoldTrigger { HoldSeconds = 0.2f },
        nameof(ActionBinding) => s => Make.Bind(s.Other, Key.K),
        nameof(ActionEventEffect) => s => new ActionEventEffect { When = ActionEventMoment.Started, Kind = SequenceEventKind.FireAction, Action = s.Other },
        _ => null,
    };

    // ---- properties the script cannot tell apart, and why ----------------------------------------------------------

    private static readonly System.Collections.Generic.Dictionary<string, string> Inert = new()
    {
        ["EnhancedInputAction.IntentionalIssues"] = "silences validation issues; never read at runtime",
        ["EnhancedInputAction.Description"] = "documentation only",
        ["EnhancedInputAction.TriggerWhenPaused"] = "shows only while the tree is paused; the rig does not pause",
        ["EnhancedInputAction.Accumulation"] = "needs two bindings on one action; jump has one (move, which has two, sees it)",
        ["EnhancedInputAction.ValueKind"] = "the script reads the same value as Bool and Axis1D, Axis2D and Axis3D",
        ["EnhancedInputAction.KeepBufferedWhenCanceled"] = "needs a buffered trigger that is canceled",
        ["EnhancedInputAction.MirrorToInputMap"] = "writes Godot's InputMap, which the rig does not read",
        ["EnhancedInputAction.DisplayName"] = "presentation only (menus, prompts)",
        ["EnhancedInputAction.FormerIds"] = "old names for loading saved data",
        ["EnhancedInputAction.Id"] = "names the resource for saving and lookup, not for reading input",
        ["EnhancedInputAction(Axis2D).IntentionalIssues"] = "silences validation issues; never read at runtime",
        ["EnhancedInputAction(Axis2D).Description"] = "documentation only",
        ["EnhancedInputAction(Axis2D).TriggerWhenPaused"] = "shows only while the tree is paused; the rig does not pause",
        ["EnhancedInputAction(Axis2D).ConsumeInput"] = "no lower binding reads move's keys (jump, whose A the lower context reads, sees it)",
        ["EnhancedInputAction(Axis2D).ValueKind"] = "the script reads the same value as Bool and Axis1D, Axis2D and Axis3D",
        ["EnhancedInputAction(Axis2D).KeepBufferedWhenCanceled"] = "needs a buffered trigger that is canceled",
        ["EnhancedInputAction(Axis2D).MirrorToInputMap"] = "writes Godot's InputMap, which the rig does not read",
        ["EnhancedInputAction(Axis2D).DisplayName"] = "presentation only (menus, prompts)",
        ["EnhancedInputAction(Axis2D).FormerIds"] = "old names for loading saved data",
        ["EnhancedInputAction(Axis2D).Id"] = "names the resource for saving and lookup, not for reading input",
        ["ActionBinding.RebindFormerIds"] = "rebinding menus and saved overrides, not reading",
        ["ActionBinding.RebindCategory"] = "rebinding menus only",
        ["ActionBinding.RebindDisplayName"] = "rebinding menus only",
        ["ActionBinding.RebindId"] = "names the binding for saved rebinds; covered by rebinding tests",
        ["ActionBinding.PromptFlair"] = "prompts only (PromptChangeTests)",
        ["ActionBinding.PromptTint"] = "prompts only (PromptChangeTests)",
        ["ActionBinding.PromptGlyphsByFamily"] = "prompts only (PromptChangeTests)",
        ["ActionBinding.PromptGlyph"] = "prompts only (PromptChangeTests)",
        ["ActionBinding.Controllers"] = "controller limits apply to pad inputs only; this binding reads a key",
        ["ActionBinding.Groups"] = "groups matter only under a control scheme; the rig sets none",
        ["ActionBinding.Id"] = "names the resource for saving and lookup, not for reading input",
        ["ActionBinding(Axis1D).RebindFormerIds"] = "rebinding menus and saved overrides, not reading",
        ["ActionBinding(Axis1D).RebindCategory"] = "rebinding menus only",
        ["ActionBinding(Axis1D).RebindDisplayName"] = "rebinding menus only",
        ["ActionBinding(Axis1D).RebindId"] = "names the binding for saved rebinds; covered by rebinding tests",
        ["ActionBinding(Axis1D).PromptFlair"] = "prompts only (PromptChangeTests)",
        ["ActionBinding(Axis1D).PromptTint"] = "prompts only (PromptChangeTests)",
        ["ActionBinding(Axis1D).PromptGlyphsByFamily"] = "prompts only (PromptChangeTests)",
        ["ActionBinding(Axis1D).PromptGlyph"] = "prompts only (PromptChangeTests)",
        ["ActionBinding(Axis1D).Groups"] = "groups matter only under a control scheme; the rig sets none",
        ["ActionBinding(Axis1D).Id"] = "names the resource for saving and lookup, not for reading input",
        ["EnhancedInputMappingContext.IntentionalIssues"] = "silences validation issues; never read at runtime",
        ["EnhancedInputMappingContext.Description"] = "documentation only",
        ["EnhancedInputMappingContext.DefaultPriority"] = "used when a context is added without a priority; the rig gives one",
        ["EnhancedInputMappingContext.FormerIds"] = "old names for loading saved data",
        ["EnhancedInputMappingContext.Id"] = "names the resource for saving and lookup, not for reading input",
        ["EnhancedInputMappingContext.Name"] = "names the context for lookup and debugging",
        ["InputSource(JoyButton).RawIndex"] = "-1 to 0 is the same control the source already names",
        ["InputSource(JoyAxis).RawIndex"] = "-1 to 0 is the same control the source already names",
        ["InputSource(JoyAxis).Device"] = "any device to device 0, the only pad the axis script uses",
        ["InputSource(JoyAxis).Kind"] = "JoyAxis to JoyStick reads the same X axis",
    };

    // ---- the test -----------------------------------------------------------------------------------------------

    [Fact]
    public void EveryStoredProperty_EditedLive_ReadsLikeAFreshBuild()
    {
        var report = new StringBuilder();
        var failures = new List<string>();
        var seen = new HashSet<string>();
        foreach (var subject in Subjects)
        {
            var sample = subject.Pick(Build());
            foreach (var edit in EditsOf(sample))
            {
                string key = $"{subject.Name}.{edit.Property}";
                string what = $"{key} ({edit.How})";
                if (edit.How == "hidden")
                {
                    report.AppendLine($"HIDDEN {what}");
                    continue;
                }
                if (edit.Apply == null)
                {
                    seen.Add(key);
                    report.AppendLine($"NONE   {what}");
                    if (!Inert.ContainsKey(key)) failures.Add($"{what}: no edit is defined for this type; teach the test one or list it in Inert");
                    continue;
                }

                string baseline, fresh, live;
                {
                    var s = Build();
                    using var rig = new Rig().Add(s.Context, 1).Add(s.Low, 0);
                    Warmup(rig);
                    baseline = Run(rig, s);
                }
                {
                    var s = Build();
                    edit.Apply(s, subject.Pick(s));
                    using var rig = new Rig().Add(s.Context, 1).Add(s.Low, 0);
                    Warmup(rig);
                    fresh = Run(rig, s);
                }
                {
                    var s = Build();
                    using var rig = new Rig().Add(s.Context, 1).Add(s.Low, 0);
                    Warmup(rig);
                    edit.Apply(s, subject.Pick(s));
                    live = Run(rig, s);
                }

                bool effect = baseline != fresh;
                if (!SameAfterEdit(live, fresh))
                {
                    failures.Add($"{what}: the live edit reads differently from a fresh build (first difference at step {FirstDifference(live, fresh)})");
                    report.AppendLine($"STALE  {what}");
                }
                else if (!effect)
                {
                    seen.Add(key);
                    if (!Inert.ContainsKey(key)) failures.Add($"{what}: has no effect the script can see; extend the script or list it in Inert with a reason");
                    report.AppendLine($"INERT  {what}");
                }
                else report.AppendLine($"OK     {what}");
                if (effect && Inert.ContainsKey(key)) failures.Add($"{key} is listed in Inert but the script sees its effect: remove it from the list");
            }
        }
        System.IO.File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "gei-live-edits.txt"), report + "\n---- failures\n" + string.Join("\n", failures));
        foreach (var listed in Inert.Keys)
            if (!seen.Contains(listed) && !report.ToString().Contains(listed + " ", System.StringComparison.Ordinal))
                failures.Add($"{listed} is listed in Inert but is not a stored property any more: remove it");
        failures.Should().BeEmpty(report.ToString());
    }

    /// <summary>
    /// The same contract for every saved property of every built-in modifier and trigger: each stage type is put on a
    /// binding (modifiers on the steer axis and the move keys, triggers on jump), each property edited live and fresh, and
    /// both must read alike. Many stage properties need input this script does not make (a chord's other action, a
    /// combo's steps), so here only staleness fails; a property with no effect is reported, not required. Only an edit
    /// whose fresh build reads differently from the unedited one shows anything: the others (NOT SEEN in the report)
    /// would pass whether or not the edit were applied, so they are not counted as checked.
    /// </summary>
    [Fact]
    public void EveryStageProperty_EditedLive_ReadsLikeAFreshBuild()
    {
        var report = new StringBuilder();
        var failures = new List<string>();
        int observed = 0, unseen = 0, types = 0;
        var stageTypes = typeof(InputModifier).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && t.IsPublic && t.Namespace == "GodotEnhancedInput" && (typeof(InputModifier).IsAssignableFrom(t) || typeof(InputTrigger).IsAssignableFrom(t))
                        && t.GetConstructor(System.Type.EmptyTypes) != null)
            .OrderBy(t => t.Name);
        foreach (var type in stageTypes)
        {
            types++;
            bool modifier = typeof(InputModifier).IsAssignableFrom(type);
            Setup BuildWith(out GodotObject stage)
            {
                var s = Build();
                var made = (Resource)System.Activator.CreateInstance(type);
                if (modifier)
                {
                    s.SteerBinding.Modifiers.Add((InputModifier)made);
                    s.MoveBinding.Modifiers.Add((InputModifier)made);
                }
                else s.JumpBinding.Triggers.Add((InputTrigger)made);
                stage = made;
                return s;
            }
            BuildWith(out var sample);
            foreach (var edit in EditsOf(sample).ToList())
            {
                string what = $"{type.Name}.{edit.Property} ({edit.How})";
                if (edit.Apply == null) { report.AppendLine($"SKIP   {what}"); continue; }
                string baseline, fresh, live;
                {
                    var s = BuildWith(out _);
                    using var rig = new Rig().Add(s.Context, 1).Add(s.Low, 0);
                    Warmup(rig);
                    baseline = Run(rig, s);
                }
                {
                    var s = BuildWith(out var stage);
                    edit.Apply(s, stage);
                    using var rig = new Rig().Add(s.Context, 1).Add(s.Low, 0);
                    Warmup(rig);
                    fresh = Run(rig, s);
                }
                {
                    var s = BuildWith(out var stage);
                    using var rig = new Rig().Add(s.Context, 1).Add(s.Low, 0);
                    Warmup(rig);
                    edit.Apply(s, stage);
                    live = Run(rig, s);
                }
                if (baseline == fresh) unseen++;
                else observed++;
                if (!SameAfterEdit(live, fresh))
                {
                    failures.Add($"{what}: the live edit reads differently from a fresh build (first difference at step {FirstDifference(live, fresh)})");
                    report.AppendLine($"STALE  {what}");
                }
                else report.AppendLine(baseline == fresh ? $"NOT SEEN {what} (proves nothing)" : $"OK     {what}");
            }
        }
        report.AppendLine($"---- {observed} edits read differently once made (checked); {unseen} read the same as unedited (not evidence)");
        System.IO.File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "gei-live-stage-edits.txt"), report + "\n---- failures\n" + string.Join("\n", failures));
        types.Should().BeGreaterThan(20, "the built-in stages are found");
        observed.Should().BeGreaterThanOrEqualTo(100, "the script must keep seeing the edits it saw (101 when written)");
        failures.Should().BeEmpty(report.ToString());
    }

    /// <summary>
    /// The other half of the contract: an edit takes effect without disturbing what it did not touch. Every kind of
    /// edit that rebuilds the plan, made to another binding while jump is held, leaves jump held with no event.
    /// </summary>
    [Theory]
    [InlineData("source replaced")]
    [InlineData("source key moved")]
    [InlineData("trigger added")]
    [InlineData("binding added")]
    [InlineData("another action's consumption")]
    public void AnEditElsewhere_LeavesAHeldActionHeld(string edit)
    {
        var s = Build();
        using var rig = new Rig().Add(s.Context, 1).Add(s.Low, 0);
        var seen = new List<string>();
        foreach (var flag in new[] { ActionEvents.Started, ActionEvents.Completed, ActionEvents.Canceled })
            rig.Player.Bind(s.Jump, flag, e => seen.Add($"{flag} {e.EndReason}"));
        rig.Player.FeedEvent(KeyEv(Key.A, true));
        rig.Tick(3);
        seen.Clear();
        int compiles = rig.Player.PlanCompileCount;
        switch (edit)
        {
            case "source replaced": s.FireBinding.Source = InputSource.ForJoyButton(JoyButton.B); break;
            case "source key moved": s.MoveBinding.Source.UpKey = Key.K; break;
            case "trigger added": s.FireBinding.Triggers.Add(new HoldTrigger()); break;
            case "binding added": s.Context.Bindings.Add(Make.Bind(s.Other, Key.K)); break;
            case "another action's consumption": s.Move.ConsumeInput = !s.Move.ConsumeInput; break;
        }
        rig.Tick(3);
        if (edit != "another action's consumption") rig.Player.PlanCompileCount.Should().BeGreaterThan(compiles, "the edit is seen");
        seen.Should().BeEmpty("jump's binding was not edited");
        rig.Player.GetState(s.Jump).Phase.Should().Be(TriggerPhase.Triggered);
    }

    /// <summary>
    /// The live run must read like the fresh one from the first tick after the edit. On that tick only the phase and
    /// value must match: the edit may raise its own transition there (an action its new settings no longer actuate
    /// completes; one whose value space changed starts again), which a resource built that way never had.
    /// </summary>
    private static bool SameAfterEdit(string live, string fresh)
    {
        int a = live.IndexOf('\n'), b = fresh.IndexOf('\n');
        if (a < 0 || b < 0) return live == fresh;
        return live[(a + 1)..] == fresh[(b + 1)..] && StripEvents(live[..a]) == StripEvents(fresh[..b]);
    }

    private static string StripEvents(string line)
        => System.Text.RegularExpressions.Regex.Replace(line, @"/\d+(\([^)]*\))\[[^\]]*\]", "$1");

    private static string FirstDifference(string a, string b)
    {
        var steps = new List<int>();
        {
            var p = a.Split('\n'); var q = b.Split('\n');
            for (int i = 0; i < System.Math.Min(p.Length, q.Length); i++) if (p[i] != q[i]) steps.Add(i);
        }
        string all = " [differs at " + string.Join(",", steps.Take(12)) + (steps.Count > 12 ? $"... {steps.Count} steps" : "") + "]";
        var x = a.Split('\n');
        var y = b.Split('\n');
        for (int i = 0; i < System.Math.Min(x.Length, y.Length); i++)
            if (x[i] != y[i]) return $"{i}{all}\n  live:  {x[i]}\n  fresh: {y[i]}";
        return "length";
    }

    /// <summary>
    /// docs/ownership.md against the code: every resource its table names exists, and every property it names is one of
    /// that resource's; a row that says edits are seen without a refresh covers only types these tests edit (the
    /// subjects, and the built-in stages); every type the tests edit has such a row; and the tests the page names exist.
    /// </summary>
    [Fact]
    public void ThePage_ClaimsLiveEditsOnlyForWhatTheseTestsEdit()
    {
        var dir = new System.IO.DirectoryInfo(System.AppContext.BaseDirectory);
        while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "docs", "toc.yml"))) dir = dir.Parent;
        string page = System.IO.File.ReadAllText(System.IO.Path.Combine(dir!.FullName, "docs", "ownership.md"));
        var plugin = typeof(InputPlayer).Assembly;
        System.Type Find(string name) => plugin.GetType("GodotEnhancedInput." + name) ?? typeof(GodotObject).Assembly.GetType("Godot." + name);

        int table = page.IndexOf("## Who owns what", System.StringComparison.Ordinal);
        table.Should().BeGreaterThan(-1, "docs/ownership.md has its table");
        var rows = page[table..].Split('\n').SkipWhile(l => !l.StartsWith("| `", System.StringComparison.Ordinal)).TakeWhile(l => l.StartsWith('|')).ToList();
        rows.Should().NotBeEmpty();
        var tested = Subjects.Select(x => Find(x.Name.Split('(')[0])).Append(typeof(InputModifier)).Append(typeof(InputTrigger)).ToHashSet();
        var claimed = new HashSet<System.Type>();
        var wrong = new List<string>();
        foreach (var row in rows)
        {
            var cells = row.Split('|');
            // The first cell names types, and maybe a property of one of them (a group's Triggers).
            var named = System.Text.RegularExpressions.Regex.Matches(cells[1], "`(\\w+)`").Select(m => m.Groups[1].Value).ToList();
            var types = named.Where(n => Find(n) != null).ToList();
            var resolved = types.Select(Find).ToList();
            foreach (var name in named.Except(types))
                if (!resolved.Any(t => t.GetProperty(name) != null)) wrong.Add($"the table names {name}, which is neither a type nor a property of one in its row");
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(row, "`(\\w+)`"))
            {
                string name = m.Groups[1].Value;
                if (types.Contains(name) || name == "Memory" || name == "GetCustom" || name.StartsWith("user", System.StringComparison.Ordinal)) continue;
                if (!resolved.Any(t => t.GetProperty(name) != null)) wrong.Add($"the row for {string.Join(", ", types)} names {name}, which none of them has");
            }
            bool live = !cells[^2].Contains("not yet checked", System.StringComparison.Ordinal);
            foreach (var type in resolved)
            {
                if (!live) continue;
                claimed.Add(type);
                if (!tested.Contains(type)) wrong.Add($"the page says edits to {type.Name} are seen without a refresh, but these tests never edit one");
            }
        }
        foreach (var type in tested)
            if (!claimed.Contains(type)) wrong.Add($"these tests edit {type.Name}, but the page's table has no row saying its edits are seen");
        var testNames = typeof(LiveEditTests).Assembly.GetTypes().SelectMany(t => t.GetMethods().Select(m => m.Name).Append(t.Name)).ToHashSet();
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(page, "`(\\w+_\\w+|\\w+Tests)`"))
            if (!testNames.Contains(m.Groups[1].Value)) wrong.Add($"the page names {m.Groups[1].Value}, which is not a test");
        wrong.Should().BeEmpty();
    }
}
