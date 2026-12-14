using System.Text;
using System.Text.RegularExpressions;
using Godot;

namespace GodotEnhancedInput.Tests.Api;

/// <summary>
/// The named values GDScript passes instead of bare numbers (docs/gdscript.md, "Named values"): <c>GEI.ConflictPolicy.SWAP</c>
/// rather than <c>2</c>. tools/BindingGenerator writes <c>addons/godot_enhanced_input/Scripting/gei.gd</c> from the C# enums
/// that Scripting/ScriptBindings.cs publishes ([ScriptEnum]), and lists them in the binding manifest; these tests only
/// check it: the compiled enums' names and values, in .NET's order, against the committed script.
/// </summary>
[Collection("Godot")]
public sealed class GdscriptConstantsTests
{
    private static string ManifestPath => Path.Combine(PublicApiTests.SnapshotDirectory, "..", "..", "docs", "bindings", "gdscript.json");

    /// <summary>The enums gei.gd publishes, in its order: script name and C# type, from the binding manifest.</summary>
    private static (string Name, Type Enum)[] Enums()
    {
        using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(ManifestPath));
        return json.RootElement.GetProperty("enums").EnumerateArray()
            .Select(e => (e.GetProperty("name").GetString(),
                typeof(EnhancedInput).Assembly.GetType("GodotEnhancedInput." + e.GetProperty("csharp").GetString(), throwOnError: true)))
            .ToArray();
    }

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
        (typeof(InputDeviceKind), "prompts.get_last_device_kind(), prompts.list(kind), a prompt's \"device_kind\""),
        (typeof(InputEdges), "get_state()[\"input_edges\"]"),
        (typeof(InputEndReason), "reset_all_input(reason)"),
        (typeof(InputLoop), "InputFrame.get_loop()"),
        (typeof(IntakeStage), "feed_at_stage(stage)"),
        (typeof(JoypadStyle), "prompts.get_joypad_style(), a prompt's \"style\""),
        (typeof(KeyMatch), "rebind options' \"key_match\""),
        (typeof(ProfileLoadStatus), "profiles.load()"),
        (typeof(ReadStatus), "get_read_status()"),
        (typeof(RebindCaptureStatus), "RebindCapture.get_status(), its Canceled(reason), rebinding's RebindCaptureCanceled(rebind_id, reason)"),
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

    /// <summary>gei.gd as the compiled enums give it (the generator writes it from the source; this reads the assembly).</summary>
    private static string Expected()
    {
        var text = new StringBuilder();
        text.Append("## Named values for the plugin's enums, for GDScript: pass GEI.ConflictPolicy.SWAP where a method takes a\n");
        text.Append("## policy, and compare GEI.TriggerPhase.TRIGGERED with what get_phase returns. Written from the C# enums by\n");
        text.Append("## tools/BindingGenerator (--write): do not edit by hand.\n");
        text.Append("class_name GEI\nextends Object\n");
        foreach (var (name, type) in Enums())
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
        Assert.True(File.Exists(ScriptPath), $"No {ScriptPath}: run dotnet run --project tools/BindingGenerator -- --write.");
        Assert.Equal(Expected(), File.ReadAllText(ScriptPath).Replace("\r\n", "\n"));
    }

    // A snake_case method of a script-facing class, or a signal, that takes or returns one of the plugin's enums gives
    // GDScript an int: the enum needs a name in GEI.
    [Fact]
    public void EveryEnum_TheScriptAPI_TakesOrReturns_IsNamed()
    {
        var named = new HashSet<Type>(Enums().Select(e => e.Enum));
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
        // The generated members, properties included, as the binding manifest records them: an enum it gives as a bare
        // C# name (not GEI.…) is one of the plugin's without a GEI name. Godot's own enums (Key, JoyButton, Error…)
        // have Godot's constants.
        using (var manifest = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(PublicApiTests.SnapshotDirectory, "..", "..", "docs", "bindings", "gdscript.json"))))
            foreach (var type in manifest.RootElement.GetProperty("types").EnumerateArray())
                foreach (var member in type.GetProperty("methods").EnumerateArray())
                {
                    string where = $"{type.GetProperty("name").GetString()}.{member.GetProperty("name").GetString()}";
                    if (member.TryGetProperty("returnsEnum", out var returned)) CheckManifest(returned.GetString(), where);
                    foreach (var parameter in member.GetProperty("parameters").EnumerateArray())
                        if (parameter.TryGetProperty("enum", out var taken)) CheckManifest(taken.GetString(), $"{where}({parameter.GetProperty("name").GetString()})");
                }
        void CheckManifest(string name, string where)
        {
            if (name.StartsWith("GEI.", StringComparison.Ordinal)) return;
            if (typeof(EnhancedInput).Assembly.GetType("GodotEnhancedInput." + name) is { IsEnum: true } type) Check(type, where);
        }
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
