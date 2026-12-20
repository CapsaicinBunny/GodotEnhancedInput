using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// PLR-1, PLR-2: a user's identity (ids, slot reuse, names, handles), creation and close as the host reports them, and
/// the validation of every route and ownership entry point: route builders, conflicts of each reason with their
/// messages, <see cref="EnhancedInput.TransferDevice"/> and <see cref="InputUser.SetRoute"/> with null, foreign,
/// manual and closed arguments, and the GDScript forms that report an error and return null or false instead.
/// </summary>
[Collection("Godot")]
public sealed class UserRoutingCoverageTests
{
    private sealed class Pads : IDisposable
    {
        public readonly EnhancedInput Host = new() { TickMode = TickMode.Manual };
        public readonly InputDeviceInfo Pad0, Pad1;

        public Pads()
        {
            Host.NotifyJoypadConnection(0, true, "guid-0", "serial-0", "Pad 0");
            Host.NotifyJoypadConnection(1, true, "guid-1", "serial-1", "Pad 1");
            Pad0 = Host.GetJoypadDevice(0);
            Pad1 = Host.GetJoypadDevice(1);
        }

        public InputDeviceInfo Keyboard => Host.GetDevice("keyboard_mouse");

        public void Dispose() => Host.Free();
    }

    // ------------------------------------------------------------------
    //  Identity
    // ------------------------------------------------------------------

    [Fact]
    public void Ids_CompareByValue_AndPrintTheirParts()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var id = user.Id;
            var same = host.GetUser(id).Id;
            (id == same).Should().BeTrue();
            (id != same).Should().BeFalse();
            id.Equals((object)same).Should().BeTrue();
            id.Equals((object)"user").Should().BeFalse();
            id.GetHashCode().Should().Be(same.GetHashCode());
            id.IsValid.Should().BeTrue();
            id.ToString().Should().Be($"user {id.Slot}.{id.Generation}@{id.World}");
            id.World.Should().Be(host.World.Id);
            default(InputUserId).ToString().Should().Be("user (none)");
            (id == default).Should().BeFalse();
            host.GetUser(default).Should().BeNull();
        }
        finally { host.Free(); }
    }

    [Fact]
    public void FreedSlots_AreReusedLastClosedFirst_EachWithANewGeneration()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var a = host.CreateUser(InputRoute.Manual());
            var b = host.CreateUser(InputRoute.Manual());
            var c = host.CreateUser(InputRoute.Manual());
            (a.Id.Slot, b.Id.Slot, c.Id.Slot).Should().Be((0, 1, 2));
            a.Close();
            c.Close();

            var d = host.CreateUser(InputRoute.Manual());
            var e = host.CreateUser(InputRoute.Manual());
            var f = host.CreateUser(InputRoute.Manual());
            (d.Id.Slot, d.Id.Generation).Should().Be((2, 2u), "the slot closed last comes back first");
            (e.Id.Slot, e.Id.Generation).Should().Be((0, 2u));
            (f.Id.Slot, f.Id.Generation).Should().Be((3, 1u), "no free slot left: a new one");

            d.Close();
            var g = host.CreateUser(InputRoute.Manual());
            (g.Id.Slot, g.Id.Generation).Should().Be((2, 3u), "every reuse is a new generation");
            host.GetUser(c.Id).Should().BeNull();
            host.GetUser(d.Id).Should().BeNull();
            host.GetUser(g.Id).Should().BeSameAs(g);
            host.Users.Should().Equal(b, e, f, g);
            g.State.Runtime.ProfileId.Should().Be($"user_{g.Id.World}_2_3", "a made-up profile id names the generation too");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void Names_AreNeverNull_AndStayWritableOnTheTombstone()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual(), new InputUserOptions { Name = "p1" });
            user.ToString().Should().Be($"p1 ({user.Id})");
            user.Name = null;
            user.Name.Should().BeEmpty();
            user.ToString().Should().Be(user.Id.ToString(), "no name: the id alone");
            user.Close();
            user.Name = "gone";
            user.Name.Should().Be("gone");
            user.Id.IsValid.Should().BeTrue("a tombstone keeps its id");

            var unnamed = host.CreateUser(InputRoute.Manual(), new InputUserOptions { Name = "" });
            unnamed.Name.Should().Be(unnamed.Id.ToString(), "an empty name is made from the id");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ADisposedHandle_SaysSoInItsText_AndThrowsOnEveryMember()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual(), new InputUserOptions { Name = "p1" });
            var id = user.Id;
            user.Dispose();
            user.ToString().Should().Be($"p1 ({id}) (disposed handle)");
            Assert.Throws<ObjectDisposedException>(() => _ = user.Name);
            Assert.Throws<ObjectDisposedException>(() => _ = user.IsOpen);
            Assert.Throws<ObjectDisposedException>(() => user.Close());
            Assert.Throws<ObjectDisposedException>(() => user.SetRoute(InputRoute.Manual()));
            host.GetUser(id).IsOpen.Should().BeTrue("disposing a handle does not close the user");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ClosingTwice_RaisesClosedOnce_AndTheHostHearsItOnce()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            int closed = 0, hostClosed = 0;
            user.Closed += () => closed++;
            host.UserClosed += u => { hostClosed++; u.Should().BeSameAs(user); };
            user.Close();
            user.Close();
            closed.Should().Be(1);
            hostClosed.Should().Be(1);
            host.Users.Should().BeEmpty();
            user.Host.Should().BeNull();
            user.Route.IsManual.Should().BeTrue("the route stays readable");
            user.HasDevices.Should().BeFalse();
            Assert.Throws<ObjectDisposedException>(() => user.SetRoute(InputRoute.Manual()));
            Assert.Throws<ObjectDisposedException>(() => user.TrySetRoute(InputRoute.Manual(), out _));
        }
        finally { host.Free(); }
    }

    [Fact]
    public void Mirroring_IsRefusedOutsideTheMainHost_AndNoUserIsMade()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual, IsMainHost = false };
        try
        {
            int created = 0;
            host.UserCreated += _ => created++;
            var e = Assert.Throws<ArgumentException>(() => host.CreateUser(InputRoute.Manual(), new InputUserOptions { MirrorsToInputMap = true }));
            e.ParamName.Should().Be("options");
            host.create_user(InputRoute.Manual(), new InputUserOptions { MirrorsToInputMap = true }).Should().BeNull();
            host.Users.Should().BeEmpty();
            created.Should().Be(0);
            host.World.Open.Should().BeEmpty("a refused user takes no slot");
            host.CreateUser(InputRoute.Manual()).Id.Slot.Should().Be(0);
        }
        finally { host.Free(); }
    }

    // ------------------------------------------------------------------
    //  Routes
    // ------------------------------------------------------------------

    [Fact]
    public void RouteBuilders_ValidateTheirArguments()
    {
        using var p = new Pads();
        Assert.Throws<ArgumentException>(() => InputRoute.ForDevices(p.Pad0, null));
        Assert.Throws<ArgumentException>(() => InputRoute.ForDevices(p.Keyboard));
        InputRoute.ForDevices((InputDeviceInfo[])null).Devices.Should().BeEmpty();
        InputRoute.ForDevices(p.Pad0, p.Pad0, p.Pad1).Devices.Should().Equal(p.Pad0, p.Pad1);

        var route = InputRoute.ForDevices(p.Pad0);
        Assert.Throws<ArgumentNullException>(() => route.WithPointerRegion(null));
        var region = new Control();
        try { Assert.Throws<ArgumentException>(() => route.WithPointerRegion(region)); }
        finally { region.Free(); }
        Assert.Throws<ArgumentException>(() => InputRoute.Manual().WithInputMap());
        Assert.Throws<ArgumentException>(() => route.WithDevices(p.Keyboard));
        Assert.Throws<ArgumentException>(() => route.Replace(p.Pad1, p.Pad0)).ParamName.Should().Be("from");
        Assert.Throws<ArgumentException>(() => route.Replace(p.Pad0, null));
        Assert.Throws<ArgumentException>(() => route.Replace(p.Pad0, p.Keyboard));

        route.WithoutDevices(null).Devices.Should().Equal(p.Pad0);
        route.WithoutDevices(p.Pad1).Devices.Should().Equal(new[] { p.Pad0 }, "a device it does not claim is ignored");
        route.WithoutDevices(p.Pad0).Devices.Should().BeEmpty();
        route.WithDevices(p.Pad0).Devices.Should().Equal(new[] { p.Pad0 }, "no duplicate");
        route.Replace(p.Pad0, p.Pad1).Devices.Should().Equal(p.Pad1);
        route.Shared().WithDevices(p.Pad1).IsShared.Should().BeTrue("a copy keeps sharing");
        route.WithInputMap().PollsInputMap.Should().BeTrue();
        route.Devices.Should().Equal(new[] { p.Pad0 }, "a route never changes");
    }

    [Fact]
    public void Routes_DescribeThemselves()
    {
        using var p = new Pads();
        InputRoute.Manual().ToString().Should().Be("manual");
        new InputRoute().ToString().Should().Be("(empty route)");
        new InputRoute().Shared().ToString().Should().Be("(empty route)");
        InputRoute.ForDevices().ToString().Should().Be("no devices");
        InputRoute.ForDevices(p.Pad0, p.Pad1).Shared().ToString().Should().Be($"{p.Pad0.Id}, {p.Pad1.Id} (shared)");
        InputRoute.ForDevices(DeviceFilter.AnyXR).ToString().Should().Be("AnyXR");
        InputRoute.ForDevices(p.Pad0).WithInputMap().ToString().Should().Be($"{p.Pad0.Id}, InputMap");
    }

    [Fact]
    public void AnEmptyRoute_StaysEmptyWhenShared_AndIsRefused()
    {
        using var p = new Pads();
        Assert.Throws<ArgumentException>(() => p.Host.CreateUser(new InputRoute().Shared()));
        var user = p.Host.CreateUser(InputRoute.Manual());
        Assert.Throws<ArgumentNullException>(() => user.SetRoute(null));
        Assert.Throws<ArgumentException>(() => user.SetRoute(new InputRoute()));
        Assert.Throws<ArgumentException>(() => user.TrySetRoute(new InputRoute(), out _));
        user.Route.IsManual.Should().BeTrue("a refused route changes nothing");
        p.Host.create_user(null, null).Should().BeNull();
        p.Host.create_user(new InputRoute(), null).Should().BeNull();
        p.Host.Users.Should().Equal(user);
    }

    [Fact]
    public void ARouteWithNoDevicesAtAll_IsTakenAndReceivesNothing()
    {
        using var p = new Pads();
        var user = p.Host.CreateUser(InputRoute.ForDevices());
        user.Route.IsManual.Should().BeFalse();
        user.HasDevices.Should().BeFalse();
        user.GetOwnedDevices().Should().BeEmpty();
        p.Host.GetDeviceUsers(p.Pad0).Should().BeEmpty();
    }

    [Theory]
    [InlineData(DeviceFilter.AnyJoypad, DeviceFilter.AnyJoypad, true)]
    [InlineData(DeviceFilter.AnyXR, DeviceFilter.AnyBackendDevice, true)]
    [InlineData(DeviceFilter.AnyBackendDevice, DeviceFilter.AnyXR, true)]
    [InlineData(DeviceFilter.AnyXR, DeviceFilter.AnyXR, true)]
    [InlineData(DeviceFilter.UnclaimedJoypads, DeviceFilter.UnclaimedJoypads, true)]
    [InlineData(DeviceFilter.UnclaimedJoypads, DeviceFilter.AnyJoypad, false)]
    [InlineData(DeviceFilter.AnyJoypad, DeviceFilter.UnclaimedJoypads, false)]
    [InlineData(DeviceFilter.AnyJoypad, DeviceFilter.AnyXR, false)]
    [InlineData(DeviceFilter.AnyJoypad, DeviceFilter.AnyBackendDevice, false)]
    public void FilterRoutes_ConflictOnlyWhenTheyCanSelectTheSameDevices(DeviceFilter first, DeviceFilter second, bool conflict)
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var holder = host.CreateUser(InputRoute.ForDevices(first));
            var other = host.CreateUser(InputRoute.Manual());
            other.TrySetRoute(InputRoute.ForDevices(second), out var conflicts).Should().Be(!conflict);
            if (conflict)
            {
                var found = conflicts.Should().ContainSingle().Which;
                found.Reason.Should().Be(InputRouteConflictReason.FiltersOverlap);
                found.Holder.Should().BeSameAs(holder);
                found.Filter.Should().Be(first);
                found.Device.Should().BeNull();
                found.Window.Should().BeNull();
                found.What.Should().Be($"filter {first}");
                found.ToString().Should().Be($"filter {first} of {holder} selects the same devices");
                found.get_filter().Should().Be(found.Filter switch
                {
                    DeviceFilter.AnyJoypad => "any_joypad",
                    DeviceFilter.UnclaimedJoypads => "unclaimed_joypads",
                    DeviceFilter.AnyXR => "any_xr",
                    _ => "any_backend_device",
                });
                other.Route.IsManual.Should().BeTrue();

                // Both shared: no conflict.
                holder.SetRoute(InputRoute.ForDevices(first).Shared());
                other.TrySetRoute(InputRoute.ForDevices(second).Shared(), out conflicts).Should().BeTrue();
                conflicts.Should().BeEmpty();
            }
            else conflicts.Should().BeEmpty();
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ConflictReasons_SayWhoHoldsTheClaim_AndHow()
    {
        using var p = new Pads();
        var exclusive = p.Host.CreateUser(InputRoute.ForDevices(p.Pad0), new InputUserOptions { Name = "ex" });
        var shared = p.Host.CreateUser(InputRoute.ForDevices(p.Pad1).Shared(), new InputUserOptions { Name = "sh" });

        var e = Assert.Throws<InputRouteConflictException>(() => p.Host.CreateUser(InputRoute.ForDevices(p.Pad0, p.Pad1).Shared()));
        e.Conflicts.Should().HaveCount(1);
        var c = e.Conflicts[0];
        c.Reason.Should().Be(InputRouteConflictReason.ClaimedExclusively);
        c.Holder.Should().BeSameAs(exclusive);
        c.Device.Should().BeSameAs(p.Pad0);
        c.What.Should().Be(p.Pad0.Id);
        c.ToString().Should().Be($"{p.Pad0.Id} is claimed exclusively by {exclusive}");
        e.Message.Should().Be("The route conflicts with other users' claims: " + c);
        c.get_reason().Should().Be(InputRouteConflictReason.ClaimedExclusively);
        c.get_holder().Should().BeSameAs(exclusive);
        c.get_device().Should().BeSameAs(p.Pad0);
        c.get_window().Should().BeNull();
        c.get_filter().Should().BeEmpty();
        c.get_message().Should().Be(c.ToString());

        var notShared = Assert.Throws<InputRouteConflictException>(() => p.Host.CreateUser(InputRoute.ForDevices(p.Pad1))).Conflicts.Single();
        notShared.Reason.Should().Be(InputRouteConflictReason.NotShared);
        notShared.Holder.Should().BeSameAs(shared);
        notShared.ToString().Should().Be($"{p.Pad1.Id} is shared by {shared}; only a shared route may claim it too");

        var both = Assert.Throws<InputRouteConflictException>(() => p.Host.CreateUser(InputRoute.ForDevices(p.Pad0, p.Pad1))).Conflicts;
        both.Select(x => x.Reason).Should().Equal(InputRouteConflictReason.ClaimedExclusively, InputRouteConflictReason.NotShared);
        p.Host.Users.Should().Equal(exclusive, shared);

        var polled = new InputRouteConflict(InputRouteConflictReason.InputMapPolled, exclusive, null, null, null);
        polled.What.Should().Be("the InputMap");
        polled.ToString().Should().Be($"the InputMap is already polled by {exclusive}; only one route at a time can poll it");
    }

    [Fact]
    public void ARouteThatOnlyPollsTheInputMap_IsRefusedOutsideTheMainHost()
    {
        using var p = new Pads();
        p.Host.IsMainHost = false;
        var e = Assert.Throws<ArgumentException>(() => p.Host.CreateUser(InputRoute.ForDevices(p.Pad0).WithInputMap()));
        e.ParamName.Should().Be("route");
        p.Host.Users.Should().BeEmpty();
    }

    [Fact]
    public void SettingTheSameRoute_RaisesNothing_AndAConflictLeavesTheRoute()
    {
        using var p = new Pads();
        var a = p.Host.CreateUser(InputRoute.ForDevices(p.Pad0));
        var b = p.Host.CreateUser(InputRoute.ForDevices(p.Pad1));
        int changes = 0;
        b.RouteChanged += _ => changes++;
        var route = b.Route;

        b.TrySetRoute(route, out var conflicts).Should().BeTrue();
        conflicts.Should().BeEmpty();
        changes.Should().Be(0, "the same route object is no change");

        b.TrySetRoute(route.WithDevices(p.Pad0), out conflicts).Should().BeFalse();
        conflicts.Should().ContainSingle().Which.Holder.Should().BeSameAs(a);
        b.Route.Should().BeSameAs(route);
        changes.Should().Be(0);
        Assert.Throws<InputRouteConflictException>(() => b.SetRoute(route.WithDevices(p.Pad0)));

        b.SetRoute(InputRoute.ForDevices(p.Pad1));
        changes.Should().Be(1, "an equal but new route is taken and announced");
    }

    // ------------------------------------------------------------------
    //  Transfer
    // ------------------------------------------------------------------

    [Fact]
    public void TransferDevice_ValidatesItsArguments()
    {
        using var p = new Pads();
        var user = p.Host.CreateUser(InputRoute.ForDevices(p.Pad0));
        var manual = p.Host.CreateUser(InputRoute.Manual());
        var stranger = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            stranger.NotifyJoypadConnection(0, true, "guid-x", "serial-x", "Pad X");
            var theirs = stranger.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyJoypad));

            Assert.Throws<ArgumentNullException>(() => p.Host.TransferDevice(null, user)).ParamName.Should().Be("device");
            Assert.Throws<ArgumentNullException>(() => p.Host.TransferDevice(p.Pad1, null)).ParamName.Should().Be("to");
            Assert.Throws<ArgumentException>(() => p.Host.TransferDevice(p.Pad1, theirs)).ParamName.Should().Be("to");
            Assert.Throws<ArgumentException>(() => p.Host.TransferDevice(p.Pad1, manual)).ParamName.Should().Be("to");
            Assert.Throws<ArgumentException>(() => p.Host.TransferDevice(stranger.GetJoypadDevice(0), user)).ParamName.Should().Be("device");
            Assert.Throws<ArgumentException>(() => p.Host.TransferDevice(p.Keyboard, user));
            Assert.Throws<ObjectDisposedException>(() => p.Host.TransferDevice(p.Pad1, new InputUser()));
            user.Route.Devices.Should().Equal(new[] { p.Pad0 }, "nothing moved");

            p.Host.transfer_device(null, user).Should().BeFalse();
            p.Host.transfer_device(p.Pad1, null).Should().BeFalse();
            p.Host.transfer_device(p.Pad1, manual).Should().BeFalse();
            p.Host.transfer_device(p.Keyboard, user).Should().BeFalse();
            p.Host.transfer_device(p.Pad1, theirs).Should().BeFalse();
            user.Close();
            Assert.Throws<ObjectDisposedException>(() => p.Host.TransferDevice(p.Pad1, user));
            p.Host.transfer_device(p.Pad1, user).Should().BeFalse("a closed user is reported, not thrown, to a script");
        }
        finally { stranger.Free(); }
    }

    [Fact]
    public void TransferringADeviceTheUserAlreadyClaims_ChangesNothing()
    {
        using var p = new Pads();
        var user = p.Host.CreateUser(InputRoute.ForDevices(p.Pad0));
        int changes = 0;
        user.RouteChanged += _ => changes++;
        var route = user.Route;
        p.Host.TransferDevice(p.Pad0, user);
        user.Route.Should().BeSameAs(route);
        changes.Should().Be(0);
    }

    [Fact]
    public void TransferringASharedDevice_TakesItFromEveryOtherSharer()
    {
        using var p = new Pads();
        var a = p.Host.CreateUser(InputRoute.ForDevices(p.Pad0).Shared());
        var b = p.Host.CreateUser(InputRoute.ForDevices(p.Pad0, p.Pad1).Shared());
        var c = p.Host.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyJoypad).Shared());
        var changed = new List<InputUser>();
        foreach (var u in new[] { a, b, c }) u.RouteChanged += _ => changed.Add(u);

        p.Host.TransferDevice(p.Pad0, c);
        a.Route.Devices.Should().BeEmpty();
        b.Route.Devices.Should().Equal(p.Pad1);
        c.Route.Devices.Should().Equal(p.Pad0);
        c.Route.Filter.Should().Be(DeviceFilter.AnyJoypad, "the filter stays: the device is claimed on top of it");
        c.Route.IsShared.Should().BeTrue();
        changed.Should().BeEquivalentTo(new[] { a, b, c });
        p.Host.GetDeviceUsers(p.Pad0).Should().Equal(c);
    }

    // ------------------------------------------------------------------
    //  GDScript routes
    // ------------------------------------------------------------------

    [Fact]
    public void GDScript_RouteBuilders_ReportAndReturnNull()
    {
        using var p = new Pads();
        p.Host.window_route(null).Should().BeNull();
        p.Host.ScriptCall<InputRoute>("device_route", "anyjoypad").Should().BeNull();
        p.Host.ScriptCall<InputRoute>("device_route", "ANY_JOYPAD").Should().BeNull("filter names are exact");
        p.Host.ScriptCall<InputRoute>("device_route", 7).Should().BeNull();
        p.Host.ScriptCall<InputRoute>("device_route", default(Variant)).Should().BeNull();
        p.Host.ScriptCall<InputRoute>("device_route", new Godot.Collections.Array { p.Pad0, "pad" }).Should().BeNull();
        p.Host.ScriptCall<InputRoute>("device_route", new Godot.Collections.Array { p.Keyboard }).Should().BeNull();
        p.Host.ScriptCall<InputRoute>("device_route", new Godot.Collections.Array()).Devices.Should().BeEmpty();
        p.Host.manual_route().IsManual.Should().BeTrue();

        foreach (var name in new[] { "any_joypad", "unclaimed_joypads", "any_xr", "any_backend_device" })
        {
            var route = p.Host.ScriptCall<InputRoute>("device_route", name);
            route.get_filter().Should().Be(name);
            route.Filter.Should().Be(InputRoute.ParseFilter(name));
            route.ScriptCall<InputRoute>("with_devices", new Godot.Collections.Array { p.Pad0 }).get_filter().Should().Be(name, "adding devices keeps the filter");
        }
        p.Host.ScriptCall<InputRoute>("device_route", new StringName("any_xr")).Filter.Should().Be(DeviceFilter.AnyXR, "a StringName works too");
        InputRoute.Manual().get_filter().Should().BeEmpty();

        var pad0 = InputRoute.ForDevices(p.Pad0);
        pad0.ScriptCall<InputRoute>("with_devices", new Godot.Collections.Array { 1 }).Should().BeNull();
        pad0.ScriptCall<InputRoute>("without_devices", new Godot.Collections.Array { "x" }).Should().BeNull();
        pad0.replace(p.Pad1, p.Pad0).Should().BeNull();
        pad0.replace(p.Pad0, p.Pad1).ScriptArray<InputDeviceInfo>("get_devices").Should().Equal(p.Pad1);
        pad0.with_pointer_region(null).Should().BeNull();
        InputRoute.Manual().with_input_map().Should().BeNull();
        InputRoute.Manual().ScriptCall<InputRoute>("with_devices", new Godot.Collections.Array { p.Pad0 }).Should().BeNull();
        pad0.with_input_map().polls_input_map().Should().BeTrue();
        pad0.shared().is_shared().Should().BeTrue();
        pad0.is_manual().Should().BeFalse();
        pad0.get_window().Should().BeNull();
        pad0.get_pointer_region().Should().BeNull();
    }

    // The user lists' script forms are private adapters (#169), not C# API: reached the way scripts reach them.
    private static InputUser[] ScriptUsers(EnhancedInput host, string method, params Variant[] args)
    {
        using var result = host.Call(method, args);
        foreach (var arg in args) arg.Dispose();
        return result.AsGodotObjectArray<InputUser>();
    }

    [Fact]
    public void GDScript_UserLists_FollowTheHost()
    {
        using var p = new Pads();
        var a = p.Host.create_user(p.Host.ScriptCall<InputRoute>("device_route", new Godot.Collections.Array { p.Pad0 }), null);
        var b = p.Host.create_user(p.Host.manual_route(), new InputUserOptions { Name = "b" });
        p.Host.create_user(p.Host.ScriptCall<InputRoute>("device_route", new Godot.Collections.Array { p.Pad0 }), null).Should().BeNull("a conflict is reported");
        ScriptUsers(p.Host, "get_users").Should().Equal(a, b);
        ScriptUsers(p.Host, "get_device_users", p.Pad0).Should().Equal(a);
        ScriptUsers(p.Host, "get_device_users", p.Pad1).Should().BeEmpty();
        ScriptUsers(p.Host, "get_device_users", default(Variant)).Should().BeEmpty();
        p.Host.get_device(p.Pad0.Id).Should().BeSameAs(p.Pad0);
        p.Host.get_device("no such device").Should().BeNull();
        p.Host.ScriptArray<InputDeviceInfo>("get_devices").Should().Contain(new[] { p.Pad0, p.Pad1 });
        b.Close();
        ScriptUsers(p.Host, "get_users").Should().Equal(a);
    }
}
