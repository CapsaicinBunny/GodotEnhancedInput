using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;

namespace GodotEnhancedInput.Tests.Step9Probe;

// Step 9 diagnostic (scratch branch only, never on recovery/alpha-6; issue #165). Walks the managed object graph from
// given roots and from the static fields of the plugin's and Godot's assemblies, and adds up, per field path, how many
// entries the collections and delegates found there hold. Snapshots taken at checkpoints are compared to show which
// path grows. Writes test-results/lifecycle-census.txt in CI.
internal sealed class CollectionCensus
{
    private const int MaxNodes = 400_000;
    private const int MaxElementsPerCollection = 4_000;

    private readonly List<(string Label, Dictionary<string, (long Instances, long Entries)> Sizes, string Gc, int Nodes)> _snapshots = new();

    private static readonly string[] AssemblyPrefixes = { "GodotEnhancedInput", "GodotSharp", "Godot", "twodog" };

    public void Take(string label, params (string Name, object Root)[] roots)
    {
        var sizes = new Dictionary<string, (long, long)>();
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var queue = new Queue<(object Value, string Path)>();
        foreach (var (name, root) in roots) if (root != null) queue.Enqueue((root, name));
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            string assemblyName = assembly.GetName().Name ?? string.Empty;
            if (!AssemblyPrefixes.Any(p => assemblyName.StartsWith(p, StringComparison.Ordinal))) continue;
            Type[] types;
            try { types = assembly.GetTypes(); }
            catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray()!; }
            foreach (var type in types)
            {
                if (type.ContainsGenericParameters) continue;
                foreach (var field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (field.FieldType.IsPrimitive || field.IsLiteral) continue;
                    object value;
                    try { value = field.GetValue(null); }
                    catch (Exception) { continue; }
                    if (value != null) queue.Enqueue((value, $"static {type.FullName}.{field.Name}"));
                }
            }
        }
        int nodes = 0;
        while (queue.Count > 0 && nodes < MaxNodes)
        {
            var (value, path) = queue.Dequeue();
            var type = value.GetType();
            if (value is string || value is Type || value is MemberInfo || value is Assembly || value is Module || type.IsPointer) continue;
            if (!type.IsValueType && !seen.Add(value)) continue;
            nodes++;
            long entries = -1;
            if (value is Delegate d) entries = d.GetInvocationList().Length;
            else if (value is Array array) entries = array.Length;
            else if (value is ICollection collection) entries = collection.Count;
            if (entries >= 0)
            {
                sizes.TryGetValue(path, out var s);
                sizes[path] = (s.Item1 + 1, s.Item2 + entries);
            }
            if (value is Delegate del)
            {
                foreach (var one in del.GetInvocationList())
                    if (one.Target != null) queue.Enqueue((one.Target, path + ".target"));
                continue;
            }
            if (value is IEnumerable sequence && value is not string && (value is ICollection || value is Array))
            {
                if (value is Array a && a.GetType().GetElementType() is { IsPrimitive: true }) continue;
                int n = 0;
                try
                {
                    foreach (var element in sequence)
                    {
                        if (++n > MaxElementsPerCollection) break;
                        if (element != null) queue.Enqueue((element, path + "[]"));
                    }
                }
                catch (Exception) { }
                if (type.Namespace?.StartsWith("System", StringComparison.Ordinal) == true) continue;
            }
            for (var t = type; t != null && t != typeof(object); t = t.BaseType)
            {
                foreach (var field in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (field.FieldType.IsPrimitive || field.FieldType.IsEnum || field.FieldType.IsPointer) continue;
                    object child;
                    try { child = field.GetValue(value); }
                    catch (Exception) { continue; }
                    if (child != null) queue.Enqueue((child, $"{path}.{field.Name}"));
                }
            }
        }
        var info = GC.GetGCMemoryInfo(GCKind.Any);
        string gc = $"heap={info.HeapSizeBytes} fragmented={info.FragmentedBytes} committed={info.TotalCommittedBytes} pinned={info.PinnedObjectsCount} finalizationPending={info.FinalizationPendingCount} " +
                    $"gen0={info.GenerationInfo[0].SizeAfterBytes} gen1={info.GenerationInfo[1].SizeAfterBytes} gen2={info.GenerationInfo[2].SizeAfterBytes} loh={info.GenerationInfo[3].SizeAfterBytes} poh={info.GenerationInfo[4].SizeAfterBytes} " +
                    $"totalMemory={GC.GetTotalMemory(false)} queueLeft={queue.Count}";
        // Only the first snapshot is kept whole; later ones keep what differs from it, so the census itself retains
        // next to nothing between checkpoints (a whole snapshot is over a megabyte).
        if (_snapshots.Count > 0)
        {
            var first = _snapshots[0].Sizes;
            var changed = new Dictionary<string, (long, long)>();
            foreach (var pair in sizes)
                if (!first.TryGetValue(pair.Key, out var f) || f != pair.Value) changed[pair.Key] = pair.Value;
            foreach (var key in first.Keys)
                if (!sizes.ContainsKey(key)) changed[key] = (0, 0);
            sizes = changed;
        }
        _snapshots.Add((label, sizes, gc, nodes));
    }

    public string Report()
    {
        var text = new StringBuilder();
        foreach (var s in _snapshots) text.Append("CHECKPOINT ").Append(s.Label).Append(" nodes=").Append(s.Nodes).Append(' ').AppendLine(s.Gc);
        if (_snapshots.Count < 2) return text.ToString();
        var first = _snapshots[0].Sizes;
        var last = new Dictionary<string, (long Instances, long Entries)>(first);
        foreach (var pair in _snapshots[^1].Sizes) last[pair.Key] = pair.Value;
        var paths = first.Keys.Union(last.Keys)
            .Select(p => (Path: p, Growth: (last.TryGetValue(p, out var l) ? l.Entries : 0) - (first.TryGetValue(p, out var f) ? f.Entries : 0),
                          InstanceGrowth: (last.TryGetValue(p, out var l2) ? l2.Instances : 0) - (first.TryGetValue(p, out var f2) ? f2.Instances : 0)))
            .Where(p => p.Growth != 0 || p.InstanceGrowth != 0)
            .OrderByDescending(p => Math.Abs(p.Growth) + Math.Abs(p.InstanceGrowth))
            .Take(60);
        foreach (var p in paths)
        {
            text.Append("GROWTH entries ").Append(p.Growth).Append(" instances ").Append(p.InstanceGrowth).Append(' ').Append(p.Path).Append(" :");
            foreach (var s in _snapshots)
                text.Append(' ').Append(s.Sizes.TryGetValue(p.Path, out var v) ? $"{v.Instances}/{v.Entries}" : first.TryGetValue(p.Path, out var u) ? $"{u.Instances}/{u.Entries}" : "-");
            text.AppendLine();
        }
        return text.ToString();
    }

    public static void Write(string fileName, string report)
    {
        Console.WriteLine(report);
        string workspace = Environment.GetEnvironmentVariable("GITHUB_WORKSPACE");
        string dir = string.IsNullOrEmpty(workspace) ? Path.GetTempPath() : Path.Combine(workspace, "test-results");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, fileName), report);
    }
}
