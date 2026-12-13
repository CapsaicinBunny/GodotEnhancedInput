using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// Phase 3, slice 3: a user's contexts, subscriptions, scopes and input (api-proposal.md §2.3, §2.5). Holds are
/// counted and a handle releases its own; ForceRemoveContext and ClearAllContexts end an activation for every holder; a switch
/// is one change; scopes release what they own; closing the user releases everything it holds.
/// </summary>
[Collection("Godot")]
public sealed class InputUserContextTests
{
    private static EnhancedInput Host() => new() { TickMode = TickMode.Manual };

    [Fact]
    public void Holds_AreCounted_AndAHandleReleasesItsOwn()
    {
        var host = Host();
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            int changes = 0;
            user.ContextsChanged += () => changes++;
            var game = Make.Context("game");
            game.DefaultPriority = 5;
            var first = user.PushContext(game);
            var second = user.PushContext(game, priority: 50);   // a hold on the activation: its priority stays
            Assert.Equal(1, changes);
            Assert.Equal(5, user.GetContextPriority(game));
            Assert.Same(user, first.User);
            Assert.Null(first.Player);

            first.Release();
            first.Release();                                   // once
            Assert.False(first.IsActive);
            Assert.True(second.IsActive);
            Assert.Contains(game, user.Contexts);
            Assert.Equal(1, changes);

            using (second) { }                                 // disposing releases too
            Assert.DoesNotContain(game, user.Contexts);
            Assert.Equal(2, changes);
            Assert.Null(user.GetContextPriority(game));
        }
        finally { host.Free(); }
    }

    [Fact]
    public void JoiningAnActivation_ReportsWhatItDidNotGet_AndSetContextPriorityChangesItForEveryHolder()
    {
        var host = Host();
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var game = Make.Context("game");
            game.DefaultPriority = 5;
            var first = user.PushContext(game, priority: 10);
            Assert.Equal(ContextConflict.None, first.Conflict);               // it started the activation
            var same = user.PushContext(game, priority: 10);
            Assert.Equal(ContextConflict.None, same.Conflict);
            var unasked = user.PushContext(game);                              // no priority asked for: nothing to miss
            Assert.Equal(ContextConflict.None, unasked.Conflict);
            var higher = user.PushContext(game, priority: 100);
            Assert.Equal(ContextConflict.Priority, higher.Conflict);
            var ignoring = user.PushContext(game, priority: 3, new ContextOptions { IgnoreHeldSourcesUntilReleased = true });
            Assert.Equal(ContextConflict.Priority | ContextConflict.Options, ignoring.Conflict);
            Assert.Equal(10, user.GetContextPriority(game));                    // the shared activation is unchanged

            int changes = 0;
            user.ContextsChanged += () => changes++;
            Assert.True(user.SetContextPriority(game, 100));
            Assert.Equal(100, user.GetContextPriority(game));
            Assert.Equal(1, changes);
            Assert.True(user.SetContextPriority(game, 100));                   // no change, no event
            Assert.Equal(1, changes);
            Assert.True(first.IsActive && higher.IsActive);
            Assert.False(user.SetContextPriority(Make.Context("menu"), 1));    // not active
        }
        finally { host.Free(); }
    }

    [Fact]
    public void RemovingAContext_EndsItForEveryHolder_AndASwitchIsOneChange()
    {
        var host = Host();
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var other = host.CreateUser(InputRoute.Manual());
            int changes = 0;
            user.ContextsChanged += () => changes++;
            var game = Make.Context("game");
            var menu = Make.Context("menu");
            var held = user.PushContext(game);
            var also = user.PushContext(game);
            Assert.True(user.ForceRemoveContext(game));
            Assert.False(held.IsActive);
            Assert.False(also.IsActive);
            Assert.False(user.ForceRemoveContext(game));
            Assert.Equal(2, changes);

            var hold = user.PushContext(game);
            changes = 0;
            var switched = user.SwitchContext(hold, menu);
            Assert.Equal(1, changes);                            // one change for the switch
            Assert.False(hold.IsActive);
            Assert.True(switched.IsActive);
            Assert.Equal(new[] { menu }, user.Contexts);

            var back = user.ForceSwitchContext(menu, game);
            Assert.False(switched.IsActive);                     // removed for every holder
            Assert.Equal(new[] { game }, user.Contexts);

            var theirs = other.PushContext(menu);
            Assert.Throws<ArgumentException>(() => user.SwitchContext(theirs, menu));
            other.Close();
            Assert.False(theirs.IsActive, "a closed user's handles hold nothing");
            Assert.Throws<ArgumentException>(() => user.SwitchContext(theirs, menu));
            user.ClearAllContexts();
            Assert.False(back.IsActive);
            Assert.Empty(user.Contexts);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void LoadingAConfiguration_HoldsItsStartupContexts_AndReleasesOnlyThose()
    {
        var host = Host();
        try
        {
            var jump = Make.Action("jump");
            var game = Make.Context("game", Make.Bind(jump, Key.Space));
            var menu = Make.Context("menu");
            var extra = Make.Context("extra");
            var first = new EnhancedInputConfig();
            first.StartupContexts.Add(game);
            first.Contexts.Add(menu);
            first.Actions.Add(jump);
            var user = host.CreateUser(InputRoute.Manual(), new InputUserOptions { Configuration = first });
            Assert.Same(first, user.Configuration);
            Assert.Equal(new[] { game }, user.Contexts);
            Assert.Same(jump, user.FindAction("jump"));
            Assert.Same(menu, user.FindContext("menu"));

            var pushedGame = user.PushContext(game);   // the game holds it too
            user.PushContext(menu);
            user.PushContext(extra);

            var second = new EnhancedInputConfig();
            second.Contexts.Add(game);
            second.Contexts.Add(menu);
            user.LoadConfiguration(second);
            Assert.Same(second, user.Configuration);
            Assert.Contains(game, user.Contexts);       // the game's hold stays: the new configuration has it
            Assert.Contains(menu, user.Contexts);
            Assert.DoesNotContain(extra, user.Contexts); // not in the new configuration
            Assert.True(pushedGame.IsActive);
            pushedGame.Release();
            Assert.DoesNotContain(game, user.Contexts);  // the old configuration's hold went with the load
        }
        finally { host.Free(); }
    }

    [Fact]
    public void Lookups_TakeAnIdFirst_AndRefuseAnAmbiguousName()
    {
        var host = Host();
        try
        {
            var a = Make.Action("fire");
            var b = Make.Action("fire");
            a.Id = "fire_a";   // two actions named alike, with ids of their own
            b.Id = "fire_b";
            var c = Make.Action("other");
            c.Id = "fire_id";
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("one", Make.Bind(a, Key.A), Make.Bind(c, Key.C)));
            user.PushContext(Make.Context("two", Make.Bind(b, Key.B)));
            Assert.Throws<ArgumentException>(() => user.FindAction("fire"));
            Assert.Same(c, user.FindAction("fire_id"));
            Assert.Same(a, user.FindAction(a.Id));
            Assert.Null(user.FindAction("nothing"));
            Assert.Throws<ArgumentException>(() => user.PushContext("nothing"));
        }
        finally { host.Free(); }
    }

    [Fact]
    public void Subscriptions_AndScopes_EndWhenReleased_AndWhenTheUserCloses()
    {
        var host = Host();
        try
        {
            var jump = Make.Action("jump");
            var context = Make.Context("game", Make.Bind(jump, Key.Space));
            var user = host.CreateUser(InputRoute.Manual());
            var seen = new List<string>();
            var all = user.On(jump, ActionEvents.Started | ActionEvents.Completed, e =>
            {
                Assert.Same(user, e.User);
                Assert.Null(e.Player);
                seen.Add(e.Event.ToString());
            });
            user.ActionTriggered += a => seen.Add("signal " + a.Name);
            user.ActionEvent += e => seen.Add("event " + e.Event);
            var scope = user.CreateScope();
            var fired = scope.OnTriggered(jump, () => seen.Add("scope"));
            var hold = scope.PushContext(context);
            Assert.Same(user, scope.User);

            user.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);
            Assert.Equal(new[] { "Started", "event Started", "scope", "event Triggered", "signal jump" }, seen);

            scope.Release();
            Assert.False(fired.IsActive);
            Assert.False(hold.IsActive);
            Assert.DoesNotContain(context, user.Contexts);
            seen.Clear();
            host.Tick(Rig.Dt);
            Assert.Equal(1, seen.Count(s => s == "event Canceled"));
            Assert.DoesNotContain("Completed", seen);   // the context went away: canceled, not completed

            var late = user.CreateScope();
            var kept = late.OnStarted(jump, () => { });
            user.Close();
            Assert.False(all.IsActive);
            Assert.False(kept.IsActive);
            Assert.False(late.IsActive);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void EventOverloadsPassArgumentsAndAllowScopedReleaseDuringDispatch()
    {
        var host = Host();
        try
        {
            var charge = Make.Action("charge");
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("game", Make.Bind(charge, Key.Space, new HoldTrigger { HoldSeconds = 1f })));
            var scope = user.CreateScope();
            int started = 0, ongoing = 0;
            user.OnStarted(charge, e =>
            {
                Assert.Same(user, e.User);
                Assert.Equal(ActionEvents.Started, e.Event);
                started++;
            });
            var subscription = scope.OnOngoing(charge, e =>
            {
                Assert.Same(charge, e.Action);
                Assert.Equal(ActionEvents.Ongoing, e.Event);
                ongoing++;
                scope.Release();
            });
            user.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);
            host.Tick(Rig.Dt);
            host.Tick(Rig.Dt);
            Assert.Equal(1, started);
            Assert.Equal(1, ongoing);
            Assert.False(subscription.IsActive);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void InputFromCode_ReachesTheActions_AndClearingCutsItOff()
    {
        var host = Host();
        try
        {
            var jump = Make.Action("jump");
            var move = Make.Action("move", ActionValueKind.Axis2D);
            var stick = Make.Action("stick", ActionValueKind.Axis2D);
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("game", Make.Bind(stick, InputSource.ForVirtual("stick"))));

            user.Inject(jump, true);
            user.StartInjecting(move, new Vector2(0f, 1f));
            user.SetVirtualControl("stick", new Vector2(1f, 0f));
            host.Tick(Rig.Dt);
            Assert.True(user.WasStarted(jump));
            Assert.Equal(new Vector2(0f, 1f), user.Read<Vector2>(move));
            Assert.Equal(new Vector2(1f, 0f), user.Read<Vector2>(stick));
            host.Tick(Rig.Dt);
            Assert.False(user.IsTriggered(jump), "an injection is for one tick");
            Assert.True(user.IsTriggered(move));

            var ends = new List<InputEndReason?>();
            user.On(move, ActionEvents.Canceled | ActionEvents.Completed, e => ends.Add(e.EndReason));
            user.ClearInput(InputEndReason.FocusLost);
            host.Tick(Rig.Dt);
            Assert.Equal(new InputEndReason?[] { InputEndReason.FocusLost }, ends);
            Assert.False(user.IsTriggered(stick));

            user.SetActionEnabled(jump, false);
            Assert.False(user.IsActionEnabled(jump));
            user.Inject(jump, true);
            host.Tick(Rig.Dt);
            Assert.False(user.WasStarted(jump), "a disabled action takes no input");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void AHandleOfAPlayer_HasNoUser()
    {
        var jump = Make.Action("jump");
        using var rig = new Rig();
        var handle = rig.Player.PushContext(Make.Context("game", Make.Bind(jump, Key.Space)));
        Assert.Null(handle.User);
        Assert.Same(rig.Player, handle.Player);
        handle.Release();
        Assert.False(handle.IsActive);
        Assert.Empty(rig.Player.GetContexts());
    }

    [Fact]
    public void ReloadingTheConfiguration_ChangesNothing_AndKeepsABufferedPress()
    {
        var host = Host();
        try
        {
            var jump = Make.Action("jump");
            var game = Make.Context("game", Make.Bind(jump, Key.Space));
            var config = new EnhancedInputConfig();
            config.StartupContexts.Add(game);
            var user = host.CreateUser(InputRoute.Manual(), new InputUserOptions { Configuration = config });
            int changes = 0;
            user.ContextsChanged += () => changes++;
            user.Feed(Rig.KeyEvent(Key.Space, true));
            user.Feed(Rig.KeyEvent(Key.Space, false));
            host.Tick(Rig.Dt);
            user.LoadConfiguration(config);
            Assert.Equal(0, changes);
            Assert.Equal(new[] { game }, user.Contexts);
            Assert.True(user.TryConsumeBufferedTrigger(jump, 1.0), "the startup context was never removed: its buffered press stays");

            user.LoadConfiguration(config, activateStartupContexts: false);   // the configuration lets go of it
            Assert.Equal(1, changes);
            Assert.Empty(user.Contexts);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ReleasingAScope_IsOneChange()
    {
        var host = Host();
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var scope = user.CreateScope();
            scope.PushContext(Make.Context("a"));
            scope.PushContext(Make.Context("b"));
            int changes = 0;
            user.ContextsChanged += () => changes++;
            scope.Release();
            Assert.Equal(1, changes);
            Assert.Empty(user.Contexts);
        }
        finally { host.Free(); }
    }

    private sealed class Badge : ICustomInputPayload
    {
        public string TypeId => "badge";
        public System.Text.Json.Nodes.JsonNode ToJson() => new System.Text.Json.Nodes.JsonObject();
        public Variant ToVariant() => default;
    }

    private sealed class Other : ICustomInputPayload
    {
        public string TypeId => "other";
        public System.Text.Json.Nodes.JsonNode ToJson() => new System.Text.Json.Nodes.JsonObject();
        public Variant ToVariant() => default;
    }

    [Fact]
    public void ACustomPayload_ReadsAsItsOwnType_AndAnotherTypeIsAnError()
    {
        var host = Host();
        try
        {
            var badge = Make.Action("badge", ActionValueKind.Custom);
            var user = host.CreateUser(InputRoute.Manual());
            var payload = new Badge();
            user.Inject(badge, ActionValue.FromCustom(payload, ActionValueFlags.Present | ActionValueFlags.Valid | ActionValueFlags.Actuated));
            host.Tick(Rig.Dt);
            Assert.Same(payload, user.Read<Badge>(badge));
            Assert.Same(payload, user.Read<ICustomInputPayload>(badge));
            Assert.Throws<InvalidCastException>(() => user.Read<Other>(badge));
            Assert.False(user.TryRead<Other>(badge, out _));
        }
        finally { host.Free(); }
    }

    private sealed class Throwing : IDisposable
    {
        public bool Disposed;
        public void Dispose()
        {
            Disposed = true;
            throw new InvalidOperationException("boom");
        }
    }

    [Fact]
    public void ReleasingAScope_ReleasesEveryItem_EvenWhenOneThrows()
    {
        var host = Host();
        try
        {
            var jump = Make.Action("jump");
            var user = host.CreateUser(InputRoute.Manual());
            var scope = user.CreateScope();
            var hold = scope.PushContext(Make.Context("a"));
            var first = new Throwing();
            scope.Keep(first);
            var subscription = scope.OnTriggered(jump, () => { });
            var second = new Throwing();
            scope.Keep(second);
            var error = Assert.Throws<AggregateException>(scope.Release);
            Assert.Equal(2, error.InnerExceptions.Count);
            Assert.True(first.Disposed && second.Disposed);
            Assert.False(hold.IsActive);
            Assert.False(subscription.IsActive);
            Assert.False(scope.IsActive);
            scope.Release();   // done: nothing left to throw

            // Disposing a scope whose item throws never throws (the error is reported), and still disposes the wrapper.
            var other = user.CreateScope();
            var item = new Throwing();
            other.Keep(item);
            other.Dispose();
            Assert.True(item.Disposed);
            Assert.False(GodotObject.IsInstanceValid(other));
        }
        finally { host.Free(); }
    }

    [Fact]
    public void DisposedHandles_ScopesAndSubscriptions_ThrowOnEveryMember()
    {
        var host = Host();
        try
        {
            var jump = Make.Action("jump");
            var user = host.CreateUser(InputRoute.Manual());
            var objects = new GodotObject[] { user.PushContext(Make.Context("a")), user.CreateScope(), user.On(jump, ActionEvents.Triggered, _ => { }) };
            foreach (var target in objects)
            {
                target.Dispose();
                var type = target.GetType();
                var members = type.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly)
                    .Where(m => !m.IsGenericMethodDefinition && m.Name != nameof(ToString));
                Assert.Contains("disposed handle", target.ToString());   // like InputUser's: it says so instead of throwing
                foreach (var m in members)
                {
                    var args = m.GetParameters().Select(p => p.ParameterType == typeof(EnhancedInputAction) ? jump
                        : p.ParameterType == typeof(EnhancedInputMappingContext) ? Make.Context("b")
                        : p.ParameterType == typeof(Action) ? (object)(Action)(() => { })
                        : p.ParameterType == typeof(Action<ActionEventArgs>) ? (Action<ActionEventArgs>)(_ => { })
                        : p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null).ToArray();
                    Exception error = null;
                    try { m.Invoke(target, args); }
                    catch (System.Reflection.TargetInvocationException e) { error = e.InnerException; }
                    Assert.True(error is ObjectDisposedException, $"{type.Name}.{m.Name} on a disposed handle: {error?.GetType().Name ?? "no error"}");
                }
            }
            Assert.Empty(user.Contexts);   // disposing released the hold
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ASubscriptionDisposedInItsOwnCallback_EndsWithoutBreakingTheDispatch()
    {
        var host = Host();
        try
        {
            var jump = Make.Action("jump");
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("game", Make.Bind(jump, Key.Space)));
            var seen = new List<string>();
            ActionSubscription self = null;
            self = user.On(jump, ActionEvents.Started | ActionEvents.Triggered, e => { seen.Add("self " + e.Event); self.Dispose(); });
            user.On(jump, ActionEvents.Started | ActionEvents.Triggered, e => seen.Add("other " + e.Event));
            user.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);
            Assert.Equal(new[] { "self Started", "other Started", "other Triggered" }, seen);
        }
        finally { host.Free(); }
    }
}
