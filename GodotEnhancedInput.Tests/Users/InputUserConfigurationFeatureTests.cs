using System.Text.Json.Nodes;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// Phase 3, slice 4: the user's Rebinding, Profiles and Ownership (api-proposal.md §2.3, §2.6). Rebinds go through the
/// user and reach its actions; profiles save and load under the user's profile id; an explicit owner is an address (a
/// context and a binding id), so the same binding resource listed by two contexts owns only as the selected context
/// has it.
/// </summary>
[Collection("Godot")]
public sealed class InputUserConfigurationFeatureTests
{
    private static EnhancedInput Host() => new() { TickMode = TickMode.Manual };

    [Fact]
    public void Rebinding_ChangesWhatTheUserReads_AndSaysSo()
    {
        var host = Host();
        try
        {
            var jump = Make.Action("jump");
            var binding = Make.Bind(jump, Key.Space);
            binding.RebindId = "jump";
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("game", binding));
            var rebinding = user.Rebinding;
            int changed = 0;
            var results = new List<RebindResult>();
            rebinding.BindingsChanged += () => changed++;
            rebinding.RebindCompleted += results.Add;

            Assert.Contains(rebinding.GetSlots(), s => s.Id == "jump");
            var result = rebinding.Rebind("jump", InputSource.ForKey(Key.J));
            Assert.True(result.Applied);
            Assert.Equal(new[] { result }, results);
            Assert.Equal(1, changed);   // one rebind is one change
            Assert.True(rebinding.GetSlot("jump").IsOverridden);
            Assert.Equal(Key.J, user.Layouts.Resolve(user.Contexts[0], binding).Source.Key);

            user.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);
            Assert.False(user.IsTriggered(jump), "Space is no longer jump's");
            user.Feed(Rig.KeyEvent(Key.Space, false));
            user.Feed(Rig.KeyEvent(Key.J, true));
            host.Tick(Rig.Dt);
            Assert.True(user.IsTriggered(jump));

            Assert.True(rebinding.Reset("jump"));
            Assert.False(rebinding.GetSlot("jump").IsOverridden);

            var canceled = new List<string>();
            rebinding.RebindCaptureCanceled += (id, _) => canceled.Add(id);
            Assert.True(rebinding.StartCapture("jump"));
            Assert.True(rebinding.IsCapturing);
            Assert.Equal("jump", rebinding.CaptureId);
            rebinding.ForceCancelCapture();
            Assert.False(rebinding.IsCapturing);
            Assert.Equal(new[] { "jump" }, canceled);

            user.Close();
            Assert.Empty(rebinding.GetSlots());
            Assert.Throws<ObjectDisposedException>(() => rebinding.Rebind("jump", null));
        }
        finally { host.Free(); }
    }

    [Fact]
    public void Profiles_SaveAndLoad_UnderTheUsersProfileId()
    {
        var host = Host();
        string id = "test_profiles_" + Guid.NewGuid().ToString("N");
        try
        {
            var jump = Make.Action("jump");
            var binding = Make.Bind(jump, Key.Space);
            binding.RebindId = "jump";
            var context = Make.Context("game", binding);
            var writer = host.CreateUser(InputRoute.Manual(), new InputUserOptions { ProfileId = id });
            writer.PushContext(context);
            Assert.Equal(id, writer.Profiles.Id);
            Assert.Contains(id, writer.Profiles.DefaultPath);
            writer.Rebinding.Rebind("jump", InputSource.ForKey(Key.K));
            Assert.Equal(Error.Ok, writer.Profiles.Save());
            Assert.Equal(Error.Ok, writer.Profiles.SaveAs("left"));
            Assert.Contains("left", writer.Profiles.List());

            var reader = host.CreateUser(InputRoute.Manual(), new InputUserOptions { ProfileId = id });
            reader.PushContext(context);
            Assert.False(reader.Rebinding.GetSlot("jump").IsOverridden);
            Assert.Equal(ProfileLoadStatus.Loaded, reader.Profiles.Load());
            Assert.True(reader.Rebinding.GetSlot("jump").IsOverridden);
            reader.Rebinding.ResetAll();
            Assert.Equal(ProfileLoadStatus.Loaded, reader.Profiles.LoadNamed("left"));
            Assert.Equal(Key.K, reader.Rebinding.GetSlot("jump").CurrentSource.Key);
            Assert.Equal(Error.Ok, reader.Profiles.Delete("left"));
            Assert.DoesNotContain("left", reader.Profiles.List());
        }
        finally
        {
            host.Free();
            DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath($"user://input/{id}.json"));
            DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath($"user://input/{id}"));
        }
    }

    // ------------------------------------------------------------------
    //  Ownership (§2.6)
    // ------------------------------------------------------------------

    private sealed class Gloves : InputBackend
    {
        public override string Name => "gloves";
        public override void Attached()
        {
            AddDevice("glove", 0, "Left glove", "glove-left");
            AddDevice("glove", 1, "Right glove", "glove-right");
        }
        public void Reading(int device, float strength) => SetCustom("glove", device, "bends", ActionValue.FromCustom(new Bend(),
            ActionValueFlags.Present | ActionValueFlags.Valid | ActionValueFlags.Coherent | ActionValueFlags.Actuated, new Vector4(strength, 0, 0, 0)));
    }

    private sealed class Bend : ICustomInputPayload
    {
        public string TypeId => "test.user-ownership/v1";
        public JsonNode ToJson() => new JsonObject();
        public Variant ToVariant() => default;
    }

    [Fact]
    public void Ownership_SelectsABindingByAddress_TheInjection_OrNone()
    {
        var host = Host();
        var gloves = new Gloves();
        try
        {
            host.AddBackend(gloves);
            var grip = EnhancedInputAction.Custom("grip");
            grip.Ownership = BindingOwnership.Explicit;
            var left = Make.Bind(grip, InputSourcePath.Parse("@glove[0]:bends"));
            var right = Make.Bind(grip, InputSourcePath.Parse("@glove[1]:bends"));
            left.Id = "left";
            right.Id = "right";
            var hands = Make.Context("hands", left, right);
            var user = host.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyBackendDevice));
            user.PushContext(hands);
            var ownership = user.Ownership;

            gloves.Reading(0, 0.8f);
            gloves.Reading(1, 0.4f);
            host.Tick(Rig.Dt);
            Assert.False(user.Read(grip).IsPresent, "no owner is selected");
            Assert.Equal(ExplicitOwnerKind.None, ownership.Get(grip).Kind);

            ownership.SelectBinding(grip, new BindingAddress(hands, "right"));
            host.Tick(Rig.Dt);
            Assert.Same(right, user.GetState(grip).Provenance.Binding);
            Assert.Equal(new BindingAddress(hands, "right"), ownership.Get(grip).Binding);
            Assert.Equal(ownership.Get(grip), user.GetState(grip).ExplicitOwner);

            ownership.SelectInjection(grip);
            user.Inject(grip, ActionValue.FromCustom(new Bend(), ActionValueFlags.Present | ActionValueFlags.Valid | ActionValueFlags.Actuated, new Vector4(0.1f, 0, 0, 0)));
            host.Tick(Rig.Dt);
            Assert.Equal(ExplicitOwnerKind.Injection, ownership.Get(grip).Kind);
            Assert.Equal(0.1f, user.Read(grip).Raw.X, 3);

            ownership.Clear(grip);
            host.Tick(Rig.Dt);
            Assert.False(user.Read(grip).IsPresent);

            var plain = EnhancedInputAction.Custom("plain");
            Assert.Throws<InvalidOperationException>(() => ownership.SelectBinding(plain, new BindingAddress(hands, "left")));
            Assert.Throws<ArgumentException>(() => ownership.SelectBinding(grip, new BindingAddress(hands, "nothing")));
            Assert.Throws<ArgumentException>(() => ownership.SelectBinding(grip, default));
        }
        finally { host.Free(); }
    }

    // One binding resource listed by two contexts: the selection names one of them, and the same resource in the other
    // context owns nothing. A selection of a context that is not active waits for it.
    [Fact]
    public void AnOwnerSelectedByAddress_OwnsOnlyInItsContext()
    {
        var host = Host();
        var gloves = new Gloves();
        try
        {
            host.AddBackend(gloves);
            var grip = EnhancedInputAction.Custom("grip");
            grip.Ownership = BindingOwnership.Explicit;
            var shared = Make.Bind(grip, InputSourcePath.Parse("@glove[0]:bends"));
            shared.Id = "shared";
            var tools = Make.Context("tools", shared);
            var menu = Make.Context("menu", shared);
            var config = new EnhancedInputConfig();
            config.Contexts.Add(tools);
            config.Contexts.Add(menu);
            var user = host.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyBackendDevice), new InputUserOptions { Configuration = config });
            var menuHold = user.PushContext(menu);
            user.Ownership.SelectBinding(grip, new BindingAddress(tools, "shared"));   // tools is not active: accepted

            gloves.Reading(0, 0.7f);
            host.Tick(Rig.Dt);
            Assert.False(user.Read(grip).IsPresent, "the same binding in menu is not the selected one");

            user.PushContext(tools);
            menuHold.Release();
            host.Tick(Rig.Dt);
            Assert.True(user.Read(grip).IsPresent, "as tools has it, it owns");
            Assert.Same(tools, user.GetState(grip).Provenance.Context);
        }
        finally { host.Free(); }
    }

    // A binding a layout adds to a context is a binding of that context: it can be selected, also before its layout is
    // chosen, and owns once it is.
    [Fact]
    public void AnOwner_CanBeABindingALayoutAdds()
    {
        var host = Host();
        var gloves = new Gloves();
        try
        {
            host.AddBackend(gloves);
            var grip = EnhancedInputAction.Custom("grip");
            grip.Ownership = BindingOwnership.Explicit;
            var hands = Make.Context("hands");
            var layout = new InputBindingLayout { Id = "left_handed" };
            var added = Make.Bind(grip, InputSourcePath.Parse("@glove[0]:bends"));
            added.Id = "grip_left";
            layout.AddBinding(hands, added);
            var config = new EnhancedInputConfig();
            config.Contexts.Add(hands);
            config.Layouts.Add(layout);
            var user = host.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyBackendDevice), new InputUserOptions { Configuration = config });
            user.PushContext(hands);
            user.Ownership.SelectBinding(grip, new BindingAddress(hands, "grip_left"));   // the layout is not chosen yet
            gloves.Reading(0, 0.6f);
            host.Tick(Rig.Dt);
            Assert.False(user.Read(grip).IsPresent);
            Assert.True(user.Layouts.TrySet("left_handed"));
            gloves.Reading(0, 0.7f);
            host.Tick(Rig.Dt);
            Assert.True(user.Read(grip).IsPresent, "the layout's binding owns once the layout is chosen");
        }
        finally { host.Free(); }
    }
}
