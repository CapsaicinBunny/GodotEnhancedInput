using Godot;

// Creates C# RefCounted objects every frame. By default it drops them without Dispose(), so the .NET finalizer
// thread finalizes them later. With DisposeEach on (REPRO_DISPOSE=1), it disposes each one instead: the control.
[Tool]
public partial class Dropper : Node
{
    [Export] public int PerFrame { get; set; } = 2000;
    [Export] public bool DisposeEach { get; set; }

    // A new value in every loaded copy of the assembly, so the plugin can tell that a reload happened.
    private static readonly string LoadId = System.Guid.NewGuid().ToString("N");
    public string GetLoadId() => LoadId;

    public override void _Process(double delta)
    {
        for (int i = 0; i < PerFrame; i++)
        {
            var junk = new Junk();
            if (DisposeEach) junk.Dispose();
        }
    }
}

public partial class Junk : RefCounted
{
}
