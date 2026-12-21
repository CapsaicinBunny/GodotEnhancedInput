#if TOOLS
using System;
using System.Text;
using Godot;
using GodotEnhancedInput;

/// <summary>Issue 180 probe: an editor-tool host with users and a join adapter, kept across C# reloads.</summary>
[Tool]
public partial class ToolHostProbe : Node
{
    // A new value in every load of the assembly: tells the driver a reload happened.
    private static readonly string AssemblyStamp = Guid.NewGuid().ToString("N").Substring(0, 8);

    // Godot-typed fields: the reload saves and restores these (generated SaveGodotObjectData).
    private EnhancedInput _host;
    private InputUser _user1;
    private InputUser _user2;
    private InputJoinAdapter _join;
    private int _closedSignals;
    private int _joinedSignals;
    private string _lastError = "";

    /// <summary>DIAGNOSTIC ONLY: runs every pending .NET finalizer now, on the main thread's request, so a following
    /// reload starts with none outstanding. Used to test a hypothesis, never as a fix.</summary>
    // DIAGNOSTIC ONLY: leaves n InputSource objects to the .NET finalizer, like main's throwaway sources did.
    public string MakeGarbage(int n)
    {
        for (int i = 0; i < n; i++) _ = new GodotEnhancedInput.InputSource();
        return $"left {n} InputSource objects to the finalizer";
    }

    // DIAGNOSTIC ONLY: one collection, NOT waiting for finalizers, so whatever is unreachable now is finalized while the editor quits.
    public string CollectNoWait()
    {
        GC.Collect();
        return "collected gen2, finalizers not awaited";
    }

    // The probe's own script reads release their Variant at once, so the probe leaves no script reference to the
    // .NET finalizer (it would otherwise add holders to the editor-quit measurements).
    private static string ScriptPathOf(GodotObject o)
    {
        using var v = o.GetScript();
        return (v.Obj as Script)?.ResourcePath;
    }

    public string DrainFinalizers()
    {
        long before = GC.GetTotalMemory(false);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        return $"ms={sw.ElapsedMilliseconds} bytes_before={before} bytes_after={GC.GetTotalMemory(false)}";
    }

    public string GetStamp() => AssemblyStamp;

    public void Start(int users, bool join)
    {
        _host = new EnhancedInput { Name = "ProbeHost", ProcessMode = ProcessModeEnum.Always };
        AddChild(_host);
        _user1 = users >= 1 ? _host.CreateUser(InputRoute.ForWindow(GetWindow()).Shared()) : null;
        _user2 = users >= 2 ? _host.CreateUser(InputRoute.ForWindow(GetWindow()).Shared()) : null;
        if (_user1 != null) _user1.Closed += OnClosed;
        if (_user2 != null) _user2.Closed += OnClosed;
        if (join)
        {
            _join = new InputJoinAdapter { Name = "ProbeJoin", Host = _host };
            _join.UserJoined += OnJoined;
            AddChild(_join);
        }
    }

    private void OnClosed() => _closedSignals++;
    private void OnJoined(InputUser user, InputDeviceInfo device) => _joinedSignals++;

    /// <summary>Simulates a press on an unclaimed pad through the host's own event path.</summary>
    public void PressPad(int pad)
    {
        if (_host == null || !IsInstanceValid(_host)) return;
        try
        {
            var known = _host.GetJoypadDevice(pad);
            if (known == null || !known.IsDeviceConnected) _host.NotifyJoypadConnection(pad, true, "e180-guid-" + pad);
            using var press = new InputEventJoypadButton { Device = pad, ButtonIndex = JoyButton.A, Pressed = true };
            _host._Input(press);
            using var release = new InputEventJoypadButton { Device = pad, ButtonIndex = JoyButton.A, Pressed = false };
            _host._Input(release);
        }
        catch (Exception e) { _lastError = e.GetType().Name + ": " + e.Message; }
    }

    /// <summary>Emits Godot's own joy_connection_changed, as a hotplug does: reaches only live connections.</summary>
    public void Hotplug(int pad, bool connected)
    {
        try { Input.Singleton.EmitSignal(Input.SignalName.JoyConnectionChanged, pad, connected); }
        catch (Exception e) { _lastError = e.GetType().Name + ": " + e.Message; }
    }

    /// <summary>Loads a recording into the dock's replay (the dock's own private LoadRecording, by reflection).</summary>
    public string DockLoadRecording(Node dock, string path)
    {
        try
        {
            var m = dock.GetType().GetMethod("LoadRecording", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            if (m == null) return "no-method";
            m.Invoke(dock, new object[] { ProjectSettings.GlobalizePath(path) });
            return "loaded";
        }
        catch (Exception e) { return "EX:" + (e.InnerException ?? e).GetType().Name + ":" + (e.InnerException ?? e).Message; }
    }

    /// <summary>
    /// Simulates what Godot's failed-unload path does to the plugin's private state: clears the plugin's reference to its
    /// inspector plugin (field _inspector, or _inspectorId in the experiment) while the editor still has it registered.
    /// The next EnsureInspector then decides whether a second one gets registered.
    /// </summary>
    public string ForgetInspector(Node plugin)
    {
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var t = plugin.GetType();
        var f = t.GetField("_inspector", flags) ?? t.GetField("_inspectorId", flags);
        if (f == null) return "no-field";
        f.SetValue(plugin, f.FieldType.IsValueType ? Activator.CreateInstance(f.FieldType) : null);
        var ensure = t.GetMethod("EnsureInspector", flags);
        ensure?.Invoke(plugin, null);
        return "forgot " + f.Name + (ensure == null ? " (no EnsureInspector)" : " then EnsureInspector");
    }

    /// <summary>
    /// Simulates the same loss for the dock: clears the plugin's _dock, _content and the static _built marker while the
    /// dock is still added, then calls EnsureBuilt, as the next frame after a recovered reload would.
    /// </summary>
    public string ForgetDock(Node plugin)
    {
        var inst = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var stat = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
        var t = plugin.GetType();
        t.GetField("_dock", inst)?.SetValue(plugin, null);
        t.GetField("_content", inst)?.SetValue(plugin, null);
        t.GetField("_built", stat)?.SetValue(null, null);
        var ensure = t.GetMethod("EnsureBuilt", inst);
        return ensure == null ? "no EnsureBuilt" : "forgot dock, EnsureBuilt=" + ensure.Invoke(plugin, null);
    }

    /// <summary>
    /// For the parts-by-id prototype: points the plugin's part ids at objects that are not its parts (a freed node, a
    /// live foreign dock and inspector plugin that carry no owner mark, and the plugin itself), then rebuilds the plugin's
    /// parts the way a recovered reload does. Reports whether the foreign objects survived untouched.
    /// </summary>
    public string StaleIds(Node plugin)
    {
        var freed = new Node();
        ulong freedId = freed.GetInstanceId();
        freed.Free();
        var foreignDock = new EditorDock { Title = "e180 foreign" };
        var foreignInspector = new EditorInspectorPlugin();
        var sb = new StringBuilder();
        try
        {
            var inst = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var t = plugin.GetType();
            // Take the parts down first, so the ids written next are the only ones the plugin has (as after a reload
            // that left it with ids naming objects that are gone or not its own).
            t.GetMethod("TearDown", inst)?.Invoke(plugin, null);
            plugin.SetMeta("_gei_dock_id", freedId);
            plugin.SetMeta("_gei_debugger_id", foreignDock.GetInstanceId());
            plugin.SetMeta("_gei_inspector_id", foreignInspector.GetInstanceId());
            var ensure = t.GetMethod("EnsureBuilt", inst);
            sb.Append("EnsureBuilt=").Append(ensure?.Invoke(plugin, null));
            sb.Append(" foreign_dock_valid=").Append(IsInstanceValid(foreignDock));
            sb.Append(" foreign_dock_in_tree=").Append(IsInstanceValid(foreignDock) && foreignDock.IsInsideTree());
            sb.Append(" foreign_inspector_valid=").Append(IsInstanceValid(foreignInspector));
            sb.Append(" plugin_valid=").Append(IsInstanceValid(plugin));
        }
        catch (Exception e) { sb.Append(" EXC ").Append(e.InnerException?.GetType().Name ?? e.GetType().Name).Append(": ").Append(e.InnerException?.Message ?? e.Message); }
        finally
        {
            if (IsInstanceValid(foreignDock)) foreignDock.Free();
            foreignInspector.Dispose();
        }
        return sb.ToString();
    }

    /// <summary>The instance id of the debugger plugin the add-on's plugin holds (field _debugger), or 0.</summary>
    public ulong DebuggerIdOf(Node plugin)
    {
        var f = plugin.GetType().GetField("_debugger", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        return f != null && f.GetValue(plugin) is GodotObject o && IsInstanceValid(o) ? o.GetInstanceId() : 0;
    }

    /// <summary>Repeated teardown: the plugin's TearDown twice in a row, then EnsureBuilt (which builds again).</summary>
    public string TearDownTwice(Node plugin)
    {
        var inst = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var t = plugin.GetType();
        var tear = t.GetMethod("TearDown", inst);
        var ensure = t.GetMethod("EnsureBuilt", inst);
        if (tear == null || ensure == null) return "no TearDown/EnsureBuilt";
        tear.Invoke(plugin, null);
        tear.Invoke(plugin, null);
        return "torn down twice, EnsureBuilt=" + ensure.Invoke(plugin, null);
    }

    /// <summary>
    /// A partly built plugin: its _debugger field holds a debugger plugin the editor never got (as if Build had failed
    /// between making it and adding it), then the next EnsureBuilt tears down and builds again.
    /// </summary>
    public string PartialDebugger(Node plugin)
    {
        var inst = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var stat = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
        var t = plugin.GetType();
        var field = t.GetField("_debugger", inst);
        var type = t.Assembly.GetType("GodotEnhancedInput.EnhancedInputDebuggerPlugin");
        if (field == null || type == null) return "no _debugger";
        var orphan = (GodotObject)Activator.CreateInstance(type);
        ulong id = orphan.GetInstanceId();
        // The real one stays added: removed by hand first, as a failed Build would never have added the new one.
        if (field.GetValue(plugin) is EditorDebuggerPlugin current && IsInstanceValid(current)) ((EditorPlugin)plugin).RemoveDebuggerPlugin(current);
        field.SetValue(plugin, orphan);
        t.GetField("_built", stat)?.SetValue(null, null);
        var rebuilt = t.GetMethod("EnsureBuilt", inst)?.Invoke(plugin, null);
        return $"partial: EnsureBuilt={rebuilt} orphan_valid={IsInstanceIdValid(id)}";
    }

    /// <summary>
    /// Runs the dock's Calibration tab wizard through a whole trigger calibration with fed readings (no device), then
    /// applies, reverts and resets it and puts its settings back. Reports how far it got.
    /// </summary>
    public string CalibrateDockWizard()
    {
        var found = GetTree().Root.FindChild("ToolsWizard", true, false);
        if (found == null) return "NO-WIZARD";
        if (found is not CalibrationWizard wizard) return "SCRIPTLESS script=" + ScriptPathOf(found);
        var (target, device, read, rest, auto) = (wizard.Target, wizard.Device, wizard.ReadDevice, wizard.RestSeconds, wizard.AutoApply);
        var sb = new StringBuilder();
        try
        {
            wizard.ReadDevice = false;
            wizard.AutoApply = false;
            wizard.Target = CalibrationTarget.Trigger;
            wizard.Device = 3;
            wizard.RestSeconds = 0.5;
            int completed = 0;
            void OnDone(CalibrationResult r) => completed++;
            wizard.Completed += OnDone;
            wizard.Begin();
            sb.Append("start=").Append(wizard.Session?.Stage);
            for (int i = 0; i < 40; i++) wizard.Feed(Vector4.Zero, 1.0 / 60.0);
            sb.Append(" afterRest=").Append(wizard.Session?.Stage);
            for (float v = 0f; v <= 1.01f; v += 0.1f) wizard.Feed(new Vector4(v, 0f, 0f, 0f), 1.0 / 60.0);
            wizard.Completed -= OnDone;
            var result = wizard.Result;
            sb.Append(" end=").Append(wizard.Session?.Stage).Append(" completed=").Append(completed)
              .Append(" result=").Append(result == null ? "null" : result.Rejected ? "rejected" : "ok");
            wizard.Apply();
            sb.Append(" applied=").Append(wizard.Applied != null && ReferenceEquals(wizard.Applied, result));
            wizard.Revert();
            sb.Append(" reverted=").Append(wizard.Applied == null);
            wizard.Reset();
            sb.Append(" reset=").Append(wizard.Session == null);
        }
        catch (Exception e) { sb.Append(" EXC ").Append(e.GetType().Name).Append(": ").Append(e.Message); }
        finally
        {
            wizard.Target = target;
            wizard.Device = device;
            wizard.RestSeconds = rest;
            wizard.AutoApply = auto;
            wizard.ReadDevice = read;
        }
        return sb.ToString();
    }

    /// <summary>A debugger tab's state: its profiler's tick count and its status line.</summary>
    public string DebuggerTabReport(Node tab)
    {
        var inst = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        var t = tab.GetType();
        object profiler = t.GetField("_profiler", inst)?.GetValue(tab);
        object count = profiler?.GetType().GetProperty("Count")?.GetValue(profiler);
        var status = t.GetField("_status", inst)?.GetValue(tab) as Label;
        object running = t.GetField("_running", inst)?.GetValue(tab);
        return $"ticks={count ?? "-"} running={running} status=\"{status?.Text}\"";
    }

    /// <summary>The instance id of the inspector plugin the add-on's plugin holds (field _inspector, or the id field of the experiment).</summary>
    public ulong InspectorIdOf(Node plugin)
    {
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var f = plugin.GetType().GetField("_inspector", flags);
        if (f != null && f.GetValue(plugin) is GodotObject o && IsInstanceValid(o)) return o.GetInstanceId();
        var id = plugin.GetType().GetField("_inspectorId", flags);
        if (id != null && id.GetValue(plugin) is ulong u) return u;
        // The parts-by-id prototype keeps it only as metadata on the plugin.
        return plugin.HasMeta("_gei_inspector_id") ? plugin.GetMeta("_gei_inspector_id").AsUInt64() : 0;
    }

    /// <summary>
    /// Lists every C# delegate connected to a signal in the editor tree (and a few singletons) whose code is in a
    /// reloadable assembly, by whether Godot 4.8's reload can serialize it (DelegateUtils.TrySerializeSingleDelegate's
    /// rule): static, a live GodotObject target, or a compiler-generated closure whose public fields are all Variant
    /// types. One that cannot is released at the reload, and its connection is left without a delegate.
    /// </summary>
    public string AuditDelegates()
    {
        var counts = new System.Collections.Generic.SortedDictionary<string, int>();
        var seen = new System.Collections.Generic.HashSet<ulong>();
        void Visit(GodotObject o)
        {
            if (o == null || !IsInstanceValid(o) || !seen.Add(o.GetInstanceId())) return;
            foreach (var sig in o.GetSignalList())
            {
                var name = sig["name"].AsStringName();
                foreach (var conn in o.GetSignalConnectionList(name))
                {
                    var c = conn["callable"].AsCallable();
                    var d = c.Delegate;
                    if (d == null || !d.Method.Module.Assembly.IsCollectible && (d.Target == null || !d.Target.GetType().IsCollectible)) continue;
                    foreach (var one in d.GetInvocationList())
                    {
                        string verdict = Classify(one);
                        string owner = o is Node on && on.IsInsideTree() ? OwnerPath(on) : o.GetClass(); string key = $"{verdict} {o.GetClass()}.{name} -> {one.Method.DeclaringType?.DeclaringType?.Name}/{one.Method.DeclaringType?.Name}.{one.Method.Name} at {owner}";
                        counts[key] = counts.TryGetValue(key, out var k) ? k + 1 : 1;
                    }
                }
            }
            if (o is Node n) foreach (var child in n.GetChildren(true)) Visit(child);
        }
        Visit(GetTree().Root);
        Visit(Input.Singleton);
        Visit(EditorInterface.Singleton.GetResourceFilesystem());
        Visit(EditorInterface.Singleton.GetInspector());
        Visit(EditorInterface.Singleton.GetEditorSettings());
        Visit(ProjectSettings.Singleton);
        var sb = new StringBuilder();
        int bad = 0, good = 0;
        foreach (var kv in counts)
        {
            if (kv.Key.StartsWith("LOST")) bad += kv.Value; else good += kv.Value;
            if (kv.Key.StartsWith("LOST")) sb.Append("\n  ").Append(kv.Value).Append(' ').Append(kv.Key);
        }
        return $"delegates kept={good} lost={bad}" + sb;
    }

    // The nearest ancestor with a script of the add-on, for a readable location.
    private static string OwnerPath(Node n)
    {
        for (var a = n; a != null; a = a.GetParent())
            if (ScriptPathOf(a) is string p && p.Contains("godot_enhanced_input")) return p.GetFile() + (a == n ? "" : "/…");
        return "(editor)";
    }

    private static string Classify(Delegate d)
    {
        var target = d.Target;
        if (target == null) return "kept-static";
        if (target is GodotObject go) return IsInstanceValid(go) ? "kept-object" : "LOST-freed-target";
        var t = target.GetType();
        if (!t.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), true)) return "LOST-plain-target:" + t.Name;
        foreach (var f in t.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public))
            if (GD.TypeToVariantType(f.FieldType) == Variant.Type.Nil) return "LOST-closure-field:" + f.Name + ":" + f.FieldType.Name;
        return "kept-closure";
    }

    public string Report()
    {
        var sb = new StringBuilder();
        sb.Append("stamp=").Append(AssemblyStamp);
        bool hostValid = _host != null && IsInstanceValid(_host);
        sb.Append(" host=").Append(_host == null ? "null" : hostValid ? "valid" : "freed");
        if (hostValid)
        {
            sb.Append(" host_name=").Append(_host.Name).Append(" host_pm=").Append(_host.ProcessMode);
            sb.Append(" host_script=").Append(ScriptPathOf(_host) != null ? 1 : 0);
            try { sb.Append(" host_users=").Append(_host.Users.Count); } catch (Exception e) { sb.Append(" host_users=EX:").Append(e.GetType().Name); }
            try
            {
                int pads = 0;
                foreach (var d in _host.Devices) if (d.IsJoypad && d.IsDeviceConnected) pads++;
                sb.Append(" host_devices=").Append(_host.Devices.Count).Append(" host_pads=").Append(pads);
            }
            catch (Exception e) { sb.Append(" host_devices=EX:").Append(e.GetType().Name); }
        }
        AppendUser(sb, "u1", _user1);
        AppendUser(sb, "u2", _user2);
        bool joinValid = _join != null && IsInstanceValid(_join);
        sb.Append(" join=").Append(_join == null ? "null" : joinValid ? "valid" : "freed");
        if (joinValid) { try { sb.Append(" join_users=").Append(_join.Users.Count); } catch (Exception e) { sb.Append(" join_users=EX:").Append(e.GetType().Name); } }
        sb.Append(" closed_sig=").Append(_closedSignals).Append(" joined_sig=").Append(_joinedSignals);
        if (_lastError.Length > 0) sb.Append(" last_error=\"").Append(_lastError.Replace('"', '\'')).Append('"');
        return sb.ToString();
    }

    private void AppendUser(StringBuilder sb, string label, InputUser user)
    {
        if (user == null) { sb.Append(' ').Append(label).Append("=null"); return; }
        if (!IsInstanceValid(user)) { sb.Append(' ').Append(label).Append("=freed"); return; }
        sb.Append(' ').Append(label).Append("_open=").Append(user.IsOpen ? 1 : 0);
        try { user.SetRoute(InputRoute.ForWindow(GetWindow()).Shared()); sb.Append(' ').Append(label).Append("_mutate=ok"); }
        catch (Exception e) { sb.Append(' ').Append(label).Append("_mutate=").Append(e.GetType().Name); }
    }

    public void Stop()
    {
        try { _user1?.Close(); } catch (Exception) { }
        try { _user2?.Close(); } catch (Exception) { }
        if (_join != null && IsInstanceValid(_join)) _join.QueueFree();
        if (_host != null && IsInstanceValid(_host)) _host.QueueFree();
        _user1 = _user2 = null; _join = null; _host = null;
    }
}
#endif
