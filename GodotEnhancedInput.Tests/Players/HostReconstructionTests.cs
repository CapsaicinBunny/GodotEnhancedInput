using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Players;

/// <summary>
/// Godot runs a C# node's parameterless constructor again over the same engine node whenever it ties a new C# object
/// to it: at each C# assembly reload in the editor (a rebuild), and when the script is set on the node again. The
/// host's constructor gives a new host its name, process mode and priorities. On a host already in the tree it must
/// not put them back: a rebuild renamed the dock's tool host and every host a scene had named, and set a disabled
/// host running again. Setting the script again is that path without an editor: the engine node stays where it is
/// and a new C# host is made over it.
/// </summary>
[Collection("Godot")]
public sealed class HostReconstructionTests(EngineFixture fixture)
{
    // A parent of the test's own, so no other node in the tree can make Godot rename a host that joins it.
    private Node Parent()
    {
        var parent = new Node();
        fixture.Tree.Root.AddChild(parent);
        return parent;
    }

    [Fact]
    public void ANewHost_HasItsDefaults_OutOfTheTreeAndOnceAdded()
    {
        var parent = Parent();
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            ExpectDefaults(host);
            parent.AddChild(host);
            host.IsInsideTree().Should().BeTrue();
            ExpectDefaults(host);
        }
        finally { parent.Free(); }
    }

    [Fact]
    public void AHostFromAScene_HasItsDefaults()
    {
        var made = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        var scene = new PackedScene();
        scene.Pack(made).Should().Be(Error.Ok);
        made.Free();
        var parent = Parent();
        var host = scene.Instantiate<EnhancedInput>();
        try
        {
            parent.AddChild(host);
            ExpectDefaults(host);
        }
        finally { parent.Free(); }
    }

    [Fact]
    public void AHostInTheTree_KeepsItsNameProcessModeAndPriorities_WhenItsCSharpObjectIsMadeAgain()
    {
        var parent = Parent();
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        parent.AddChild(host);
        host.Name = "ToolHost";
        host.ProcessMode = Node.ProcessModeEnum.Disabled;
        host.ProcessPriority = 5;
        host.ProcessPhysicsPriority = 7;

        var again = MakeAgain(host);
        try
        {
            again.Should().NotBeSameAs(host, "a new C# object over the same engine node");
            again.IsInsideTree().Should().BeTrue();
            again.Name.ToString().Should().Be("ToolHost");
            again.ProcessMode.Should().Be(Node.ProcessModeEnum.Disabled);
            again.ProcessPriority.Should().Be(5);
            again.ProcessPhysicsPriority.Should().Be(7);
        }
        finally { parent.Free(); }
    }

    // The limit of the rule, pinned so it is not mistaken for the fix's: a host out of the tree when its C# object is
    // made again (tool code holding a removed host across a rebuild) cannot be told from a new one, and gets the
    // defaults again.
    [Fact]
    public void AHostOutOfTheTree_GetsTheDefaultsAgain_WhenItsCSharpObjectIsMadeAgain()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        host.Name = "Removed";
        host.ProcessMode = Node.ProcessModeEnum.Disabled;
        host.ProcessPriority = 5;

        var again = MakeAgain(host);
        try { ExpectDefaults(again); }
        finally { again.Free(); }
    }

    // Takes the script off the engine node and sets it again: Godot disposes the first C# host and runs the constructor
    // of a second one over the same node, the path a C# reload takes.
    private static EnhancedInput MakeAgain(EnhancedInput host)
    {
        ulong id = host.GetInstanceId();
        var script = host.GetScript();
        host.SetScript(default(Variant));
        var node = GodotObject.InstanceFromId(id);
        node.Should().NotBeNull().And.NotBeOfType<EnhancedInput>();
        node.SetScript(script);
        var again = GodotObject.InstanceFromId(id) as EnhancedInput;
        again.Should().NotBeNull();
        return again;
    }

    private static void ExpectDefaults(EnhancedInput host)
    {
        host.Name.ToString().Should().Be("EnhancedInput");
        host.ProcessMode.Should().Be(Node.ProcessModeEnum.Always);
        host.ProcessPriority.Should().Be(int.MinValue);
        host.ProcessPhysicsPriority.Should().Be(int.MinValue);
    }
}
