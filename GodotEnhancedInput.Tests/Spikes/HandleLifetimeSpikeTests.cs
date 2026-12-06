using System.Runtime.CompilerServices;
using Godot;

namespace GodotEnhancedInput.Tests.Spikes;

/// <summary>
/// The Godot facts the InputUser handle design rests on (api-proposal.md §2.3, "Handle lifetime"), pinned so an engine
/// upgrade that changes them fails here first. The stand-in for a scripted handle is <see cref="RuleScope"/>: a C#
/// RefCounted script of the plugin assembly, bound by Godot as InputUser would be. The Dispose override is measured on
/// a subclass in this assembly, which has no Godot source generators, so it is bound as an unscripted subclass.
/// </summary>
[Collection("Godot")]
public sealed class HandleLifetimeSpikeTests(EngineFixture fixture)
{
    private readonly EngineFixture _fixture = fixture;

    private const string HolderSource = """
        extends RefCounted
        var held
        var seen := []
        func keep(o) -> void:
            held = o
        func give():
            return held
        func valid() -> bool:
            return is_instance_valid(held)
        func has_script_method() -> bool:
            return held.has_method("held")
        func call_held() -> bool:
            return held.held("x")
        func listen(o, signal_name: String) -> void:
            o.connect(signal_name, _on_signal)
        func _on_signal(o) -> void:
            seen.append(is_instance_valid(o))
            seen.append(o.held("x"))
        """;

    private static GodotObject Holder()
    {
        var script = new GDScript { SourceCode = HolderSource };
        Assert.Equal(Error.Ok, script.Reload());
        var holder = new RefCounted();
        holder.SetScript(script);
        return holder;
    }

    [Fact]
    public void AHandlePassedToGDScriptAndBack_IsTheSameManagedObject()
    {
        // One handle object per user keeps equality and signal connections meaningful across languages.
        var holder = Holder();
        var scope = new RuleScope { Allowed = new[] { "a" } };
        holder.Call("keep", scope);
        Assert.Same(scope, holder.Call("give").AsGodotObject());
        holder.Call("keep", default(Variant));
    }

    [Fact]
    public void AHandleHeldOnlyByGDScript_SurvivesManagedCollection_WithItsState()
    {
        // A tombstone held only by a script stays the same managed object: closed reads keep working after C# dropped it.
        var holder = Holder();
        ulong id = KeepOnlyInGdscript(holder);
        Collect();
        Assert.True(holder.Call("valid").AsBool());
        Assert.False(holder.Call("call_held").AsBool());
        var back = holder.Call("give").AsGodotObject() as RuleScope;
        Assert.NotNull(back);
        Assert.Equal(id, back.GetInstanceId());
        Assert.Equal(new[] { "b" }, back.Allowed);
        holder.Call("keep", default(Variant));
    }

    [Fact]
    public void AnOverriddenDisposeThatSkipsTheBase_KeepsTheNativeObject()
    {
        var probe = new TombstoneProbe();
        probe.Dispose();
        Assert.Equal(1, probe.IgnoredDisposals);
        Assert.Equal(1, probe.GetReferenceCount());   // still usable
        probe.Open = false;
        ulong id = probe.GetInstanceId();
        probe.Dispose();
        Assert.Throws<ObjectDisposedException>(() => probe.GetReferenceCount());
        Assert.Null(GodotObject.InstanceFromId(id));
    }

    [Fact]
    public void AnIgnoredDispose_IsFreed_WhenFinalizationIsReRegisteredAfterDisposeReturns()
    {
        // GodotObject.Dispose() is Dispose(true) and then GC.SuppressFinalize(this): an override that ignores the call
        // leaves the object with no finalizer, so the native object is never released once nothing holds it. Counted
        // with Godot's object count: InstanceFromId already answers null for such an object, and Godot's leak report at
        // exit does not show it reliably. Re-registering after Dispose returns lets the engine free it. (Re-registering
        // inside the override happens to work today only through a runtime detail, a second finalization-queue entry
        // that the suppression does not cancel, so the design does not rely on it.)
        // A margin of a few objects: the engine itself may make one in between (an unrelated object was counted once).
        Assert.InRange(Leftover(reRegisterAfterDispose: true), 0, 3);
    }

    /// <summary>The other half of the fact above: without the re-registration every object leaks. Explicit: it leaks.</summary>
    [Fact(Explicit = true)]
    public void AnIgnoredDispose_LeaksTheObject_WithoutReRegistration()
        => Assert.InRange(Leftover(reRegisterAfterDispose: false), Probes, Probes + 3);

    private const int Probes = 100;

    private int Leftover(bool reRegisterAfterDispose)
    {
        Collect();
        _fixture.Frame(1.0 / 60.0);
        double before = Performance.GetMonitor(Performance.Monitor.ObjectCount);
        DisposeAndDrop(reRegisterAfterDispose);
        for (int i = 0; i < 2; i++)
        {
            Collect();
            _fixture.Frame(1.0 / 60.0);
        }
        return (int)Math.Round(Performance.GetMonitor(Performance.Monitor.ObjectCount) - before);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void DisposeAndDrop(bool reRegisterAfterDispose)
    {
        for (int i = 0; i < Probes; i++)
        {
            var probe = new TombstoneProbe();
            probe.Dispose();
            if (reRegisterAfterDispose) GC.ReRegisterForFinalize(probe);
        }
    }

    [Fact]
    public void ASignalEmittedBeforeRelease_ReachesGDScript_WhichCanStillReadTheHandle()
    {
        var holder = Holder();
        var closing = new RuleScope();
        closing.AddUserSignal("closed", new Godot.Collections.Array { new Godot.Collections.Dictionary { ["name"] = "o", ["type"] = (int)Variant.Type.Object } });
        holder.Call("keep", closing);
        holder.Call("listen", closing, "closed");
        closing.EmitSignal("closed", closing);
        Assert.Equal(new Godot.Collections.Array { true, false }, holder.Get("seen").AsGodotArray());
        holder.Call("keep", default(Variant));
    }

    [Fact]
    public void AHandleOutlivingItsHost_ReadsThroughManagedStateOnly()
    {
        // The host and its player are freed while a script holds a handle that points into them. Reads that only touch
        // managed state answer; a tombstone must check its world through managed state, never a Godot object.
        var holder = Holder();
        var host = new EnhancedInput();
        var player = host.GetPlayer(0);
        var tied = new RuleScope { Player = player };
        Assert.NotNull(tied.Player);
        holder.Call("keep", tied);
        host.Free();
        Assert.False(GodotObject.IsInstanceValid(player));   // the handle now points at a freed player
        Assert.False(tied.held("x"));
        Assert.False(holder.Call("call_held").AsBool());
        holder.Call("keep", default(Variant));
    }

    /// <summary>
    /// Why a shared handle must never be disposed: disposing a scripted RefCounted from C# while a script holds it
    /// leaves C#'s managed members working, but the script's object loses its script (calls fail with "nonexistent
    /// function"), it comes back to C# as a plain RefCounted, and Godot reports a leaked reference at exit. Explicit:
    /// it leaks on purpose.
    /// </summary>
    [Fact(Explicit = true)]
    public void DisposingAScriptedHandleWhileAScriptHoldsIt_StripsItsScript()
    {
        var holder = Holder();
        var shared = new RuleScope { Allowed = new[] { "c" } };
        holder.Call("keep", shared);
        shared.Dispose();
        Assert.Equal(new[] { "c" }, shared.Allowed);                                  // managed members still answer
        Assert.Throws<ObjectDisposedException>(() => shared.GetReferenceCount());    // native ones do not
        Assert.True(holder.Call("valid").AsBool());                                   // the object lives on…
        Assert.False(holder.Call("has_script_method").AsBool());                      // …without its script
        var back = holder.Call("give").AsGodotObject();
        Assert.IsNotType<RuleScope>(back);
        Assert.NotSame(shared, back);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ulong KeepOnlyInGdscript(GodotObject holder)
    {
        var scope = new RuleScope { Allowed = new[] { "b" } };
        holder.Call("keep", scope);
        return scope.GetInstanceId();
    }

    private static void Collect()
    {
        for (int i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }

    private sealed partial class TombstoneProbe : RefCounted
    {
        public bool Open = true;
        public int IgnoredDisposals;

        protected override void Dispose(bool disposing)
        {
            if (Open && disposing)
            {
                IgnoredDisposals++;
                return;
            }
            base.Dispose(disposing);
        }
    }
}
