using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// #169, the generated signal emitters (<c>Emit&lt;Signal&gt;Signal</c>, tools/BindingGenerator SignalEmitters): what they release
/// and what they must leave alone. The measure is <see cref="SignalArgumentReleaseTests"/>'s: the native count of each
/// object right after the call, against the count once the finalizers have run, in a no-GC region. The negative controls
/// show that measure catching the original defect, a plain EmitSignal with implicit variants.
/// </summary>
[Collection("Godot")]
public sealed class SignalEmitterLifetimeTests
{
    private static int RefsOf(GodotObject o) => o is RefCounted r ? r.GetReferenceCount() : -1;

    /// <summary>The objects whose count changed once the finalizers ran after <paramref name="act"/> (second run, no GC inside).</summary>
    private static List<string> LeftForTheFinalizer(Func<IEnumerable<GodotObject>> act)
    {
        act();
        LifecycleBoundsTests.Collect();
        List<GodotObject> objects;
        int[] inside;
        Assert.True(GC.TryStartNoGCRegion(16 * 1024 * 1024));
        try
        {
            objects = act().Where(o => o != null).Distinct().ToList();
            inside = objects.Select(RefsOf).ToArray();
        }
        finally { GC.EndNoGCRegion(); }
        LifecycleBoundsTests.Collect();
        return objects.Select((o, i) => (o, i)).Where(x => RefsOf(x.o) != inside[x.i])
            .Select(x => $"{x.o.GetType().Name}: {inside[x.i]} right after, {RefsOf(x.o)} once the finalizers ran").ToList();
    }

    private static (EnhancedInput Host, InputDeviceInfo Pad) HostWithPad(string serial)
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        host.NotifyJoypadConnection(0, true, "guid-" + serial, serial, "Pad");
        return (host, host.GetJoypadDevice(0));
    }

    // ------------------------------------------------------------------ negative controls

    [Fact]
    public void NegativeControl_APlainEmitSignal_LeavesItsArgumentForTheFinalizer()
    {
        var (host, pad) = HostWithPad("neg-1");
        try
        {
            var left = LeftForTheFinalizer(() =>
            {
                host.EmitSignal(EnhancedInput.SignalName.DeviceConnectionChanged, pad, true);
                return new GodotObject[] { pad };
            });
            Assert.NotEmpty(left);   // the measure sees the defect the emitters remove
        }
        finally { host.Free(); }
    }

    // ------------------------------------------------------------------ what the emitters release

    [Fact]
    public void Emitter_ReleasesTheVariantsItMakes()
    {
        var (host, pad) = HostWithPad("raise-1");
        try
        {
            var heard = new List<GodotObject>();
            host.DeviceConnectionChanged += (d, _) => heard.Add(d);
            var left = LeftForTheFinalizer(() =>
            {
                heard.Clear();
                host.EmitDeviceConnectionChangedSignal(pad, true);
                Assert.Same(pad, Assert.Single(heard));
                return new GodotObject[] { pad };
            });
            Assert.Empty(left);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void Emitter_LeavesTheCallersObjectAlone()
    {
        var (host, pad) = HostWithPad("raise-2");
        try
        {
            int before = pad.GetReferenceCount();
            host.EmitDeviceConnectionChangedSignal(pad, true);
            Assert.True(GodotObject.IsInstanceValid(pad));
            Assert.Equal(before, pad.GetReferenceCount());
        }
        finally { host.Free(); }
    }

    [Fact]
    public void Emitter_KeepsTheSignalsNameTypesOrderAndValues_ForEveryKindOfListener()
    {
        var (host, pad) = HostWithPad("raise-3");
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var heard = new List<string>();
            user.Rebinding.RebindCaptured += (id, s) => heard.Add($"typed {id} {s.Key}");
            user.Rebinding.Connect(InputUserRebinding.SignalName.RebindCaptured, Callable.From((string id, InputSource s) => heard.Add($"direct {id} {s.Key}")));
            var source = InputSource.ForKey(Key.J);
            Assert.Equal(Error.Ok, user.Rebinding.EmitRebindCapturedSignal("jump_key", source));
            Assert.Equal(new[] { "typed jump_key J", "direct jump_key J" }, heard);
            Assert.Equal(Key.J, source.Key);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void BorrowedEmitter_NeverReleasesTheCallersVariant()
    {
        var (host, _) = HostWithPad("borrow-1");
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var action = Make.Action("jump");
            var heard = new List<GodotObject>();
            user.ActionStarted += a => heard.Add(a);
            var cached = Variant.From(action);
            try
            {
                int before = action.GetReferenceCount();
                for (int i = 0; i < 3; i++) ActionSignals.EmitBorrowed(user, ActionEvents.Started, cached);
                Assert.Equal(3, heard.Count);
                Assert.All(heard, a => Assert.Same(action, a));
                Assert.Equal(before, action.GetReferenceCount());   // still the caller's reference, still held
                Assert.Same(action, cached.AsGodotObject());
            }
            finally { cached.Dispose(); }
        }
        finally { host.Free(); }
    }

    [Fact]
    public void Emitter_ReleasesItsVariants_WhenAHandlerThrows()
    {
        var (host, pad) = HostWithPad("throw-1");
        var errors = new EngineErrorLog();
        OS.AddLogger(errors);
        try
        {
            int after = 0;
            host.DeviceConnectionChanged += (_, _) => throw new InvalidOperationException("handler fails (#169 test)");
            host.Connect(EnhancedInput.SignalName.DeviceConnectionChanged, Callable.From((InputDeviceInfo _, bool _) => after++));
            var left = LeftForTheFinalizer(() =>
            {
                host.EmitDeviceConnectionChangedSignal(pad, true);
                return new GodotObject[] { pad };
            });
            Assert.Empty(left);
            Assert.Equal(2, after);   // the next listener still heard both emissions
        }
        finally
        {
            host.Free();
            OS.RemoveLogger(errors);
        }
    }

    [Fact]
    public void Emitter_IsReentrant_EachEmissionReleasesItsOwnVariants()
    {
        var (host, pad) = HostWithPad("reenter-1");
        try
        {
            host.NotifyJoypadConnection(1, true, "guid-reenter-2", "reenter-2", "Pad");
            var other = host.GetJoypadDevice(1);
            var heard = new List<(GodotObject, bool)>();
            host.DeviceConnectionChanged += (d, c) =>
            {
                heard.Add((d, c));
                if (ReferenceEquals(d, pad)) host.EmitDeviceConnectionChangedSignal(other, false);   // the same signal, again, inside
            };
            var left = LeftForTheFinalizer(() =>
            {
                heard.Clear();
                host.EmitDeviceConnectionChangedSignal(pad, true);
                Assert.Equal(new (GodotObject, bool)[] { (pad, true), (other, false) }, heard);
                return new GodotObject[] { pad, other };
            });
            Assert.Empty(left);
        }
        finally { host.Free(); }
    }

    // ------------------------------------------------------------------ through the add-on's own paths

    [Fact]
    public void ClosingUsersAgainAndAgain_OnSeveralHosts_LeavesNothingForTheFinalizer()
    {
        var hosts = new[] { new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual }, new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual } };
        try
        {
            var heard = new List<GodotObject>();
            foreach (var h in hosts)
            {
                h.UserCreated += u => heard.Add(u);
                h.UserClosed += u => heard.Add(u);
            }
            var left = LeftForTheFinalizer(() =>
            {
                heard.Clear();
                for (int round = 0; round < 3; round++)
                    foreach (var h in hosts)
                    {
                        var user = h.CreateUser(InputRoute.Manual());
                        user.Closed += () => { };
                        user.Close();
                    }
                Assert.Equal(12, heard.Count);
                return heard.ToList();
            });
            Assert.Empty(left);
        }
        finally
        {
            foreach (var h in hosts) h.Free();
        }
    }

    [Fact]
    public void TheEmitters_AreNotRegisteredForScripts_SoAnEditorReloadHasNothingOfTheirsToKeep()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            foreach (var o in new GodotObject[] { host, user, user.Rebinding, user.ControlSchemes })
            {
                var names = o.GetMethodList().Select(m => (string)m["name"]).ToList();
                Assert.DoesNotContain(names, n => n.StartsWith("Emit", StringComparison.Ordinal) && n.EndsWith("Signal", StringComparison.Ordinal));
                Assert.False(o.HasMethod("EmitDeviceLostSignal") || o.HasMethod("EmitUserCreatedSignal") || o.HasMethod("EmitRebindCapturedSignal"));
            }
        }
        finally { host.Free(); }
    }
}
