using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// Phase 3, slice 3: a user's reads (api-proposal.md §2.3, §2.4, §2.5, §2.9). One query vocabulary on the user for the
/// latest tick; Read, Read&lt;T&gt; and TryRead&lt;T&gt; with the strict conversion table; immutable snapshots with counts and
/// the ordered event log; Process and Physics frames that show what happened between two publications.
/// </summary>
[Collection("Godot")]
public sealed class InputUserReadTests
{
    private static EnhancedInput Host() => new() { TickMode = TickMode.Manual };

    private static InputUser UserWith(EnhancedInput host, params ActionBinding[] bindings)
    {
        var user = host.CreateUser(InputRoute.Manual());
        user.PushContext(Make.Context("game", bindings));
        return user;
    }

    [Fact]
    public void SharedCustomStagesKeepSeparateMemoryAcrossUsersAndBindingSlots()
    {
        var host = Host();
        try
        {
            var modifier = new MemoryProbeModifier();
            var trigger = new MemoryProbeTrigger();
            var left = Make.Action("left");
            var right = Make.Action("right");
            var context = Make.Context("shared",
                Make.Bind(left, Key.A, modifier, trigger), Make.Bind(right, Key.D, modifier, trigger));
            var first = host.CreateUser(InputRoute.Manual());
            var second = host.CreateUser(InputRoute.Manual());
            first.PushContext(context);
            second.PushContext(context);

            host.Tick(Rig.Dt);

            Assert.Equal(4, modifier.Seen.Count);
            Assert.Equal(4, trigger.Seen.Count);
            host.Tick(Rig.Dt);
            Assert.Equal(4, modifier.Seen.Count);
            Assert.Equal(4, trigger.Seen.Count);
        }
        finally { host.Free(); }
    }

    public partial class MemoryProbeModifier : InputModifier
    {
        public HashSet<ModifierMemory> Seen { get; } = new();

        public override Vector4 Apply(Vector4 value, in ModifierContext context)
        {
            Seen.Add(context.Memory);
            return value;
        }
    }

    public partial class MemoryProbeTrigger : InputTrigger
    {
        public HashSet<TriggerMemory> Seen { get; } = new();

        protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
        {
            Seen.Add(context.Memory);
            return TriggerPhase.Idle;
        }
    }

    [Fact]
    public void TheQueries_AnswerForTheLatestTick()
    {
        var host = Host();
        try
        {
            var jump = Make.Action("jump");
            var user = UserWith(host, Make.Bind(jump, Key.Space));
            user.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);
            Assert.True(user.WasPressed(jump));
            Assert.True(user.WasStarted(jump));
            Assert.True(user.WasTriggered(jump));
            Assert.True(user.IsTriggered(jump));
            Assert.True(user.IsInputDown(jump));
            Assert.Equal(TriggerPhase.Triggered, user.GetPhase(jump));
            Assert.True(user.HasBufferedTrigger(jump, 0.1));
            Assert.True(user.TryConsumeBufferedTrigger(jump, 0));
            Assert.False(user.TryConsumeBufferedTrigger(jump, 0), "an activation is consumed once");

            host.Tick(Rig.Dt);
            Assert.False(user.WasPressed(jump), "an edge is for its tick");
            Assert.True(user.IsInputDown(jump));

            user.Feed(Rig.KeyEvent(Key.Space, false));
            host.Tick(Rig.Dt);
            Assert.True(user.WasReleased(jump));
            Assert.True(user.WasCompleted(jump));
            Assert.False(user.WasCanceled(jump));
            Assert.False(user.IsTriggered(jump));
            Assert.Throws<ArgumentNullException>(() => user.WasPressed(null));
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ReadT_ConvertsStrictly_AndTryReadNeverThrowsForAConversion()
    {
        var host = Host();
        try
        {
            var jump = Make.Action("jump");
            var throttle = Make.Action("throttle", ActionValueKind.Axis1D);
            var move = Make.Action("move", ActionValueKind.Axis2D);
            var look = Make.Action("look", ActionValueKind.Axis3D);
            var turn = Make.Action("turn", ActionValueKind.Euler);
            var user = UserWith(host, Make.Bind(jump, Key.Space), Make.Bind(throttle, Key.T), Make.Bind(move, InputSourcePath.Parse("wasd")));
            user.Feed(Rig.KeyEvent(Key.Space, true));
            user.Feed(Rig.KeyEvent(Key.T, true));
            user.Feed(Rig.KeyEvent(Key.D, true));
            user.Inject(turn, new Vector3(0.5f, 0f, 0f));
            host.Tick(Rig.Dt);

            Assert.True(user.Read<bool>(jump));
            Assert.Equal(1f, user.Read<float>(jump));                         // a button reads 0 or 1
            Assert.Equal(1f, user.Read<float>(throttle));
            Assert.Equal(new Vector2(1f, 0f), user.Read<Vector2>(throttle));  // narrower kinds widen with zeros
            Assert.Equal(new Vector2(1f, 0f), user.Read<Vector2>(move));
            Assert.Equal(new Vector4(1f, 0f, 0f, 0f), user.Read<Vector4>(move));
            Assert.Equal(new Vector3(0.5f, 0f, 0f), user.Read<Vector3>(turn)); // Euler angles in radians
            Assert.True(user.Read<Quaternion>(turn).IsEqualApprox(Quaternion.FromEuler(new Vector3(0.5f, 0f, 0f))));

            Assert.Throws<InvalidCastException>(() => user.Read<Vector2>(jump));       // a button is not a vector
            Assert.Throws<InvalidCastException>(() => user.Read<float>(move));         // a wider kind is incompatible
            Assert.Throws<InvalidCastException>(() => user.Read<Quaternion>(look));    // positions are never rotations
            Assert.Throws<NotSupportedException>(() => user.Read<double>(throttle));
            Assert.False(user.TryRead<Vector2>(jump, out _));
            Assert.False(user.TryRead<double>(throttle, out _));
            Assert.True(user.TryRead<Vector2>(move, out var moved));
            Assert.Equal(new Vector2(1f, 0f), moved);
            Assert.True(user.TryRead<float>(throttle, out _));

            // An action the user has no state for reads neutral: Read gives it, TryRead says there is none.
            Assert.Equal(Vector3.Zero, user.Read<Vector3>(look));
            Assert.False(user.TryRead<Vector3>(look, out _));
            Assert.True(user.TryRead<InputSample>(move, out var sample));
            Assert.Equal(new Vector2(1f, 0f), sample.Value.AsVector2());
            Assert.Throws<ArgumentNullException>(() => user.Read<bool>(null));
        }
        finally { host.Free(); }
    }

    [Fact]
    public void Options_ReadTheirIndexAndId_AndTheDefaultIsNotAValue()
    {
        var host = Host();
        try
        {
            var mode = Make.Action("mode", ActionValueKind.Enum);
            mode.Options.Add(new InputEnumOption { Id = "walk" });
            mode.Options.Add(new InputEnumOption { Id = "run" });
            var user = host.CreateUser(InputRoute.Manual());
            Assert.Equal(0, user.Read<int>(mode));            // only the default stands in
            Assert.Equal("walk", user.Read<string>(mode));
            Assert.False(user.TryRead<int>(mode, out _));

            user.Inject(mode, 1f);
            host.Tick(Rig.Dt);
            Assert.Equal(1, user.Read<int>(mode));
            Assert.Equal("run", user.Read<string>(mode));
            Assert.True(user.TryRead<string>(mode, out var id));
            Assert.Equal("run", id);
            Assert.Throws<InvalidCastException>(() => user.Read<float>(mode));
        }
        finally { host.Free(); }
    }

    [Fact]
    public void AClosedUser_ReadsNeutral_AndRejectsChanges()
    {
        var host = Host();
        try
        {
            var jump = Make.Action("jump");
            var move = Make.Action("move", ActionValueKind.Axis2D);
            var user = UserWith(host, Make.Bind(jump, Key.Space), Make.Bind(move, InputSourcePath.Parse("wasd")));
            user.Feed(Rig.KeyEvent(Key.Space, true));
            user.Feed(Rig.KeyEvent(Key.W, true));
            host.Tick(Rig.Dt);
            var process = user.Process;
            host.PublishFrames(InputLoop.Process);
            Assert.True(process.WasPressed(jump));
            user.Close();

            Assert.False(user.IsTriggered(jump));
            Assert.False(user.IsInputDown(jump));
            Assert.Equal(Vector2.Zero, user.Read<Vector2>(move));
            Assert.False(user.TryRead<Vector2>(move, out _));
            Assert.False(user.TryConsumeBufferedTrigger(jump, 0));
            Assert.Empty(user.Contexts);
            Assert.Empty(user.GetAllStates());
            Assert.Equal(0, user.GetState(jump).PressCount);
            Assert.False(process.WasPressed(jump), "a closed user's frame reads as empty");
            Assert.Same(process, user.Process);
            Assert.Throws<InvalidCastException>(() => user.Read<Vector2>(jump));   // a type error is still one

            Assert.Throws<ObjectDisposedException>(() => user.PushContext(Make.Context("menu")));
            Assert.Throws<ObjectDisposedException>(() => user.Inject(jump, true));
            Assert.Throws<ObjectDisposedException>(() => user.StartInjecting(move, Vector2.One));
            Assert.Throws<ObjectDisposedException>(() => user.On(jump, ActionEvents.Triggered, _ => { }));
            Assert.Throws<ObjectDisposedException>(() => user.SetVirtualControl("stick", Vector2.One));
            Assert.Throws<ObjectDisposedException>(() => user.ClearInput());
            Assert.Throws<ObjectDisposedException>(() => user.SetActionEnabled(jump, false));
            Assert.Throws<ObjectDisposedException>(() => user.Feed(Rig.KeyEvent(Key.Space, true)));
            Assert.Throws<ObjectDisposedException>(() => user.CreateScope());
            Assert.Throws<ObjectDisposedException>(() => user.LoadConfiguration(null));
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ASnapshot_OwnsItsData_AndCountsTheLatestTick()
    {
        var host = Host();
        try
        {
            var jump = Make.Action("jump");
            var binding = Make.Bind(jump, Key.Space);
            binding.Id = "jump_space";
            var context = Make.Context("game", binding);
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(context);
            // Three taps in one tick.
            for (int i = 0; i < 3; i++)
            {
                user.Feed(Rig.KeyEvent(Key.Space, true));
                user.Feed(Rig.KeyEvent(Key.Space, false));
            }
            host.Tick(Rig.Dt);
            var state = user.GetState(jump);
            Assert.Equal(3, state.PressCount);
            Assert.Equal(3, state.ReleaseCount);
            Assert.Equal(3, state.StartedCount);
            Assert.Equal(3, state.CompletedCount);
            Assert.False(state.IsInputDown);
            Assert.Equal(new[] { ActionEvents.Started, ActionEvents.Triggered, ActionEvents.Completed },
                state.EventLog.Take(3).Select(r => r.Event));
            Assert.Equal(InputEndReason.Released, state.EventLog[2].EndReason);
            Assert.Equal(context, state.EventLog[0].Provenance.Context);
            Assert.Equal(new BindingAddress(context, "jump_space"), state.EventLog[0].Provenance.Address);
            Assert.Equal(new BindingAddress(context, "jump_space"), state.Provenance.Address);
            Assert.True(state.EventLog.Zip(state.EventLog.Skip(1)).All(p => p.First.Time <= p.Second.Time), "the log is in order");
            Assert.Equal(3ul, state.ActivationCount);

            user.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);
            Assert.Equal(3, state.PressCount);                 // the copy never changes
            Assert.False(state.IsInputDown);
            Assert.Equal(1, user.GetState(jump).PressCount);   // a new one counts the new tick
            Assert.Contains(user.GetAllStates(), s => s.Action == jump && s.IsInputDown);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void Frames_ShowWhatHappenedBetweenTwoPublications()
    {
        var host = Host();
        try
        {
            var jump = Make.Action("jump");
            var throttle = Make.Action("throttle", ActionValueKind.Axis1D);
            var user = UserWith(host, Make.Bind(jump, Key.Space), Make.Bind(throttle, Key.T));
            var physics = user.Physics;
            Assert.Equal(0ul, physics.Epoch);
            Assert.Same(user, physics.User);
            Assert.Equal(InputLoop.Physics, physics.Loop);

            // A tap in a frame with no physics step is seen by the next step, once.
            user.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);
            Assert.False(physics.WasPressed(jump), "nothing is published yet: a user made mid-frame reads empty views");
            user.Feed(Rig.KeyEvent(Key.Space, false));
            host.Tick(Rig.Dt);
            user.Feed(Rig.KeyEvent(Key.Space, true));
            user.Feed(Rig.KeyEvent(Key.Space, false));
            user.Feed(Rig.KeyEvent(Key.T, true));
            host.Tick(Rig.Dt);
            host.PublishFrames(InputLoop.Physics);
            Assert.Equal(1ul, physics.Epoch);
            Assert.True(physics.WasPressed(jump));
            Assert.True(physics.WasReleased(jump));
            Assert.False(physics.IsInputDown(jump));
            var counted = physics.GetState(jump);
            Assert.Equal(2, counted.PressCount);
            Assert.Equal(2, counted.ReleaseCount);
            Assert.Equal(2, counted.StartedCount);
            Assert.Equal(1f, physics.Read<float>(throttle));

            // The value is the publication's: a tick after it does not change what the frame reads.
            user.Feed(Rig.KeyEvent(Key.T, false));
            host.Tick(Rig.Dt);
            Assert.Equal(0f, user.Read<float>(throttle));
            Assert.Equal(1f, physics.Read<float>(throttle));
            Assert.True(physics.TryRead<float>(throttle, out _));

            host.PublishFrames(InputLoop.Physics);
            Assert.False(physics.WasPressed(jump), "a press is seen by one publication");
            Assert.Equal(0f, physics.Read<float>(throttle));
            Assert.False(user.Process.WasPressed(jump), "the process view has not been published");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ADisposedFrame_ThrowsOnEveryMember_AndTheUserHandsOutAFreshOne()
    {
        var host = Host();
        try
        {
            var jump = Make.Action("jump");
            var user = UserWith(host, Make.Bind(jump, Key.Space));
            user.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);
            host.PublishFrames(InputLoop.Process);
            var frame = user.Process;
            frame.Dispose();
            Assert.Throws<ObjectDisposedException>(() => frame.WasPressed(jump));
            Assert.Throws<ObjectDisposedException>(() => frame.Epoch);
            var fresh = user.Process;
            Assert.NotSame(frame, fresh);
            Assert.True(fresh.WasPressed(jump), "the fresh handle reads the same frame");
            Assert.Equal(1ul, fresh.Epoch);
        }
        finally { host.Free(); }
    }

    // A frame's snapshot is immutable, provenance included: the device is resolved at the publication, so a different
    // pad that reconnects under the same index later never changes whom the published input came from.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LazyLoopViewsCreatedInACallbackKeepExactCounts(bool processAlreadyExists)
    {
        var jump = Make.Action("jump");
        using var rig = new Rig().Add(Make.Context("Gameplay", Make.Bind(jump, Key.Space)));
        var player = rig.Player;
        InputFrame process = processAlreadyExists ? player.ProcessFrame : null;
        InputFrame physics = null;
        ActionSnapshot callbackSnapshot = null;
        using var subscription = player.Bind(jump, ActionEvents.Started, _ =>
        {
            if (physics != null) return;
            process ??= player.ProcessFrame;
            physics = player.PhysicsFrame;
            callbackSnapshot = physics.GetState(jump);
        });

        rig.Press(Key.Space).Release(Key.Space).Press(Key.Space).Release(Key.Space).Tick();
        Assert.NotNull(callbackSnapshot);
        Assert.Equal(1, callbackSnapshot.PressCount);
        Assert.Equal(0, callbackSnapshot.ReleaseCount);
        player.PublishFrameIfUsed(InputLoop.Process);
        player.PublishFrameIfUsed(InputLoop.Physics);

        foreach (var frame in new[] { process, physics })
        {
            var state = frame.GetState(jump);
            Assert.Equal(2, state.PressCount);
            Assert.Equal(2, state.ReleaseCount);
            Assert.Equal(2, state.StartedCount);
            Assert.Equal(2, state.CompletedCount);
            Assert.Equal(0, state.CanceledCount);
        }
        Assert.Equal(1, callbackSnapshot.PressCount);
        Assert.Equal(0, callbackSnapshot.ReleaseCount);
    }

    [Fact]
    public void CallbackRecompilationKeepsTheCapturedBindingAddressAndSource()
    {
        var jump = Make.Action("jump");
        var primary = Make.Bind(jump, Key.Space);
        primary.Id = "primary";
        var alternate = Make.Bind(jump, Key.Enter);
        alternate.Id = "alternate";
        var context = Make.Context("Gameplay", primary, alternate);
        using var rig = new Rig().Add(context);
        var player = rig.Player;
        ActionSnapshot captured = null;
        using var subscription = player.Bind(jump, ActionEvents.Started, _ =>
        {
            if (captured != null) return;
            captured = player.SnapshotOf(jump);
            primary.Id = "renamed";
            context.Bindings[0] = alternate;
            context.Bindings[1] = primary;
            context.NotifyBindingsChanged();
        });

        rig.Press(Key.Space).Tick();
        Assert.NotNull(captured);
        Assert.Equal(new BindingAddress(context, "primary"), captured.Provenance.Address);
        Assert.Equal(SourceKey.ForKey(Key.Space), captured.Provenance.Source);
        var started = Assert.Single(captured.EventLog);
        Assert.Equal(new BindingAddress(context, "primary"), started.Provenance.Address);
        Assert.Equal(SourceKey.ForKey(Key.Space), started.Provenance.Source);
        Assert.Equal(new BindingAddress(context, "renamed"), player.SnapshotOf(jump).Provenance.Address);
    }

    [Fact]
    public void AFramesProvenance_IsTakenAtThePublication_NotWhenItIsRead()
    {
        var host = Host();
        try
        {
            var jump = Make.Action("jump");
            host.NotifyJoypadConnection(0, true, "guid-a", "serial-a", "Pad A");
            var padA = host.GetJoypadDevice(0);
            var user = host.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyJoypad));
            var binding = Make.Bind(jump, InputSource.ForJoyButton(JoyButton.A));
            binding.Id = "original";
            var context = Make.Context("game", binding);
            user.PushContext(context);
            host.FeedEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.A, Pressed = true });
            host.Tick(Rig.Dt);
            host.PublishFrames(InputLoop.Physics);
            var held = user.Physics.GetState(jump);
            Assert.Same(padA, held.Provenance.Device);
            Assert.Equal(new BindingAddress(context, "original"), held.Provenance.Address);

            binding.Id = "renamed";
            host.NotifyJoypadConnection(0, false);
            host.NotifyJoypadConnection(0, true, "guid-b", "serial-b", "Pad B");   // another pad, the same index
            Assert.NotSame(padA, host.GetJoypadDevice(0));
            var later = user.Physics.GetState(jump);
            Assert.Same(padA, later.Provenance.Device);
            Assert.Equal(new BindingAddress(context, "original"), later.Provenance.Address);
            Assert.Equal(padA.Id, later.Provenance.DeviceId);
            Assert.Equal(padA.Id, held.Provenance.DeviceId);
        }
        finally { host.Free(); }
    }
}
