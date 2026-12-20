#if TOOLS
using System;
using Godot;

/// <summary>Godot-only reproduction (no add-on): a node that connects a C# delegate to Input.joy_connection_changed
/// in _EnterTree and disconnects it in _ExitTree, kept alive across a C# reload by a [Tool] owner.</summary>
[Tool]
public partial class ToolHostProbe : Node
{
    private static readonly string AssemblyStamp = Guid.NewGuid().ToString("N").Substring(0, 8);
    private Node _sub;

    public string GetStamp() => AssemblyStamp;

    public void Start(int users, bool join)
    {
        _sub = new JoySubscriber { Name = "JoySubscriber" };
        AddChild(_sub);
    }

    public void Hotplug(int pad, bool connected) => Input.Singleton.EmitSignal(Input.SignalName.JoyConnectionChanged, pad, connected);

    public string Report()
        => $"stamp={AssemblyStamp} sub={(_sub == null ? "null" : IsInstanceValid(_sub) ? "valid" : "freed")} hits={JoySubscriber.Hits} script={(_sub != null && IsInstanceValid(_sub) && _sub.GetScript().VariantType != Variant.Type.Nil ? 1 : 0)} connected={Input.Singleton.GetSignalConnectionList(Input.SignalName.JoyConnectionChanged).Count}";

    public void Stop()
    {
        if (_sub != null && IsInstanceValid(_sub)) _sub.Free();
        _sub = null;
    }
}

/// <summary>Not a tool script (like a game node the add-on would be): connects in _EnterTree, disconnects in _ExitTree.</summary>
public partial class JoySubscriber : Node
{
    public static int Hits;
    private bool _connected;

    public override void _EnterTree()
    {
        if (_connected) return;
        Input.Singleton.JoyConnectionChanged += OnJoy;
        _connected = true;
    }

    public override void _ExitTree()
    {
        if (!_connected) return;
        Input.Singleton.JoyConnectionChanged -= OnJoy;
        _connected = false;
    }

    private void OnJoy(long device, bool connected) => Hits++;
}
#endif
