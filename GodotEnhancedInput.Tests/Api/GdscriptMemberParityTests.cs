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
        typeof(InputRoute), typeof(InputDeviceInfo), typeof(InputRouteConflict), typeof(InputUserOptions),
        typeof(InputUserLayouts), typeof(InputUserPrompts), typeof(InputUserControlSchemes), typeof(InputUserSettings), typeof(InputUserView), typeof(InputUserSensors),
        typeof(InputUserRebinding), typeof(InputRebindSession), typeof(RebindCapture), typeof(InputUserProfiles), typeof(InputUserOwnership),
        typeof(InputUserHaptics), typeof(InputUserRecording), typeof(InputUserDiagnostics),
        typeof(InputUserNode), typeof(InputJoinAdapter), typeof(InputUIAdapter), typeof(EnhancedInputContextNode),
        typeof(TouchControl), typeof(VirtualButton), typeof(VirtualJoystick), typeof(TouchZone), typeof(TouchLayoutRoot), typeof(InputDebugOverlay),
    };

    // The Gameplay-tier Godot classes a game can hold that are not in Types, each with why (every other one must be in
    // Types). Resources are authored data: a script makes one with new() and sets its exported properties, and the
    // runtime evaluates it; their C# methods are builders, factories and the pipeline's own evaluation.
    private static readonly Dictionary<Type, string> NotInTypes = new()
    {
        [typeof(RuleScope)] = "the scope a rule expression runs in: its snake_case functions are the rule language itself, and a game is never handed one",
    };

    // A C# member whose GDScript form has another name than the rule gives: what tools/BindingGenerator recorded in
    // docs/bindings/gdscript.json (each script method names the C# member it forwards to), plus the statics of
    // InputRoute, whose forms live on the host (FormsOn).
    private static Dictionary<string, string[]> Renamed => Manifest.Value.Renamed;

    private static readonly Lazy<(Dictionary<string, string[]> Renamed, Dictionary<string, string> CSharpOnly)> Manifest = new(() =>
    {
        var path = Path.Combine(PublicApiTests.SnapshotDirectory, "..", "..", "docs", "bindings", "gdscript.json");
        using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
        var renamed = new Dictionary<string, List<string>>();
        var only = new Dictionary<string, string>();
        foreach (var type in json.RootElement.GetProperty("types").EnumerateArray())
        {
            string name = type.GetProperty("name").GetString();
            var csharp = typeof(EnhancedInput).Assembly.GetType("GodotEnhancedInput." + name);
            foreach (var method in type.GetProperty("methods").EnumerateArray())
                // A member of another type (the host's device_route forwards to InputRoute.ForDevices) is FormsOn's.
                if (method.TryGetProperty("member", out var members))
                    foreach (var member in members.GetString().Split(", "))   // "Set, TrySet": one method for both
                    {
                        if (csharp?.GetMember(member).Length is not > 0) continue;
                        string key = $"{name}.{member}";
                        if (!renamed.TryGetValue(key, out var forms)) renamed[key] = forms = new List<string>();
                        forms.Add(method.GetProperty("name").GetString());
                    }
            foreach (var entry in type.GetProperty("csharpOnly").EnumerateArray())
                only[$"{name}.{entry.GetProperty("member").GetString()}"] = entry.GetProperty("reason").GetString();
        }
        renamed["InputRoute.ForDevices"] = new() { "device_route" };
        renamed["InputRoute.ForWindow"] = new() { "window_route" };
        renamed["InputRoute.Manual"] = new() { "manual_route" };
        return (renamed.ToDictionary(e => e.Key, e => e.Value.ToArray()), only);
    });

    // Where the form of a member of the left type lives on the right one.
    private static readonly Dictionary<string, Type> FormsOn = new()
    {
        ["InputRoute.ForDevices"] = typeof(EnhancedInput), ["InputRoute.ForWindow"] = typeof(EnhancedInput), ["InputRoute.Manual"] = typeof(EnhancedInput),
    };

    /// <summary>
    /// C# only, each with the GDScript route to the same capability: the member cannot cross into GDScript (a C#
    /// event, a delegate, a C# struct, a type user code implements in C#). The list is ScriptBindings.cs's
    /// [ScriptIgnore] entries, as the binding generator records them in docs/bindings/gdscript.json; docs/gdscript.md's
    /// "C# only" section names every one (<see cref="TheDocs_NameEveryCSharpOnlyMember"/>).
    /// </summary>
    internal static Dictionary<string, string> CSharpOnly => Manifest.Value.CSharpOnly;

    // The section of docs/gdscript.md that names the C# only members.
    private const string CSharpOnlySection = "## C# only";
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
                var methods = on.GetMethods(BindingFlags.Public | BindingFlags.Instance).Select(m => m.Name)
                    .Concat(on.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name)).ToHashSet();   // user.process, user.layouts…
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
            var type = typeof(EnhancedInput).Assembly.GetTypes().Single(t => t.IsPublic && t.Name == parts[0]);
            Assert.True(type.GetMember(parts[1], BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static).Length > 0, $"{key} is gone: regenerate the bindings");
        }
    }

    // Every Gameplay-tier class a game holds at run time is checked here, or is in NotInTypes with why.
    [Fact]
    public void Types_NameEveryGameplayClassAGameHolds()
    {
        var listed = Types.ToHashSet();
        var missing = typeof(EnhancedInput).Assembly.GetTypes()
            .Where(t => t.IsPublic && !t.IsAbstract && typeof(GodotObject).IsAssignableFrom(t) && !typeof(Resource).IsAssignableFrom(t))
            .Where(t => ApiTiers.Of(t) == ApiTier.Gameplay && t.GetCustomAttributes<ScriptPathAttribute>(inherit: false).Any())
            .Where(t => !listed.Contains(t) && !NotInTypes.ContainsKey(t))
            .Select(t => t.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
        Assert.Empty(missing);
        Assert.Empty(NotInTypes.Keys.Where(listed.Contains).Select(t => t.Name));
    }

    // The exceptions are a documented list: docs/gdscript.md's "C# only" section names each C# only member (as
    // `Type.Member` in its first column) and no other.
    [Fact]
    public void TheDocs_NameEveryCSharpOnlyMember()
    {
        var docs = File.ReadAllText(Path.Combine(PublicApiTests.SnapshotDirectory, "..", "..", "docs", "gdscript.md")).Replace("\r", "");
        int start = docs.IndexOf("\n" + CSharpOnlySection + "\n", StringComparison.Ordinal);
        Assert.True(start >= 0, $"docs/gdscript.md has no \"{CSharpOnlySection}\" section");
        var section = docs[(start + CSharpOnlySection.Length + 2)..];
        int next = section.IndexOf("\n#", StringComparison.Ordinal);
        if (next >= 0) section = section[..next];
        var named = System.Text.RegularExpressions.Regex.Matches(section, @"^\|\s*`([A-Z][A-Za-z]*\.[A-Z][A-Za-z]*)`", System.Text.RegularExpressions.RegexOptions.Multiline)
            .Select(m => m.Groups[1].Value).ToList();
        Assert.Empty(named.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key));
        Assert.Empty(CSharpOnly.Keys.Except(named).Order(StringComparer.Ordinal));   // C# only, but not on the page
        Assert.Empty(named.Except(CSharpOnly.Keys).Order(StringComparer.Ordinal));   // on the page, but not C# only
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
