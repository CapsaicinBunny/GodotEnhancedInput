using System.Runtime.CompilerServices;
using Godot;

namespace GodotEnhancedInput.Tests.Spikes;

/// <summary>
/// The Godot facts the InputUser handle design rests on (api-proposal.md §2.3, "Lifetime"), pinned so an engine upgrade
/// that changes them fails here first. The design keeps the user's state in managed objects of the world and makes the
/// handle a plain wrapper over it: no Dispose override, no finalizer work. The stand-in for a scripted handle is
/// <see cref="RuleScope"/>, a C# RefCounted script of the plugin assembly, bound by Godot as InputUser would be. The
/// release facts are measured for the test's own objects only (a finalizer counter shared by its probes, and a Godot
/// WeakRef for each), never with Godot's global object count, which other objects freed during the test move both ways.
/// The finalizer probes are subclasses in this assembly, which has no Godot source generators, so they are bound as
/// unscripted subclasses; the scripted path is checked with RuleScope and WeakRefs.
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

    private const int Probes = 100;

    [Fact]
    public void ADroppedWrapper_IsFinalizedAndReleased_WithNoDisposeOverride()
    {
        // The wrapper needs no lifetime work of its own: once nothing holds it, the runtime finalizes it and the engine
        // releases its native object. Counted for these probes only.
        var count = new Count();
        var released = DropProbes(count, dispose: false);
        Settle();
        Assert.Equal(Probes, count.Finalized);
        Assert.All(released, weak => Assert.Equal(Variant.Type.Nil, weak.GetRef().VariantType));
    }

    [Fact]
    public void DisposingAWrapper_LeavesTheStateItReads_AndTheWorldMakesAFreshOne()
    {
        // Disposing is Godot's business: it ends that wrapper only. The state stays in the world, which notices the
        // disposed wrapper (IsInstanceValid answers false) and hands out a fresh one over the same state.
        var state = new UserState { Name = "p1" };
        var first = state.View();
        first.Dispose();
        Assert.False(GodotObject.IsInstanceValid(first));
        Assert.Equal("p1", first.State.Name);              // managed members still answer
        var second = state.View();
        Assert.NotSame(first, second);
        Assert.True(GodotObject.IsInstanceValid(second));
        Assert.Same(state, second.State);
        Assert.Same(second, state.View());                 // one wrapper while it is valid
    }

    [Fact]
    public void ADroppedScriptedHandle_IsReleased()
    {
        // The same for a scripted handle (RuleScope stands in for InputUser): nothing holds it, so Godot frees it.
        var released = DropScopes();
        Settle();
        Assert.All(released, weak => Assert.Equal(Variant.Type.Nil, weak.GetRef().VariantType));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<WeakRef> DropScopes()
    {
        var weak = new List<WeakRef>(Probes);
        for (int i = 0; i < Probes; i++) weak.Add(GodotObject.WeakRef(new RuleScope { Allowed = new[] { "a" } }));
        return weak;
    }

    /// <summary>
    /// The rejected design, kept as evidence (api-proposal §2.3): a Dispose override that ignores the call leaves the
    /// object with no finalizer, because GodotObject.Dispose() suppresses finalization after Dispose(true) returns, so
    /// neither the wrapper nor its native object is ever released. Explicit: it leaks every probe.
    /// </summary>
    [Fact(Explicit = true)]
    public void AnIgnoredDispose_KeepsTheWrapperFromEverBeingReleased()
    {
        var count = new Count();
        var kept = DropProbes(count, dispose: true);
        Settle();
        Assert.Equal(0, count.Finalized);
        Assert.All(kept, weak => Assert.NotEqual(Variant.Type.Nil, weak.GetRef().VariantType));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<WeakRef> DropProbes(Count count, bool dispose)
    {
        var weak = new List<WeakRef>(Probes);
        for (int i = 0; i < Probes; i++)
        {
            var probe = dispose ? new IgnoringProbe(count) : new Probe(count);
            weak.Add(GodotObject.WeakRef(probe));
            if (dispose) probe.Dispose();
        }
        return weak;
    }

    private void Settle()
    {
        for (int i = 0; i < 2; i++)
        {
            Collect();
            _fixture.Frame(1.0 / 60.0);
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
        var player = Hosted.Runtime(host);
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

    private sealed class Count
    {
        public int Finalized;
    }

    private partial class Probe(Count count) : RefCounted
    {
        ~Probe() => Interlocked.Increment(ref count.Finalized);
    }

    // The rejected design: ignores an explicit Dispose while it is "open".
    private sealed partial class IgnoringProbe(Count count) : Probe(count)
    {
        protected override void Dispose(bool disposing)
        {
            if (disposing) return;
            base.Dispose(disposing);
        }
    }

    // The proposed split: the world's managed state, and the one wrapper it hands out while that wrapper is valid.
    private sealed class UserState
    {
        public string Name;
        private StateView _view;

        public StateView View()
        {
            if (_view == null || !GodotObject.IsInstanceValid(_view)) _view = new StateView { State = this };
            return _view;
        }
    }

    private sealed partial class StateView : RefCounted
    {
        public UserState State;
    }
}
