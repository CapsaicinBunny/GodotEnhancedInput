using System.Reflection;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// The runtime retires the state of an action no active context binds (it keeps it, weakly, while the action resource
/// is held). What the user API reads must survive that: an activation's time for <c>WasTriggeredWithin</c>, snapshots
/// with their counts, frames, the explicit owner, the history a re-activated context finds, and a replay's result.
/// </summary>
[Collection("Godot")]
public sealed class InputUserRetirementTests
{
    private static readonly FieldInfo LiveStates = typeof(InputPlayer).GetField("_states", BindingFlags.NonPublic | BindingFlags.Instance)!;

    private static bool IsRetired(InputUser user, EnhancedInputAction action)
        => !((System.Collections.IDictionary)LiveStates.GetValue(user.State.Runtime)!).Contains(action);

    // jump is triggered and let go in "game", then "game" is swapped for "menu": a tick later jump's state is retired.
    private static (InputUser User, EnhancedInput Host, ContextHandle Game, EnhancedInputMappingContext GameContext) Retired(EnhancedInputAction jump)
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var user = host.CreateUser(InputRoute.Manual());
        var context = Make.Context("game", Make.Bind(jump, Key.Space));
        var game = user.PushContext(context);
        user.Feed(Rig.KeyEvent(Key.Space, true));
        host.Tick(Rig.Dt);
        user.Feed(Rig.KeyEvent(Key.Space, false));
        host.Tick(Rig.Dt);
        user.PushContext(Make.Context("menu"));
        game.Release();
        for (int i = 0; i < 3; i++) host.Tick(Rig.Dt);   // retired at the start of the tick after it last ran
        return (user, host, game, context);
    }

    [Fact]
    public void ARetiredAction_KeepsItsHistory_ForReadsSnapshotsAndFrames()
    {
        var jump = Make.Action("retire_jump");
        jump.KeepBufferedWhenCanceled = true;   // the context's removal is a cut: only retirement is left to test
        var (user, host, _, _) = Retired(jump);
        try
        {
            Assert.True(IsRetired(user, jump), "the state was retired");
            // Read first what does not bring the state back: a frame, then a snapshot.
            var frame = user.Process;
            host.PublishFrames(InputLoop.Process);   // a publication after the state was retired
            Assert.Equal(1ul, frame.GetState(jump).ActivationCount);
            Assert.True(double.IsFinite(frame.GetState(jump).LastTriggeredTime));
            var snapshot = user.GetState(jump);
            Assert.Equal(1ul, snapshot.ActivationCount);
            Assert.True(double.IsFinite(snapshot.LastTriggeredTime));
            Assert.Contains(user.GetAllStates(), s => s.Action == jump && s.ActivationCount == 1);
            Assert.True(IsRetired(user, jump), "reading a retired state leaves it retired");
            Assert.True(user.WasTriggeredWithin(jump, 10));
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ARetiredAction_KeepsItsExplicitOwner_AndItsHistoryWhenItsContextComesBack()
    {
        var grip = EnhancedInputAction.Custom("retire_grip");
        grip.Ownership = BindingOwnership.Explicit;
        var jump = Make.Action("retire_jump2");
        var (user, host, _, gameContext) = Retired(jump);
        try
        {
            var hands = Make.Context("hands", Make.Bind(grip, Key.G));
            hands.Bindings[0].Id = "left";
            var handsHold = user.PushContext(hands);
            user.Ownership.SelectBinding(grip, new BindingAddress(hands, "left"));
            host.Tick(Rig.Dt);
            handsHold.Release();
            for (int i = 0; i < 3; i++) host.Tick(Rig.Dt);
            Assert.True(IsRetired(user, grip), "the owner's state was retired");
            Assert.Equal(new BindingAddress(hands, "left"), user.Ownership.Get(grip).Binding);
            Assert.Equal(new BindingAddress(hands, "left"), user.GetState(grip).ExplicitOwner.Binding);
            user.PushContext(hands);   // back: the selected binding owns again
            user.Feed(Rig.KeyEvent(Key.G, true));
            host.Tick(Rig.Dt);
            Assert.True(user.Read(grip).IsPresent);

            user.PushContext(gameContext);   // back: the history it left is found again
            host.Tick(Rig.Dt);
            Assert.Equal(1ul, user.GetState(jump).ActivationCount);
            user.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);
            Assert.Equal(2ul, user.GetState(jump).ActivationCount);
        }
        finally { host.Free(); }
    }

    // A recording made across a context going away and coming back replays to the same events.
    [Fact]
    public void AReplayAcrossRetirement_GivesTheSameEvents()
    {
        var jump = Make.Action("retire_replay");
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var game = Make.Context("game", Make.Bind(jump, Key.Space));
            var menu = Make.Context("menu");
            List<string> Run(InputUser user)
            {
                var seen = new List<string>();
                user.On(jump, ActionEvents.Started | ActionEvents.Triggered | ActionEvents.Completed | ActionEvents.Canceled,
                    e => seen.Add($"{e.Event} {user.GetState(jump).ActivationCount}"));
                return seen;
            }
            var source = host.CreateUser(InputRoute.Manual());
            var hold = source.PushContext(game);
            var live = Run(source);
            source.Recording.Start();
            source.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);
            source.Feed(Rig.KeyEvent(Key.Space, false));
            host.Tick(Rig.Dt);
            hold.Release();
            source.PushContext(menu);
            host.Tick(Rig.Dt);
            host.Tick(Rig.Dt);
            source.PushContext(game);
            source.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);
            host.Tick(Rig.Dt);
            var recording = source.Recording.Stop();

            var replay = host.CreateUser(InputRoute.Manual());
            replay.PushContext(game);
            var replayed = Run(replay);
            recording.ReplayInto(replay);
            Assert.Equal(live, replayed);
            Assert.Contains("Triggered 2", live);   // the second activation counted on from the first
        }
        finally { host.Free(); }
    }

    // Publishing a user's frames does not walk the retired states: in steady state it allocates nothing, however many
    // actions have retired.
    [Fact]
    public void PublishingFrames_AllocatesNothing_WithManyRetiredActions()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            _ = user.Process;
            _ = user.Physics;
            var actions = new List<EnhancedInputAction>();
            for (int i = 0; i < 50; i++)
            {
                var action = Make.Action($"many_{i}");
                actions.Add(action);
                var hold = user.PushContext(Make.Context($"c{i}", Make.Bind(action, Key.A)));
                host.Tick(Rig.Dt);
                hold.Release();
            }
            user.PushContext(Make.Context("live", Make.Bind(Make.Action("live"), Key.Space)));
            for (int i = 0; i < 5; i++)
            {
                host.Tick(Rig.Dt);
                host.PublishFrames(InputLoop.Process);
                host.PublishFrames(InputLoop.Physics);
            }
            Assert.True(IsRetired(user, actions[0]));

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++)
            {
                host.PublishFrames(InputLoop.Process);
                host.PublishFrames(InputLoop.Physics);
            }
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
            Assert.Equal(0ul, user.Process.GetState(actions[7]).ActivationCount);   // read from what it was when it retired
            GC.KeepAlive(actions);
        }
        finally { host.Free(); }
    }

    // A host nobody publishes (out of the tree, ticked by hand) keeps only an action's latest events for its users'
    // frames: a held action does not grow them, or allocate, tick after tick.
    [Fact]
    public void UnpublishedFrames_KeepABoundedLog()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var jump = Make.Action("bounded_jump");
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("c", Make.Bind(jump, Key.A)));
            user.Feed(Rig.KeyEvent(Key.A, true));
            for (int i = 0; i < 2 * FrameData.MaxPendingEvents; i++) host.Tick(Rig.Dt);

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1100; i++) host.Tick(Rig.Dt);
            Assert.True((GC.GetAllocatedBytesForCurrentThread() - before) / 1100 < 64, "a held action allocates nothing per tick");

            host.PublishFrames(InputLoop.Process);
            Assert.True(user.WasTriggeredWithin(jump, 1));
            Assert.True(user.Process.WasTriggered(jump));
            Assert.Equal(FrameData.MaxPendingEvents, user.State.ProcessData.Find(jump).Log.Count);   // the latest only
        }
        finally { host.Free(); }
    }
}
