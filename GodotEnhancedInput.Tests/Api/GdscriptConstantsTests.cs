using System.Text;
using System.Text.RegularExpressions;
using Godot;

namespace GodotEnhancedInput.Tests.Api;

/// <summary>
/// The named values GDScript passes instead of bare numbers (docs/gdscript.md, "Named values"): <c>GEI.ConflictPolicy.SWAP</c>
/// rather than <c>2</c>. <c>addons/godot_enhanced_input/Scripting/gei.gd</c> is written from the C# enums, so the two can
/// never disagree: rewrite it with <c>GEI_WRITE_API=1</c> after changing one of the enums below.
/// </summary>
[Collection("Godot")]
public sealed class GdscriptConstantsTests
{
    // The enums GDScript methods take or return as ints, under the names scripts use. Short names where the C# one is
    // long only because C# has no namespaces of its own for them.
    private static readonly (string Name, Type Enum)[] Enums =
    {
        ("ActionEvents", typeof(ActionEvents)),
        ("ActionOverrideFields", typeof(ActionOverrideFields)),
        ("ActionValueFlags", typeof(ActionValueFlags)),
        ("ActionValueKind", typeof(ActionValueKind)),
        ("BindingOverrideFields", typeof(BindingOverrideFields)),
        ("CalibrationTarget", typeof(CalibrationTarget)),
        ("ConflictPolicy", typeof(RebindConflictPolicy)),
        ("ConflictScope", typeof(ConflictScope)),
        ("ContactPhase", typeof(ContactPhase)),
        ("ContextConflict", typeof(ContextConflict)),
        ("ControllerFamily", typeof(ControllerFamily)),
        ("ControllerFeatures", typeof(ControllerFeatures)),
        ("ControllerFamilies", typeof(ControllerFamilies)),
        ("DeviceKind", typeof(DeviceKind)),
        ("DeviceRole", typeof(DeviceRole)),
        ("ExplicitOwnerKind", typeof(ExplicitOwnerKind)),
        ("EndReason", typeof(InputEndReason)),
        ("InputEdges", typeof(InputEdges)),
        ("InputLoop", typeof(InputLoop)),
        ("IntakeStage", typeof(IntakeStage)),
        ("JoypadStyle", typeof(JoypadStyle)),
        ("KeyMatch", typeof(KeyMatch)),
        ("ProfileLoadStatus", typeof(ProfileLoadStatus)),
        ("RawKind", typeof(RawKind)),
        ("ReadStatus", typeof(ReadStatus)),
        ("RebindCaptureCancelReason", typeof(RebindCaptureCancelReason)),
        ("RebindCaptureStatus", typeof(RebindCaptureStatus)),
        ("RouteConflictReason", typeof(InputRouteConflictReason)),
        ("TickMode", typeof(TickMode)),
        ("TrackingFlags", typeof(TrackingFlags)),
        ("TrackingState", typeof(TrackingState)),
        ("TriggerPhase", typeof(TriggerPhase)),
        ("TriggerResistanceMode", typeof(TriggerResistanceMode)),
        ("TriggerSide", typeof(TriggerSide)),
        ("UserNodeRoute", typeof(InputUserNodeRoute)),
        ("ValueAccumulation", typeof(ValueAccumulation)),
    };

    // The enums the GDScript API passes as ints where reflection cannot see the enum: dictionary values, and methods,
    // arguments and signals typed int. Each needs a name above (the typed ones are found by EveryEnum_TheScriptAPI_...).
    private static readonly (Type Enum, string Where)[] PassedAsInts =
    {
        (typeof(ActionEvents), "get_state()[\"events\"], ActionSubscription.get_events()"),
        (typeof(ActionOverrideFields), "rebinding.resolve_action()[\"overridden\"], [\"inherited\"]"),
        (typeof(ActionValueFlags), "a value dictionary's \"flags\""),
        (typeof(BindingOverrideFields), "rebinding.resolve()[\"overridden\"], [\"inherited\"]"),
        (typeof(CalibrationTarget), "CalibrationWizard's CalibrationFinished(target)"),
        (typeof(ConflictScope), "rebinding.find_conflicts(scope), rebind(scope)"),
        (typeof(ContextConflict), "ContextHandle.get_conflict()"),
        (typeof(ControllerFamilies), "rebinding.resolve()[\"controllers\"]"),
        (typeof(DeviceKind), "prompts.get_last_device_kind(), prompts.list(kind), a prompt's \"device_kind\""),
        (typeof(ExplicitOwnerKind), "ownership.get_owner(action)[\"kind\"], get_state()[\"explicit_owner\"][\"kind\"]"),
        (typeof(RawKind), "a provenance's or event's \"source\"[\"kind\"]"),
        (typeof(InputEdges), "get_state()[\"input_edges\"]"),
        (typeof(InputEndReason), "reset_all_input(reason)"),
        (typeof(InputLoop), "InputFrame.get_loop()"),
        (typeof(IntakeStage), "feed_at_stage(stage)"),
        (typeof(JoypadStyle), "prompts.get_joypad_style(), a prompt's \"style\""),
        (typeof(KeyMatch), "rebind options' \"key_match\""),
        (typeof(ProfileLoadStatus), "profiles.load()"),
        (typeof(ReadStatus), "get_read_status()"),
        (typeof(RebindCaptureCancelReason), "RebindCapture's Canceled(reason), rebinding's RebindCaptureCanceled(rebind_id, reason)"),
        (typeof(RebindCaptureStatus), "RebindCapture.get_status()"),
        (typeof(RebindConflictPolicy), "rebinding.rebind(policy)"),
        (typeof(TrackingFlags), "get_pose()[\"tracking\"], set_device_pose(pose[\"tracking\"])"),
        (typeof(TriggerPhase), "get_phase()"),
        (typeof(TriggerSide), "haptics.set_trigger_resistance(side)"),
        (typeof(ValueAccumulation), "rebinding.resolve_action()[\"accumulation\"]"),
    };

    private static string ScriptPath => Path.Combine(PublicApiTests.SnapshotDirectory, "..", "..", "addons", "godot_enhanced_input", "Scripting", "gei.gd");

    /// <summary>PascalCase to UPPER_SNAKE_CASE: ClearOthers → CLEAR_OTHERS, Axis2D → AXIS_2D, PlayStation5Edge → PLAY_STATION_5_EDGE.</summary>
    public static string Upper(string name)
        => Regex.Replace(name, "(?<=[a-z])(?=[A-Z0-9])|(?<=[A-Z])(?=[A-Z][a-z])|(?<=[A-Z])(?=[0-9])|(?<=[0-9])(?=[A-Z][a-z])", "_").ToUpperInvariant();

    public static string Generate()
    {
        var text = new StringBuilder();
        text.Append("## Named values for the plugin's enums, for GDScript: pass GEI.ConflictPolicy.SWAP where a method takes a\n");
        text.Append("## policy, and compare GEI.TriggerPhase.TRIGGERED with what get_phase returns. Written from the C# enums by\n");
        text.Append("## GdscriptConstantsTests (GEI_WRITE_API=1): do not edit by hand.\n");
        text.Append("class_name GEI\nextends Object\n");
        foreach (var (name, type) in Enums)
        {
            text.Append('\n');
            if (type.IsDefined(typeof(FlagsAttribute), false)) text.Append("## Flags: combine with |.\n");
            text.Append("enum ").Append(name).Append(" {\n");
            foreach (var member in Enum.GetNames(type))
                text.Append('\t').Append(Upper(member)).Append(" = ").Append(Convert.ToInt64(Enum.Parse(type, member))).Append(",\n");
            text.Append("}\n");
        }
        return text.ToString();
    }

    [Fact]
    public void TheScript_MatchesTheCSharpEnums()
    {
        string expected = Generate();
        if (System.Environment.GetEnvironmentVariable("GEI_WRITE_API") == "1")
        {
            File.WriteAllText(ScriptPath, expected);
            return;
        }
        Assert.True(File.Exists(ScriptPath), $"No {ScriptPath}: run once with GEI_WRITE_API=1.");
        Assert.Equal(expected, File.ReadAllText(ScriptPath).Replace("\r\n", "\n"));
    }

    // A snake_case method of a script-facing class, or a signal, that takes or returns one of the plugin's enums gives
    // GDScript an int: the enum needs a name in GEI.
    [Fact]
    public void EveryEnum_TheScriptAPI_TakesOrReturns_IsNamed()
    {
        var named = new HashSet<Type>(Enums.Select(e => e.Enum));
        var missing = new SortedSet<string>();
        static Type Bare(Type type) => Nullable.GetUnderlyingType(type) ?? type;
        void Check(Type type, string where)
        {
            type = Bare(type);
            if (type.IsEnum && type.Assembly == typeof(EnhancedInput).Assembly && !named.Contains(type)) missing.Add($"{type.Name} ({where})");
        }
        foreach (var type in typeof(EnhancedInput).Assembly.GetExportedTypes().Where(t => typeof(GodotObject).IsAssignableFrom(t)))
        {
            foreach (var method in type.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance
                         | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly))
            {
                if (method.IsSpecialName || method.Name != method.Name.ToLowerInvariant()) continue;
                Check(method.ReturnType, $"{type.Name}.{method.Name}");
                foreach (var parameter in method.GetParameters()) Check(parameter.ParameterType, $"{type.Name}.{method.Name}({parameter.Name})");
            }
            foreach (var signal in type.GetNestedTypes().Where(n => typeof(Delegate).IsAssignableFrom(n) && n.IsDefined(typeof(SignalAttribute), false)))
                foreach (var parameter in signal.GetMethod("Invoke")!.GetParameters()) Check(parameter.ParameterType, $"{type.Name}.{signal.Name}({parameter.Name})");
        }
        foreach (var (type, where) in PassedAsInts)
            if (!named.Contains(type)) missing.Add($"{type.Name} ({where})");
        Assert.True(missing.Count == 0, "GDScript gets these enums as ints without a GEI name:\n" + string.Join("\n", missing));
    }

    [Fact]
    public void Upper_SplitsWordsAndNumbers()
    {
        Assert.Equal("CLEAR_OTHERS", Upper("ClearOthers"));
        Assert.Equal("AXIS_2D", Upper("Axis2D"));
        Assert.Equal("POSE_3D", Upper("Pose3D"));
        Assert.Equal("KEYBOARD_MOUSE", Upper("KeyboardMouse"));
        Assert.Equal("TRIGGERED", Upper("Triggered"));
        Assert.Equal("PLAY_STATION_5_EDGE", Upper("PlayStation5Edge"));
    }

    // The names work in a script and carry the C# values.
    [Fact]
    public void GDScript_ReadsTheNamedValues()
    {
        var script = new GDScript
        {
            SourceCode = """
                extends RefCounted
                # A game reaches it as GEI (its class_name, once the editor has scanned the project); the headless test
                # run has no class cache, so it loads the file.
                const G = preload("res://addons/godot_enhanced_input/Scripting/gei.gd")
                func values() -> Array:
                    return [G.ConflictPolicy.SWAP, G.TriggerPhase.TRIGGERED, G.InputLoop.PHYSICS, G.EndReason.DEVICE_DISCONNECTED,
                        G.ActionEvents.STARTED | G.ActionEvents.COMPLETED]
                """,
        };
        Assert.Equal(Error.Ok, script.Reload());
        var runner = (RefCounted)script.New();
        var values = runner.Call("values").AsGodotArray();
        Assert.Equal((int)RebindConflictPolicy.Swap, values[0].AsInt32());
        Assert.Equal((int)TriggerPhase.Triggered, values[1].AsInt32());
        Assert.Equal((int)InputLoop.Physics, values[2].AsInt32());
        Assert.Equal((int)InputEndReason.DeviceDisconnected, values[3].AsInt32());
        Assert.Equal((int)(ActionEvents.Started | ActionEvents.Completed), values[4].AsInt32());
    }
}
