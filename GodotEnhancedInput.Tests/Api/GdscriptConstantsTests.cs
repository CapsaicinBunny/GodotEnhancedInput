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
    internal static readonly (string Name, Type Enum)[] Enums =
    {
        ("ActionEvents", typeof(ActionEvents)),
        ("ActionValueKind", typeof(ActionValueKind)),
        ("ConflictPolicy", typeof(RebindConflictPolicy)),
        ("ConflictScope", typeof(ConflictScope)),
        ("ContactPhase", typeof(ContactPhase)),
        ("DeviceKind", typeof(InputDeviceKind)),
        ("EndReason", typeof(InputEndReason)),
        ("InputLoop", typeof(InputLoop)),
        ("JoypadStyle", typeof(JoypadStyle)),
        ("KeyMatch", typeof(KeyMatch)),
        ("ProfileLoadStatus", typeof(ProfileLoadStatus)),
        ("ReadStatus", typeof(ReadStatus)),
        ("RebindCaptureStatus", typeof(RebindCaptureStatus)),
        ("TickMode", typeof(TickMode)),
        ("TrackingState", typeof(TrackingState)),
        ("TriggerPhase", typeof(TriggerPhase)),
        ("TriggerResistanceMode", typeof(TriggerResistanceMode)),
        ("TriggerSide", typeof(TriggerSide)),
        ("UserNodeRoute", typeof(InputUserNodeRoute)),
    };

    private static string ScriptPath => Path.Combine(PublicApiTests.SnapshotDirectory, "..", "..", "addons", "godot_enhanced_input", "Scripting", "gei.gd");

    /// <summary>PascalCase to UPPER_SNAKE_CASE: ClearOthers → CLEAR_OTHERS, Axis2D → AXIS_2D.</summary>
    public static string Upper(string name)
        => Regex.Replace(name, "(?<=[a-z])(?=[A-Z0-9])|(?<=[A-Z])(?=[A-Z][a-z])|(?<=[A-Z])(?=[0-9])", "_").ToUpperInvariant();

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

    [Fact]
    public void Upper_SplitsWordsAndNumbers()
    {
        Assert.Equal("CLEAR_OTHERS", Upper("ClearOthers"));
        Assert.Equal("AXIS_2D", Upper("Axis2D"));
        Assert.Equal("POSE_3D", Upper("Pose3D"));
        Assert.Equal("KEYBOARD_MOUSE", Upper("KeyboardMouse"));
        Assert.Equal("TRIGGERED", Upper("Triggered"));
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
