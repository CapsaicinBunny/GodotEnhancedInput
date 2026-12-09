using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// Phase 3, slice 4: a user's Recording and Diagnostics (api-proposal.md §2.3). A recording of one user replays into
/// another to the same events; GDScript records and replays through files; diagnostics observe the user and never
/// steer it.
/// </summary>
[Collection("Godot")]
public sealed class InputUserRecordingTests
{
    private static List<string> Watch(InputUser user, EnhancedInputAction action)
    {
        var seen = new List<string>();
        user.On(action, ActionEvents.Started | ActionEvents.Triggered | ActionEvents.Completed, e => seen.Add(e.Event.ToString()));
        return seen;
    }

    [Fact]
    public void ARecording_ReplaysIntoAnotherUser_ToTheSameEvents()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var jump = Make.Action("jump");
            var game = Make.Context("game", Make.Bind(jump, Key.Space));
            var source = host.CreateUser(InputRoute.Manual());
            source.PushContext(game);
            var live = Watch(source, jump);
            Assert.False(source.Recording.IsRecording);
            source.Recording.Start("test");
            Assert.True(source.Recording.IsRecording);
            source.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);
            host.Tick(Rig.Dt);
            source.Feed(Rig.KeyEvent(Key.Space, false));
            host.Tick(Rig.Dt);
            var recording = source.Recording.Stop();
            Assert.NotNull(recording);
            Assert.Equal(3, recording.Ticks.Count);
            Assert.Empty(recording.Ticks[1].Inputs);
            Assert.NotSame(recording.Ticks[0].Inputs, recording.Ticks[2].Inputs);
            Assert.False(source.Recording.IsRecording);

            var replay = host.CreateUser(InputRoute.Manual());
            replay.PushContext(game);
            var replayed = Watch(replay, jump);
            int finished = 0;
            replay.Recording.ReplayFinished += () => finished++;
            replay.Recording.StartReplay(recording);
            Assert.True(replay.Recording.IsReplaying);
            replay.Feed(Rig.KeyEvent(Key.Space, true));   // live input is ignored during a replay
            for (int i = 0; i < 5 && replay.Recording.IsReplaying; i++) host.Tick(Rig.Dt);
            Assert.False(replay.Recording.IsReplaying);
            Assert.Equal(1, finished);
            Assert.Equal(live, replayed);

            var third = host.CreateUser(InputRoute.Manual());
            third.PushContext(game);
            var direct = Watch(third, jump);
            recording.ReplayInto(third);
            Assert.Equal(live, direct);
        }
        finally { host.Free(); }
    }

    private const string RecordSource = """
        extends RefCounted
        func record(user) -> bool:
            return user.recording.start("")
        func stop(user, path: String) -> int:
            return user.recording.stop(path)
        func replay(user, path: String) -> bool:
            return user.recording.replay_file(path)
        """;

    [Fact]
    public void GDScript_RecordsToAFile_AndReplaysIt()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        string path = $"user://test_recording_{Guid.NewGuid():N}.json";
        try
        {
            var jump = Make.Action("jump");
            var game = Make.Context("game", Make.Bind(jump, Key.Space));
            var source = host.CreateUser(InputRoute.Manual());
            source.PushContext(game);
            var script = new GDScript { SourceCode = RecordSource };
            Assert.Equal(Error.Ok, script.Reload());
            var runner = new RefCounted();
            runner.SetScript(script);
            Assert.True(runner.Call("record", source).AsBool());
            source.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);
            Assert.Equal((int)Error.Ok, runner.Call("stop", source, path).AsInt32());
            Assert.Equal((int)Error.DoesNotExist, runner.Call("stop", source, path).AsInt32());   // nothing is recorded now

            var replay = host.CreateUser(InputRoute.Manual());
            replay.PushContext(game);
            Assert.True(runner.Call("replay", replay, path).AsBool());
            host.Tick(Rig.Dt);
            Assert.True(replay.WasStarted(jump));
            Assert.False(runner.Call("replay", replay, "user://no_such_recording.json").AsBool());
        }
        finally
        {
            host.Free();
            DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(path));
        }
    }

    [Fact]
    public void Diagnostics_ObserveTheUser()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var jump = Make.Action("jump");
            var user = host.CreateUser(InputRoute.Manual(), new InputUserOptions { Name = "probe" });
            user.PushContext(Make.Context("game", Make.Bind(jump, Key.Space)));
            var diagnostics = user.Diagnostics;
            var profiler = diagnostics.StartProfiling(10);
            Assert.True(diagnostics.IsProfiling);
            Assert.Same(profiler, diagnostics.Profiler);
            user.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);
            Assert.Equal(1ul, diagnostics.TickCount);
            Assert.Equal(Rig.Dt, diagnostics.LastDelta, 6);
            Assert.True(diagnostics.LastTickSteps >= 1);
            Assert.True(diagnostics.PlanCompileCount >= 1);
            Assert.Equal(1f, diagnostics.ReadRaw(SourceKey.ForKey(Key.Space)).X);
            Assert.Contains("jump", diagnostics.DescribeState());
            Assert.Same(profiler, diagnostics.StopProfiling());
            Assert.False(diagnostics.IsProfiling);

            user.Close();
            Assert.Equal(0ul, diagnostics.TickCount);
            Assert.Contains("closed", diagnostics.DescribeState());
            Assert.Throws<ObjectDisposedException>(() => diagnostics.StartProfiling());
        }
        finally { host.Free(); }
    }

    // A replayed press whose callback closes the user, replayed at once with ReplayInto: the close finishes (Closed once,
    // the user gone from the host), it does not wait in Closing for the host's tick.
    [Fact]
    public void AUserClosedFromACallbackDuringReplayInto_Closes()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var leave = Make.Action("leave");
            var game = Make.Context("game", Make.Bind(leave, Key.Escape));
            var source = host.CreateUser(InputRoute.Manual());
            source.PushContext(game);
            source.Recording.Start();
            host.Tick(Rig.Dt);
            source.Feed(Rig.KeyEvent(Key.Escape, true));
            host.Tick(Rig.Dt);
            host.Tick(Rig.Dt);
            var recording = source.Recording.Stop();

            var replay = host.CreateUser(InputRoute.Manual());
            replay.PushContext(game);
            int closed = 0;
            replay.Closed += () => closed++;
            replay.On(leave, ActionEvents.Started, _ => replay.Close());
            recording.ReplayInto(replay);
            Assert.Equal(1, closed);
            Assert.False(replay.IsOpen);
            Assert.DoesNotContain(replay, host.Users);
        }
        finally { host.Free(); }
    }

    // Diagnostics observe, never steer: the modifier memory they give is a copy.
    [Fact]
    public void Diagnostics_GiveACopyOfAModifiersMemory()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var throttle = Make.Action("throttle", ActionValueKind.Axis1D);
            var smoothing = new SmoothingModifier();
            var binding = Make.Bind(throttle, Key.T, smoothing);
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("game", binding));
            user.Feed(Rig.KeyEvent(Key.T, true));
            host.Tick(Rig.Dt);
            host.Tick(Rig.Dt);
            var first = user.Diagnostics.GetModifierMemory(binding, smoothing, throttle);
            Assert.NotNull(first);
            int before = first.SampleCount;
            bool had = first.HasPrevious;
            first.Reset();
            var second = user.Diagnostics.GetModifierMemory(binding, smoothing, throttle);
            Assert.Equal(before, second.SampleCount);
            Assert.Equal(had, second.HasPrevious);
            Assert.NotSame(first, second);
        }
        finally { host.Free(); }
    }
}
