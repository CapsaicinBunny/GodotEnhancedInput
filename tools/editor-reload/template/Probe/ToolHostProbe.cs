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

    /// <summary>The instance id of the inspector plugin the add-on's plugin holds (field _inspector, or the id field of the experiment).</summary>
    public ulong InspectorIdOf(Node plugin)
    {
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var f = plugin.GetType().GetField("_inspector", flags);
        if (f != null && f.GetValue(plugin) is GodotObject o && IsInstanceValid(o)) return o.GetInstanceId();
        var id = plugin.GetType().GetField("_inspectorId", flags);
        if (id != null && id.GetValue(plugin) is ulong u) return u;
        return 0;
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
            sb.Append(" host_script=").Append(_host.GetScript().VariantType != Variant.Type.Nil ? 1 : 0);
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
