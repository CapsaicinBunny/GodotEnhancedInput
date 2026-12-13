using System.Reflection;
using Godot;

namespace GodotEnhancedInput.Tests.Api;

/// <summary>
/// Godot registers every public method of a C# script class whose types it can marshal, so a script can call the
/// PascalCase methods of the plugin's resources and nodes too (<c>binding.Deadzone(0.2)</c>), not only the snake_case
/// forms of the [ScriptApi] types. Those calls are outside every script check: ScriptSurface.txt, the generator's
/// classification and the hostile-argument sweep (GdscriptValidationTests) cover only [ScriptApi] types and snake_case
/// names. Found by the API and metadata foundations audit; this test shows what that leaves open: such a method called
/// from GDScript with a null argument lets a C# exception escape into the script.
/// </summary>
[Collection("Godot")]
public sealed class ScriptReachablePublicMethodTests
{
    private const string CallerSource = """
        extends RefCounted

        func invoke(target, method: String, args: Array):
            return target.callv(method, args)
        """;

    /// <summary>The PascalCase methods Godot registers (its generated MethodName names them) on shipped classes outside the script surface.</summary>
    internal static List<(Type Type, MethodInfo Method)> Reachable()
    {
        var surface = File.ReadAllLines(Path.Combine(PublicApiTests.SnapshotDirectory, "ScriptSurface.txt"))
            .Where(l => !l.StartsWith('#')).Select(l => l.Split('.')[0]).ToHashSet(StringComparer.Ordinal);
        var found = new List<(Type, MethodInfo)>();
        foreach (var t in typeof(EnhancedInput).Assembly.GetTypes()
                     .Where(t => t.IsPublic && !t.IsAbstract && typeof(GodotObject).IsAssignableFrom(t) && !surface.Contains(t.Name))
                     .Where(t => t.GetCustomAttributes<ScriptPathAttribute>(false).Any(s => !s.Path.Contains("/Editor/") && !s.Path.Contains("_demo/") && !s.Path.StartsWith("res://samples/")))
                     .OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            var bound = t.GetNestedType("MethodName", BindingFlags.Public | BindingFlags.NonPublic)?
                .GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Select(f => f.Name).ToHashSet(StringComparer.Ordinal) ?? new HashSet<string>();
            foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                         .Where(m => !m.IsSpecialName && !m.IsGenericMethod && char.IsUpper(m.Name[0]) && m.DeclaringType!.Assembly == t.Assembly)
                         .Where(m => bound.Contains(m.Name) || m.DeclaringType != t)
                         .OrderBy(m => m.Name, StringComparer.Ordinal))
                found.Add((t, m));
        }
        return found;
    }

    [Fact]
    public void NoScriptReachablePublicMethod_LetsAnExceptionEscapeIntoGDScript()
    {
        var script = new GDScript { SourceCode = CallerSource };
        Assert.Equal(Error.Ok, script.Reload());
        using var caller = (RefCounted)script.New().AsGodotObject();
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        var escaped = new List<string>();
        int called = 0;
        try
        {
            foreach (var (type, method) in Reachable())
            {
                if (method.GetParameters().Length == 0) continue;   // nothing hostile to pass
                GodotObject target;
                try { target = (GodotObject)Activator.CreateInstance(type)!; }
                catch (Exception) { continue; }
                try
                {
                    var args = new Godot.Collections.Array(method.GetParameters().Select(_ => default(Variant)));
                    log.Clear();
                    using var result = caller.Call("invoke", target, method.Name, args);
                    called++;
                    foreach (var e in log.Entries.Where(e => e.OnMainThread && GdscriptValidationTests.IsEscapedException(e)))
                        escaped.Add($"{type.Name}.{method.Name}: {e.Message.Split('\n')[0].Trim()}");
                }
                finally
                {
                    if (target is Node node) node.Free();
                }
            }
        }
        finally { OS.RemoveLogger(log); }
        escaped = escaped.Distinct().ToList();
        Assert.True(called > 0, "no reachable method was called");
        Assert.True(escaped.Count == 0, $"{escaped.Count} of {called} script-reachable PascalCase methods let an exception escape into GDScript when given null:\n" + string.Join("\n", escaped));
    }
}
