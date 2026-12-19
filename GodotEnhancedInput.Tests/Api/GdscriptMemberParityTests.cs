using System.Reflection;
using System.Text;
using Godot;

namespace GodotEnhancedInput.Tests.Api;

/// <summary>
/// The C# and GDScript APIs are one to one (docs/gdscript.md): every public C# member of every class GDScript uses has
/// its snake_case form (a method <c>M</c> is <c>m</c>; a property <c>P</c> is <c>get_p</c>, <c>is_p</c> or <c>has_p</c>,
/// and <c>set_p</c> when it has a public setter), or is listed below as C# only, with why. An <c>[Export]</c> property is a
/// Godot property GDScript already reads and writes by name, and needs no form. A member added later without its form
/// fails here until it gets one or a reason.
/// </summary>
[Collection("Godot")]
public sealed class GdscriptMemberParityTests
{
    internal static readonly Type[] Types =
    {
        typeof(EnhancedInput), typeof(InputUser), typeof(InputFrame), typeof(InputFrameSnapshot), typeof(InputTester),
        typeof(ContextHandle), typeof(HapticHandle), typeof(InputScope), typeof(ActionSubscription), typeof(InjectionHandle), typeof(VirtualControlHandle),
        typeof(InputRoute), typeof(InputDeviceInfo), typeof(InputRouteConflict),
        typeof(InputUserLayouts), typeof(InputUserPrompts), typeof(InputUserControlSchemes), typeof(InputUserView), typeof(InputUserSensors),
        typeof(InputUserRebinding), typeof(InputRebindSession), typeof(InputUserProfiles), typeof(InputUserOwnership),
        typeof(InputUserHaptics), typeof(InputUserRecording), typeof(InputUserDiagnostics),
        typeof(InputUserNode), typeof(InputJoinAdapter), typeof(InputUIAdapter), typeof(EnhancedInputContextNode),
        typeof(TouchControl), typeof(VirtualButton), typeof(VirtualJoystick), typeof(TouchZone), typeof(InputDebugOverlay),
        typeof(InputUserOptions), typeof(InputUserSettings), typeof(RebindCapture),
    };

    // A C# member whose GDScript form has another name than the rule gives.
    private static readonly Dictionary<string, string[]> Renamed = new()
    {
        ["InputUserLayouts.Set"] = new[] { "set_layout" },          // a script method named set hides Object.set
        ["InputUserLayouts.TrySet"] = new[] { "set_layout" },       // set_layout answers false where TrySet does
        ["InputUserOwnership.Get"] = new[] { "get_owner" },         // a script method named get hides Object.get
        ["InputUserPrompts.BBCode"] = new[] { "bbcode", "bbcode_for" },
        ["InputDeviceInfo.IsConnected"] = new[] { "is_device_connected" },   // is_connected is Godot's signal query
        ["InputUser.TrySetRoute"] = new[] { "try_set_route" },
        ["InputUser.Id"] = new[] { "get_id" },                      // the id's string form
        ["RebindCapture.Result"] = new[] { "is_applied" },          // [ScriptBind("is_applied")]: what the rebind did, as GDScript reads it
        ["InputTester.Press"] = new[] { "press_key", "press_mouse", "press_button" },
        ["InputTester.Release"] = new[] { "release_key", "release_mouse", "release_button" },
        ["InputTester.Tap"] = new[] { "tap_key" },
        ["InputScope.Keep"] = new[] { "keep" },
        ["HapticHandle.IsLooping"] = new[] { "is_looping" },
        ["EnhancedInput.GetUser"] = new[] { "get_user" },           // by the id's string form
        ["EnhancedInput.FeedEvent"] = new[] { "feed_event" },
        ["InputRoute.ForDevices"] = new[] { "device_route" },       // on the host: GDScript calls no C# statics
        ["InputRoute.ForWindow"] = new[] { "window_route" },
        ["InputRoute.Manual"] = new[] { "manual_route" },
        ["InputRoute.PollsInputMap"] = new[] { "polls_input_map" },
        ["TouchControl.Editing"] = new[] { "is_editing", "set_editing" },
        ["InputUser.GetTriggerProgress"] = new[] { "get_trigger_progress" },   // the List overload fills a C# list
    };

    // Where the form of a member of the left type lives on the right one.
    private static readonly Dictionary<string, Type> FormsOn = new()
    {
        ["InputRoute.ForDevices"] = typeof(EnhancedInput), ["InputRoute.ForWindow"] = typeof(EnhancedInput), ["InputRoute.Manual"] = typeof(EnhancedInput),
    };

    // C# only, each with why: GDScript reaches the same through another form, or the type cannot cross into GDScript.
    private static readonly Dictionary<string, string> CSharpOnly = new()
    {
        // Generic reads: GDScript has one getter per type (get_bool, get_vector…), has_value and get_read_status.
        ["InputUser.Read"] = "generic", ["InputUser.TryRead"] = "generic", ["InputFrame.Read"] = "generic", ["InputFrame.TryRead"] = "generic",
        ["InputUser.ActionEvent"] = "a C# event; GDScript has the Action* signals and on(…)",
        ["InputUser.SequenceEventRaised"] = "a C# event; GDScript has the SequenceEvent signal",
        ["InputScope.On"] = "takes a C# delegate overload too; covered by on(…)",
        ["InputTester.Captures"] = "covered by get_captures()",
        ["EnhancedInput.Instance"] = "static; GDScript uses the autoload by name",
        ["EnhancedInput.AddBackend"] = "InputBackend is a plain C# class", ["EnhancedInput.RemoveBackend"] = "InputBackend is a plain C# class",
        ["EnhancedInput.Backends"] = "InputBackend is a plain C# class",
        ["EnhancedInput.SetDeviceSkeleton"] = "skeletons come from C#, as for inject",
        ["EnhancedInput.SetDeviceCustom"] = "custom payloads come from C#, as for inject",
        ["InputDeviceInfo.Backend"] = "InputBackend is a plain C# class",
        ["InputDeviceInfo.Layout"] = "InputDeviceLayout is a plain C# class",
        ["InputUserView.PointerRayProjector"] = "a C# delegate; GDScript sets the camera (set_camera) or the overrides",
        ["InputUserProfiles.Current"] = "InputProfile is a plain C# object; GDScript saves, loads and applies profiles by path or name",
        ["InputUserHaptics.Output"] = "IHapticsOutput is a C# interface (tests and tools capture output in C#)",
        ["InputUserRecording.StartReplay"] = "InputRecording is a plain C# object; GDScript replays files (replay_file)",
        ["InputUserDiagnostics.GetModifierMemory"] = "ModifierMemory is a plain C# object",
        ["InputUserDiagnostics.HardwareMonitor"] = "InputChannelMonitor is a plain C# object; GDScript starts and stops it",
        ["InputUserDiagnostics.Profiler"] = "InputProfiler is a plain C# object; GDScript saves its profile (stop_profiling(path))",
        ["InputUserDiagnostics.ReadRaw"] = "SourceKey is a C# struct",
        ["InputUserPrompts.DeviceSwitched"] = "a C# event; GDScript has the InputDeviceChanged signal",
        ["InputUserRebinding.RebindCompleted"] = "a C# event; GDScript gets each result from its call",
    };

    private static string Snake(string pascal)
    {
        var b = new StringBuilder();
        for (int i = 0; i < pascal.Length; i++)
        {
            char c = pascal[i];
            bool boundary = i > 0 && char.IsUpper(c) && (char.IsLower(pascal[i - 1]) || char.IsDigit(pascal[i - 1])
                                                         || (i + 1 < pascal.Length && char.IsLower(pascal[i + 1]) && char.IsUpper(pascal[i - 1])));
            if (boundary) b.Append('_');
            b.Append(char.ToLowerInvariant(c));
        }
        return b.ToString();
    }

    private static string Key(Type type, MemberInfo member) => $"{type.Name}.{member.Name}";

    // The snake_case forms a C# member promises.
    private static IEnumerable<string> FormsOf(Type type, MemberInfo member)
    {
        if (Renamed.TryGetValue(Key(type, member), out var renamed)) return renamed;
        var name = Snake(member.Name);
        if (member is MethodInfo) return new[] { name };
        var property = (PropertyInfo)member;
        var forms = new List<string> { name.StartsWith("is_") || name.StartsWith("has_") || name.StartsWith("can_") ? name : "get_" + name };
        if (property.SetMethod is { IsPublic: true }) forms.Add("set_" + name);
        return forms;
    }

    private static IEnumerable<MemberInfo> CSharpMembers(Type type)
        => type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(m => m is PropertyInfo || m is EventInfo || (m is MethodInfo method && !method.IsSpecialName))
            .Where(m => char.IsUpper(m.Name[0]) && !m.Name.StartsWith("EmitSignal", StringComparison.Ordinal))
            .Where(m => m.GetCustomAttribute<ExportAttribute>() == null)          // a Godot property already
            .Where(m => m is not EventInfo e || !IsSignal(type, e))                // a Godot signal keeps its C# name
            .Where(m => m is not MethodInfo method || !method.IsVirtual || method.GetBaseDefinition() == method)   // Godot virtuals (_Ready…) and overrides
            .Where(m => m is not MethodInfo method || method.IsPublic)
            .Where(m => !(m is MethodInfo { Name: "ToString" or "Equals" or "GetHashCode" or "Dispose" }));

    // A C# event Godot raises as a signal: [Signal] declares its delegate as <Name>EventHandler.
    private static bool IsSignal(Type type, EventInfo e)
        => type.GetNestedType(e.Name + "EventHandler", BindingFlags.Public | BindingFlags.NonPublic) is { } handler
           && handler.GetCustomAttribute<SignalAttribute>() != null;

    [Fact]
    public void EveryCSharpMember_HasItsSnakeCaseForm_OrIsCSharpOnlyForAReason()
    {
        var missing = new List<string>();
        foreach (var type in Types)
            foreach (var member in CSharpMembers(type))
            {
                string key = Key(type, member);
                if (CSharpOnly.ContainsKey(key)) continue;
                var on = FormsOn.TryGetValue(key, out var other) ? other : type;
                var methods = on.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                    .Where(GdscriptValidationTests.IsScriptForm).Select(m => m.Name).ToHashSet();
                foreach (var form in FormsOf(type, member))
                    if (!methods.Contains(form)) missing.Add($"{key}: {form}");
            }
        Assert.Empty(missing.Distinct());
    }

    [Fact]
    public void TheBaselineNamesMembersThatExist()
    {
        foreach (var key in CSharpOnly.Keys.Concat(Renamed.Keys))
        {
            var parts = key.Split('.');
            var type = Types.Single(t => t.Name == parts[0]);
            Assert.True(type.GetMember(parts[1], BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static).Length > 0, $"{key} is gone: update the baseline");
        }
    }

    // Gameplay-tier classes a game never holds, with why (recovered with the test below from archived PR 100, 539edd36).
    private static readonly Dictionary<Type, string> NotInTypes = new()
    {
        [typeof(RuleScope)] = "the scope a rule expression runs in: its snake_case functions are the rule language itself, and a game is never handed one",
    };

    // Gameplay-tier classes a game holds whose script forms are the owner's to decide (Step 8 report): left out of Types
    // until then, so that no reason is invented for them here. Any other class still fails the test below.
    private static readonly Dictionary<Type, string> AwaitingDecision = new()
    {
        [typeof(TouchLayoutRoot)] = "Apply, Capture, Controls and HandleEditEvent have no script form ([IgnoreMember]): GDScript cannot capture an edited layout",
    };

    // Every Gameplay-tier class a game holds at run time is checked here, or is in NotInTypes with why (Step 8: recovered
    // from archived PR 100; it checks the approved tiers as they are and adds no type).
    [Fact]
    public void Types_NameEveryGameplayClassAGameHolds()
    {
        var listed = Types.ToHashSet();
        var missing = typeof(EnhancedInput).Assembly.GetTypes()
            .Where(t => t.IsPublic && !t.IsAbstract && typeof(GodotObject).IsAssignableFrom(t) && !typeof(Resource).IsAssignableFrom(t))
            .Where(t => ApiTiers.Of(t) == ApiTier.Gameplay && t.GetCustomAttributes<ScriptPathAttribute>(inherit: false).Any())
            .Where(t => !listed.Contains(t) && !NotInTypes.ContainsKey(t) && !AwaitingDecision.ContainsKey(t))
            .Select(t => t.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
        Assert.Empty(missing);
        Assert.Empty(NotInTypes.Keys.Concat(AwaitingDecision.Keys).Where(listed.Contains).Select(t => t.Name));
    }

    // GDScript tells overloads apart only by their number of arguments: a snake_case name has one signature.
    [Fact]
    public void NoSnakeCaseForm_IsOverloaded()
    {
        var overloaded = Types.SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => !m.IsSpecialName && char.IsLower(m.Name[0]))
                .GroupBy(m => m.Name).Where(g => g.Count() > 1).Select(g => $"{t.Name}.{g.Key}"))
            .ToList();
        Assert.Empty(overloaded);
    }
}
