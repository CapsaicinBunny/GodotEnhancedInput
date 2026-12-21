using System.Runtime.CompilerServices;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// #169, the cached action signal argument: a runtime makes one <see cref="Variant"/> of each action the first time it
/// emits that action's signal, and reuses it so emitting does not allocate. That Variant holds a native reference to
/// the game's action. Freeing the runtime (closing its user, freeing the host) releases it at once, on the engine
/// thread, for live and dormant states alike; before, the .NET finalizer released it later, on its own thread.
/// Every measure compares the action's native count right after the teardown, taken in a no-GC region so no finalizer
/// can run, with the count once the finalizers have run, and both with the count before any runtime existed: a removed
/// release leaves the first count high, a duplicate one takes it below.
/// </summary>
[Collection("Godot")]
public sealed class ActionSignalArgTeardownTests
{
    private static int Refs(GodotObject o) => ((RefCounted)o).GetReferenceCount();

    private static void Collect() => LifecycleBoundsTests.Collect();

    private sealed record Counts(int Base, int Held, int Inside, int After)
    {
        public override string ToString() => $"before any runtime {Base}, held {Held}, right after teardown {Inside}, once the finalizers ran {After}";
    }

    // Built in NoInlining helpers so no local of the test method keeps a host, user or runtime reachable.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (EnhancedInput host, InputUser[] users) Arrange(EnhancedInputMappingContext context, int users, bool listen, bool trigger, List<EnhancedInputAction> seen)
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        var made = new InputUser[users];
        for (int i = 0; i < users; i++)
        {
            made[i] = host.CreateUser(InputRoute.Manual());
            made[i].PushContext(context);
            if (listen) made[i].ActionTriggered += action => seen.Add(action);
        }
        host.Tick(Rig.Dt);
        if (trigger) Press(host, made);
        return (host, made);
    }

    private static void Press(EnhancedInput host, InputUser[] users)
    {
        foreach (var user in users) user.Feed(Rig.KeyEvent(Key.Space, true));
        host.Tick(Rig.Dt);
        foreach (var user in users) user.Feed(Rig.KeyEvent(Key.Space, false));
        host.Tick(Rig.Dt);
    }

    /// <summary>Tears down in a no-GC region and returns the counts; the host is freed before the last count either way.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Counts TearDown(EnhancedInputAction action, int @base, EnhancedInput host, InputUser[] users, bool freeHost, out int afterHostFreed)
    {
        Collect();
        int held = Refs(action);
        int inside;
        Assert.True(GC.TryStartNoGCRegion(16 * 1024 * 1024));
        try
        {
            if (freeHost) host.Free();
            else foreach (var user in users) user.Close();
            inside = Refs(action);
        }
        finally { GC.EndNoGCRegion(); }
        Collect();
        int after = Refs(action);
        if (!freeHost) host.Free();
        Collect();
        afterHostFreed = Refs(action);
        return new Counts(@base, held, inside, after);
    }

    private static int BaseOf(EnhancedInputAction action)
    {
        Collect();
        return Refs(action);
    }

    // A user's handle always holds a connection to its action signals (Godot's event middleman), so a triggered action
    // emits and makes its argument whether or not the game listens; a never-triggered one makes none (the control).
    [Theory]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    public void Teardown_ReleasesTheCachedArgumentAtOnce(bool trigger, bool listen, bool freeHost)
    {
        var jump = Make.Action("jump");
        var context = Make.Context("game", Make.Bind(jump, Key.Space));
        int @base = BaseOf(jump);
        var seen = new List<EnhancedInputAction>();
        var (host, users) = Arrange(context, 1, listen, trigger, seen);
        var counts = TearDown(jump, @base, host, users, freeHost, out int final);

        Assert.Equal(trigger && listen ? 1 : 0, seen.Count);
        Assert.True(counts.Held == @base + (trigger ? 1 : 0), counts.ToString());
        Assert.True(counts.Inside == counts.After, $"left for the finalizer: {counts}");
        Assert.True(counts.Inside == @base, counts.ToString());
        Assert.Equal(@base, final);
        GC.KeepAlive(context);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADormantState_ReleasesItsArgumentAtTeardown(bool freeHost)
    {
        var jump = Make.Action("jump");
        var context = Make.Context("game", Make.Bind(jump, Key.Space));
        int @base = BaseOf(jump);
        var seen = new List<EnhancedInputAction>();
        var (host, users) = Arrange(context, 1, listen: true, trigger: true, seen);
        MakeDormant(host, users[0], context, jump);
        var counts = TearDown(jump, @base, host, users, freeHost, out int final);

        Assert.True(counts.Held == @base + 1, counts.ToString());
        Assert.True(counts.Inside == counts.After, $"left for the finalizer: {counts}");
        Assert.True(counts.Inside == @base, counts.ToString());
        Assert.Equal(@base, final);
        GC.KeepAlive(context);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void MakeDormant(EnhancedInput host, InputUser user, EnhancedInputMappingContext context, EnhancedInputAction action)
    {
        user.ForceRemoveContext(context);
        for (int i = 0; i < 4; i++) host.Tick(Rig.Dt);
        var runtime = InputUser.OpenRuntime(user);
        Assert.Null(ActiveStateOf(runtime, action));   // no longer live
        Assert.True(runtime.TryPeekState(action, out var state) && state.SignalArgReady, "the state is held dormant with its argument");
    }

    private static ActionState ActiveStateOf(InputPlayer runtime, EnhancedInputAction action)
    {
        var states = (System.Collections.Generic.Dictionary<EnhancedInputAction, ActionState>)typeof(InputPlayer)
            .GetField("_states", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(runtime);
        return states.TryGetValue(action, out var state) ? state : null;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReactivatedState_ReusesItsArgumentAndReleasesItAtTeardown(bool freeHost)
    {
        var jump = Make.Action("jump");
        var context = Make.Context("game", Make.Bind(jump, Key.Space));
        int @base = BaseOf(jump);
        var seen = new List<EnhancedInputAction>();
        var (host, users) = Arrange(context, 1, listen: true, trigger: true, seen);
        Collect();
        int firstHeld = Refs(jump);
        MakeDormant(host, users[0], context, jump);
        users[0].PushContext(context);
        host.Tick(Rig.Dt);
        Press(host, users);
        Press(host, users);
        Collect();
        // The cached argument is the one made first: emitting again adds no reference.
        Assert.Equal(firstHeld, Refs(jump));
        Assert.Equal(3, seen.Count);
        var counts = TearDown(jump, @base, host, users, freeHost, out int final);

        Assert.True(counts.Held == @base + 1, counts.ToString());
        Assert.True(counts.Inside == counts.After, $"left for the finalizer: {counts}");
        Assert.True(counts.Inside == @base, counts.ToString());
        Assert.Equal(@base, final);
        GC.KeepAlive(context);
    }

    [Fact]
    public void UsersSharingAnAction_EachReleaseTheirOwnArgument()
    {
        var jump = Make.Action("jump");
        var context = Make.Context("game", Make.Bind(jump, Key.Space));
        int @base = BaseOf(jump);
        var seen = new List<EnhancedInputAction>();
        var (host, users) = Arrange(context, 3, listen: true, trigger: true, seen);
        Assert.Equal(3, seen.Count);
        Collect();
        Assert.Equal(@base + 3, Refs(jump));

        int inside;
        Assert.True(GC.TryStartNoGCRegion(16 * 1024 * 1024));
        try
        {
            users[0].Close();
            inside = Refs(jump);
        }
        finally { GC.EndNoGCRegion(); }
        Collect();
        // Closing one user releases only its own argument; the others still emit with theirs.
        Assert.Equal(@base + 2, inside);
        Assert.Equal(@base + 2, Refs(jump));
        seen.Clear();
        Press(host, users[1..]);
        Assert.Equal(2, seen.Count);
        Assert.All(seen, a => Assert.Same(jump, a));

        var counts = TearDown(jump, @base, host, users[1..], freeHost: true, out int final);
        Assert.True(counts.Inside == counts.After && counts.Inside == @base, counts.ToString());
        Assert.Equal(@base, final);
        GC.KeepAlive(context);
    }

    [Fact]
    public void AUserClosedFromItsOwnSignal_DeliversValidActionsAndLeavesNothingForTheFinalizer()
    {
        // Two actions on one key: the first one's handler closes the user while the step still emits.
        var jump = Make.Action("jump");
        var fire = Make.Action("fire");
        var context = Make.Context("game", Make.Bind(jump, Key.Space), Make.Bind(fire, Key.Space));
        int baseJump = BaseOf(jump), baseFire = BaseOf(fire);
        var delivered = new List<(EnhancedInputAction action, bool valid)>();
        int inside = RunReentrantClose(context, delivered, jump, fire, out int insideFire);
        Collect();

        Assert.NotEmpty(delivered);
        Assert.All(delivered, d => Assert.True(d.valid, $"{d.action} was delivered after it was released"));
        Assert.Equal(baseJump, inside);
        Assert.Equal(baseFire, insideFire);
        Assert.Equal(baseJump, Refs(jump));
        Assert.Equal(baseFire, Refs(fire));
        GC.KeepAlive(context);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunReentrantClose(EnhancedInputMappingContext context, List<(EnhancedInputAction, bool)> delivered, EnhancedInputAction jump, EnhancedInputAction fire, out int insideFire)
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(context);
            user.ActionTriggered += action =>
            {
                delivered.Add((action, GodotObject.IsInstanceValid(action) && (action == jump || action == fire)));
                if (user.IsOpen) user.Close();
            };
            // A second handler hears the same emission after the first one closed the user.
            user.ActionTriggered += action => delivered.Add((action, GodotObject.IsInstanceValid(action) && (action == jump || action == fire)));
            host.Tick(Rig.Dt);
            Collect();
            int inside;
            Assert.True(GC.TryStartNoGCRegion(16 * 1024 * 1024));
            try
            {
                user.Feed(Rig.KeyEvent(Key.Space, true));
                host.Tick(Rig.Dt);
                inside = Refs(jump);
                insideFire = Refs(fire);
            }
            finally { GC.EndNoGCRegion(); }
            Assert.False(user.IsOpen);
            host.Tick(Rig.Dt);
            return inside;
        }
        finally { host.Free(); }
    }

    [Fact]
    public void RepeatedRelease_ReleasesOnceAndLaterEmissionsUseTheirOwnArgument()
    {
        var jump = Make.Action("jump");
        var context = Make.Context("game", Make.Bind(jump, Key.Space));
        int @base = BaseOf(jump);
        var seen = new List<EnhancedInputAction>();
        var (host, users) = Arrange(context, 1, listen: true, trigger: true, seen);
        try
        {
            var runtime = InputUser.OpenRuntime(users[0]);
            Assert.True(runtime.TryPeekState(jump, out var state) && state.SignalArgReady);
            Collect();
            Assert.Equal(@base + 1, Refs(jump));

            ReleaseTwice(runtime, state);
            Assert.False(state.SignalArgReady);
            Assert.Equal(@base, Refs(jump));   // once, not twice

            // After the release, an emission makes its own argument and releases it before returning: it never uses
            // the released one, and it does not cache a new one.
            seen.Clear();
            int inside;
            Collect();
            Assert.True(GC.TryStartNoGCRegion(16 * 1024 * 1024));
            try
            {
                Press(host, users);
                inside = Refs(jump);
            }
            finally { GC.EndNoGCRegion(); }
            Collect();
            Assert.Single(seen);
            Assert.Same(jump, seen[0]);
            Assert.False(state.SignalArgReady);
            Assert.Equal(@base, inside);
            Assert.Equal(@base, Refs(jump));
        }
        finally { host.Free(); }
        Collect();
        Assert.Equal(@base, Refs(jump));
        GC.KeepAlive(context);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ReleaseTwice(InputPlayer runtime, ActionState state)
    {
        var release = typeof(InputPlayer).GetMethod("ReleaseSignalArgs", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        release.Invoke(runtime, null);
        release.Invoke(runtime, null);
        state.ReleaseSignalArg();
    }

    [Fact]
    public void PartlyBuiltRuntimesAndUsers_TearDownCleanly()
    {
        // A runtime never parented or ticked, and a user closed before its first step, hold no argument to release.
        var lone = new InputPlayer();
        lone.Free();

        var jump = Make.Action("jump");
        var context = Make.Context("game", Make.Bind(jump, Key.Space));
        int @base = BaseOf(jump);
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(context);
            user.ActionTriggered += _ => { };
            user.Close();
            var early = host.CreateUser(InputRoute.Manual());
            early.Close();
            host.Tick(Rig.Dt);
        }
        finally { host.Free(); }
        Collect();
        Assert.Equal(@base, Refs(jump));
        GC.KeepAlive(context);
    }

    // The normal path is unchanged: an action triggered every step emits with its one cached argument. The host's own
    // step is measured with the signals off and on; emitting adds no allocation and no reference.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HeldInput_EmitsWithTheCachedArgumentWithoutAllocating(bool listen)
    {
        var jump = Make.Action("jump");
        var context = Make.Context("game", Make.Bind(jump, Key.Space));
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(context);
            int count = 0;
            if (listen) user.ActionTriggered += _ => count++;
            user.Feed(Rig.KeyEvent(Key.Space, true));
            for (int i = 0; i < 120; i++) host.Tick(Rig.Dt);
            Collect();
            int held = Refs(jump);

            long Measure(bool emit)
            {
                user.EmitActionSignals = emit;
                for (int i = 0; i < 30; i++) host.Tick(Rig.Dt);
                long bytes = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 60; i++) host.Tick(Rig.Dt);
                return GC.GetAllocatedBytesForCurrentThread() - bytes;
            }
            long off = Measure(false);
            int before = count;
            long on = Measure(true);
            Assert.Equal(listen ? 90 : 0, count - before);
            Assert.True(on <= off, $"emitting allocated: {on} bytes with the signals on, {off} with them off, over 60 steps");
            Collect();
            Assert.Equal(held, Refs(jump));
        }
        finally { host.Free(); }
        GC.KeepAlive(context);
    }
}
