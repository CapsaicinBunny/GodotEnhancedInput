using System.Collections;
using System.Reflection;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// Resource state stays bounded across repeated lifecycle operations (Step 8, item C): a host that creates a user,
/// pushes and pops contexts, plays input, records, connects and disconnects a pad and closes the user, again and again,
/// ends each cycle where it started. Checked three ways:
/// <list type="bullet">
/// <item>every closed user's runtime, state and recording, and the context handle it never released, can be collected
/// (each lifecycle leaves nothing of its own behind);</item>
/// <item>Godot's live object count does not grow;</item>
/// <item>no retained collection or event subscription of the host or the plugin grows with the number of cycles (see
/// <see cref="RetainedCollections"/>).</item>
/// </list>
/// The process's managed memory is not measured here: at this test's place in the full suite the process can hold
/// hundreds of megabytes left by earlier tests, which rise and fall on their own (issue #165, macOS). The whole-process
/// measurement is <see cref="LifecycleMemoryDiagnostic"/>, run in a fresh process.
/// </summary>
[Collection("Godot")]
public sealed class LifecycleBoundsTests
{
    // What one lifecycle made that must not outlive it.
    internal readonly record struct Leftovers(WeakReference Runtime, WeakReference State, WeakReference Recording, WeakReference Handle);

    internal static Leftovers Cycle(EnhancedInput host, EnhancedInputMappingContext gameplay, EnhancedInputMappingContext menu, EnhancedInputAction jump)
    {
        host.NotifyJoypadConnection(1, true, "guid-cycle", "serial-cycle", "cycle pad");
        var user = host.CreateUser(InputRoute.ForDevices(host.GetJoypadDevice(1)));
        var handle = user.PushContext(gameplay);   // never released: closing the user ends it
        InputRecording recording;
        using (user.PushContext(menu, 10))
        {
            user.Recording.Start();
            user.Feed(Rig.KeyEvent(Key.Space, true));
            host.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true, Device = 1 });
            host.Tick(Rig.Dt);
            user.On(jump, ActionEvents.Completed, _ => { });
            host.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = false, Device = 1 });
            user.Feed(Rig.KeyEvent(Key.Space, false));
            host.Tick(Rig.Dt);
            recording = user.Recording.Stop();
        }
        var state = user.State;
        var runtime = state.Runtime;
        host.NotifyJoypadConnection(1, false);
        host.Tick(Rig.Dt);
        user.Close();
        host.Tick(Rig.Dt);
        Assert.NotNull(runtime);
        Assert.NotNull(recording);
        return new Leftovers(new WeakReference(runtime), new WeakReference(state), new WeakReference(recording), new WeakReference(handle));
    }

    internal static (EnhancedInputMappingContext Gameplay, EnhancedInputMappingContext Menu, EnhancedInputAction Jump) Configuration()
    {
        var jump = Make.Action("jump");
        var confirm = Make.Action("confirm");
        var gameplay = Make.Context("gameplay", Make.Bind(jump, Key.Space), Make.Bind(jump, InputSource.ForJoyButton(JoyButton.A)));
        var menu = Make.Context("menu", Make.Bind(confirm, Key.Space));
        return (gameplay, menu, jump);
    }

    [Fact]
    public void ManyUserLifecycles_LeaveNothingBehind()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var (gameplay, menu, jump) = Configuration();
            for (int i = 0; i < 20; i++) Cycle(host, gameplay, menu, jump);   // warm-up: caches, pools, JIT
            Assert.Empty(host.Users);
            // Part of the warm-up: reading every static field runs the type initializers that have not run yet, and
            // some make Godot objects (defaults) that then live on. They are made before the object count is taken.
            RetainedCollections.Take(host);

            var leftovers = new List<Leftovers>();
            var checkpoints = new List<(int Cycles, RetainedCollections.Snapshot Snapshot)>();
            long objects = 0;
            for (int done = 0; done < 2_000; done++)
            {
                var left = Cycle(host, gameplay, menu, jump);
                if (leftovers.Count < 200) leftovers.Add(left);
                if ((done + 1) % 200 != 0) continue;
                Collect();
                if (done + 1 == 200) objects = Objects();   // right after a collection: a C# wrapper keeps its Godot object until then
                checkpoints.Add((done + 1, RetainedCollections.Take(host)));
            }

            Assert.Empty(host.Users);
            Collect();
            // Every check is reported, not only the first that fails: a leak usually shows in more than one.
            var failures = new List<string>();
            int kept = leftovers.Count(l => l.Runtime.IsAlive || l.State.IsAlive || l.Recording.IsAlive || l.Handle.IsAlive);
            if (kept > 0) failures.Add($"{kept} of {leftovers.Count} closed users left their runtime, state, recording or context handle alive");
            long objectGrowth = Objects() - objects;
            if (objectGrowth > 0) failures.Add($"{objectGrowth} more Godot objects after 1,800 more lifecycles");
            if (RetainedCollections.Growth(checkpoints) is { } growth) failures.Add(growth);
            Assert.True(failures.Count == 0, string.Join("\n", failures));
        }
        finally { host.Free(); }
    }

    internal static long Objects() => (long)Performance.GetMonitor(Performance.Monitor.ObjectCount);

    internal static void Collect()
    {
        for (int i = 0; i < 3; i++)
        {
            System.GC.Collect();
            System.GC.WaitForPendingFinalizers();
        }
    }

    /// <summary>
    /// What the host and the plugin hold on to, by retention path: every collection (its entries and, for the
    /// framework's collections, the length of the arrays it keeps), every delegate (its subscribers) and every Godot
    /// signal of the host (its connections), reached from the host and from the static fields of the plugin's
    /// assembly. Each object is visited once (reference identity), so a cycle or a shared list is not counted twice.
    /// A path is named by the field that holds it (declaring type and field name; "element of" its collection; the
    /// holder's path for a field of a framework type), not by the route the walk took, so it does not depend on the
    /// order collections enumerate in. Static fields of generic types and native (Godot-side) state are not walked.
    /// </summary>
    internal static class RetainedCollections
    {
        private const int MaxObjects = 2_000_000;

        // Growth past the slack that is still there at the end counts: a lifecycle that retains one entry adds 1,000
        // entries between the first five checkpoints and the last.
        private const long EntrySlack = 8;
        private const long InstanceSlack = 2;

        internal sealed record Snapshot(Dictionary<string, (long Instances, long Entries)> Sizes, Dictionary<string, string> Routes);

        internal static Snapshot Take(EnhancedInput host)
        {
            var sizes = new Dictionary<string, (long Instances, long Entries)>();
            var routes = new Dictionary<string, string>();
            var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
            var nodes = new List<(int Parent, string Label)>();
            var queue = new Queue<(object Value, string Key, int Node)>();

            void Enqueue(object value, string key, int parent, string label)
            {
                if (value == null || value is string || value is Type || value is MemberInfo || value is Assembly || value is Module || value is Pointer) return;
                nodes.Add((parent, label));
                queue.Enqueue((value, key, nodes.Count - 1));
            }
            void Add(string key, long entries, int node)
            {
                sizes.TryGetValue(key, out var size);
                sizes[key] = (size.Instances + 1, size.Entries + entries);
                if (!routes.ContainsKey(key)) routes[key] = Route(nodes, node);
            }

            Enqueue(host, "host", -1, "host");
            foreach (var type in typeof(EnhancedInput).Assembly.GetTypes())
            {
                if (type.ContainsGenericParameters) continue;
                foreach (var field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (field.IsLiteral || Skipped(field.FieldType)) continue;
                    Enqueue(field.GetValue(null), $"static {type.FullName}.{field.Name}", -1, $"static {type.FullName}.{field.Name}");
                }
            }
            foreach (var signal in host.GetSignalList())
            {
                string name = signal["name"].AsString();
                nodes.Add((-1, $"host signal {name}"));
                Add($"host signal {name} (connections)", host.GetSignalConnectionList(name).Count, nodes.Count - 1);
            }

            int visited = 0;
            while (queue.Count > 0)
            {
                var (value, key, node) = queue.Dequeue();
                var type = value.GetType();
                if (!type.IsValueType && !seen.Add(value)) continue;
                Assert.True(++visited <= MaxObjects, $"the walk of what the host and the plugin hold passed {MaxObjects} objects");
                if (value is Delegate handlers)
                {
                    var list = handlers.GetInvocationList();
                    Add($"{key} (subscribers)", list.Length, node);
                    foreach (var one in list) Enqueue(one.Target, $"handler of {key}", node, "target");
                    continue;
                }
                if (value is Array array)
                {
                    Add(key, array.Length, node);
                    if (!Skipped(type.GetElementType()))
                        foreach (var element in array) Enqueue(element, $"element of {key}", node, "[]");
                    continue;
                }
                if (value is IEnumerable sequence && type.GetProperty("Count", BindingFlags.Public | BindingFlags.Instance) is { } count && count.PropertyType == typeof(int)
                    && count.GetIndexParameters().Length == 0)
                {
                    Add(key, (int)count.GetValue(value), node);
                    if (type.Namespace?.StartsWith("System", StringComparison.Ordinal) == true)
                    {
                        // A framework collection: its entries by enumeration, and what it keeps allocated (capacity).
                        long kept = 0;
                        foreach (var field in Fields(type))
                            if (field.FieldType.IsArray && field.GetValue(value) is Array buffer) kept += buffer.Length;
                        Add($"{key} (capacity)", kept, node);
                        foreach (var element in sequence) Enqueue(element, $"element of {key}", node, "[]");
                        continue;
                    }
                }
                foreach (var field in Fields(type))
                {
                    if (Skipped(field.FieldType)) continue;
                    // A plugin or Godot type's field is its own path; a framework type's (a KeyValuePair, a tuple, a
                    // Lazy) belongs to the path that holds it, so the values of two dictionaries stay apart.
                    var declaring = field.DeclaringType!;
                    string childKey = declaring.Namespace?.StartsWith("System", StringComparison.Ordinal) == true
                        ? $"{key}.{field.Name}" : $"{declaring.Name}.{field.Name}";
                    Enqueue(field.GetValue(value), childKey, node, field.Name);
                }
            }
            return new Snapshot(sizes, routes);
        }

        // Null when nothing grows; else every growing path, with its sizes at each checkpoint and how it is reached.
        // A path grows when, at the last checkpoint, it holds more entries or instances than at any checkpoint of the
        // first half (plus a small slack): a cache that fills up and stops does not, state kept per lifecycle does.
        // Each path is judged on its own, so one that shrinks cannot hide another that grows.
        internal static string Growth(List<(int Cycles, Snapshot Snapshot)> checkpoints)
        {
            int half = checkpoints.Count / 2;
            var last = checkpoints[^1].Snapshot;
            var keys = checkpoints.SelectMany(c => c.Snapshot.Sizes.Keys).Distinct();
            var growing = new List<(int Depth, string Line)>();
            foreach (var key in keys.OrderBy(k => k, StringComparer.Ordinal))
            {
                (long Instances, long Entries) Size(Snapshot s) => s.Sizes.TryGetValue(key, out var size) ? size : (0, 0);
                long earlyEntries = checkpoints.Take(half).Max(c => Size(c.Snapshot).Entries);
                long earlyInstances = checkpoints.Take(half).Max(c => Size(c.Snapshot).Instances);
                var end = Size(last);
                if (end.Entries <= earlyEntries + EntrySlack && end.Instances <= earlyInstances + InstanceSlack) continue;
                string series = string.Join(", ", checkpoints.Select(c => $"{c.Cycles}: {Size(c.Snapshot).Instances}/{Size(c.Snapshot).Entries}"));
                string route = last.Routes.TryGetValue(key, out var r) ? r : checkpoints.Select(c => c.Snapshot.Routes.GetValueOrDefault(key)).LastOrDefault(x => x != null);
                growing.Add((route?.Count(c => c is '.' or '[') ?? int.MaxValue, $"- {key}: instances/entries by cycles {series}; reached as {route}"));
            }
            return growing.Count == 0 ? null
                : $"{growing.Count} retained collection(s) or subscription(s) grew from the first {half * 200} cycles to {checkpoints[^1].Cycles}, nearest the host or a static field first:\n"
                  + string.Join("\n", growing.OrderBy(g => g.Depth).Select(g => g.Line));
        }

        private static bool Skipped(Type type) => type.IsPrimitive || type.IsEnum || type.IsPointer || type == typeof(string) || type == typeof(decimal);

        private static IEnumerable<FieldInfo> Fields(Type type)
        {
            for (var t = type; t != null && t != typeof(object); t = t.BaseType)
                foreach (var field in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    yield return field;
        }

        private static string Route(List<(int Parent, string Label)> nodes, int node)
        {
            var labels = new List<string>();
            for (int n = node; n >= 0 && labels.Count < 40; n = nodes[n].Parent) labels.Add(nodes[n].Label);
            labels.Reverse();
            return string.Join(".", labels).Replace(".[]", "[]", StringComparison.Ordinal);
        }
    }
}
