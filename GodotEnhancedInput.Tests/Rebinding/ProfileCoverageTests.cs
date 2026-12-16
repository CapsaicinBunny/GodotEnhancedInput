using System.IO;
using System.Text.Json.Nodes;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Rebinding;

/// <summary>
/// MAP-6, MAP-10, MDE-2: <see cref="InputProfile"/> as an object (argument validation, copies, change events, batches,
/// presets applied over it), its JSON (each <see cref="ProfileLoadStatus"/> a text can give, malformed, partial, old and
/// future documents, settings and layout), and a user's <see cref="InputUserProfiles"/>: a failed load keeps the current
/// profile, a load replaces it, presets merge or replace, exports and the GDScript forms with their validation.
/// </summary>
[Collection("Godot")]
public sealed class ProfileCoverageTests
{
    // ------------------------------------------------------------------
    //  InputProfile as an object
    // ------------------------------------------------------------------

    [Fact]
    public void Overrides_RejectAMissingId_AndNullIdsReadAsAbsent()
    {
        var profile = new InputProfile();
        Assert.Throws<ArgumentException>(() => profile.SetOverride(null, InputSource.ForKey(Key.A)));
        Assert.Throws<ArgumentException>(() => profile.SetOverride("", InputSource.ForKey(Key.A)));
        profile.HasOverride(null).Should().BeFalse();
        profile.TryGetOverride(null, out var none).Should().BeFalse();
        none.Should().BeNull();
        profile.RemoveOverride(null).Should().BeFalse();
        profile.RemoveOverride("absent").Should().BeFalse();
        profile.Count.Should().Be(0);
    }

    [Fact]
    public void AnUnsaveableSource_IsRefused_WhenSet()
    {
        var deep = InputSource.ForKey(Key.J);
        for (int i = 0; i <= InputSource.MaxCompositeDepth; i++) deep = InputSource.Composite(CompositeMode.AnyOf, deep);
        var profile = new InputProfile();
        var e = Assert.Throws<ArgumentException>(() => profile.SetOverride("jump", deep));
        e.ParamName.Should().Be("source");
        e.Message.Should().Contain("cannot be a rebind").And.Contain("deep");
        profile.HasOverride("jump").Should().BeFalse();
    }

    [Fact]
    public void Overrides_AreCopies_AndANoneSourceIsStoredAsCleared()
    {
        var profile = new InputProfile();
        var source = InputSource.ForKey(Key.A);
        profile.SetOverride("a", source);
        source.Key = Key.B;
        profile.TryGetOverride("a", out var stored).Should().BeTrue();
        stored.Key.Should().Be(Key.A);
        stored.Should().NotBeSameAs(source);

        profile.SetOverride("b", InputSource.Nothing());
        profile.TryGetOverride("b", out var cleared).Should().BeTrue();
        cleared.Should().BeNull();
        profile.OverriddenIds.Should().BeEquivalentTo(new[] { "a", "b" });
    }

    [Fact]
    public void Changed_IsRaisedOncePerChange_AndNeverForANoOp()
    {
        var profile = new InputProfile();
        int changes = 0;
        void Count() => changes++;
        profile.Changed += Count;

        profile.Clear();
        profile.RemoveOverride("x");
        profile.RemoveSetting("x");
        profile.Layout = null;
        changes.Should().Be(0, "nothing changed");

        profile.SetOverride("a", InputSource.ForKey(Key.A));
        profile.SetSetting("s", 1);
        profile.Layout = "south";
        profile.Layout = "south";
        changes.Should().Be(3, "setting the same layout again is no change");

        profile.Changed -= Count;
        profile.Clear();
        changes.Should().Be(3, "an unsubscribed handler hears nothing");
    }

    [Fact]
    public void Batch_RaisesChangedOnceAtTheEnd_EvenWhenNestedOrThrowing()
    {
        var profile = new InputProfile();
        int changes = 0;
        profile.Changed += () => changes++;

        profile.Batch(() =>
        {
            profile.SetOverride("a", InputSource.ForKey(Key.A));
            profile.Batch(() => profile.SetOverride("b", InputSource.ForKey(Key.B)));
            changes.Should().Be(0, "an inner batch does not end the outer one");
            profile.SetSetting("s", 2);
        });
        changes.Should().Be(1);

        profile.Batch(() => { });
        profile.Batch(null);
        changes.Should().Be(1, "an empty batch changes nothing");

        Assert.Throws<InvalidOperationException>(() => profile.Batch(() =>
        {
            profile.RemoveOverride("a");
            throw new InvalidOperationException("boom");
        }));
        changes.Should().Be(2, "what was changed before the throw is still announced");
        profile.SetSetting("t", 1);
        changes.Should().Be(3, "the batch ended: changes are announced again at once");
    }

    [Fact]
    public void Settings_HaveFallbacks_AndFlagsAreOneOrZero()
    {
        var profile = new InputProfile();
        Assert.Throws<ArgumentException>(() => profile.SetSetting(null, 1));
        Assert.Throws<ArgumentException>(() => profile.SetSetting("", 1));
        profile.GetSetting("missing", 0.25).Should().Be(0.25);
        profile.GetSetting(null, 7).Should().Be(7);
        profile.GetFlag("missing", true).Should().BeTrue();
        profile.GetFlag(null).Should().BeFalse();
        profile.HasSetting(null).Should().BeFalse();
        profile.RemoveSetting(null).Should().BeFalse();

        profile.SetFlag("invert", true);
        profile.GetSetting("invert").Should().Be(1);
        profile.SetFlag("invert", false);
        profile.GetSetting("invert").Should().Be(0);
        profile.GetFlag("invert", true).Should().BeFalse();
        profile.SetSetting("sensitivity", -0.5);
        profile.GetFlag("sensitivity").Should().BeTrue("any number but zero is on");
        profile.SettingNames.Should().BeEquivalentTo(new[] { "invert", "sensitivity" });
        profile.RemoveSetting("invert").Should().BeTrue();
        profile.HasSetting("invert").Should().BeFalse();
    }

    [Fact]
    public void Apply_MergesOrReplaces_AsOneChange_AndCopiesTheSources()
    {
        var mine = new InputProfile();
        mine.SetOverride("jump", InputSource.ForKey(Key.J));
        mine.SetOverride("fire", InputSource.ForKey(Key.F));
        mine.SetSetting("sensitivity", 2);
        mine.Layout = "left";
        var preset = new InputProfile();
        preset.SetOverride("jump", InputSource.ForKey(Key.K));
        preset.SetOverride("crouch", null);
        preset.SetSetting("invert", 1);
        int changes = 0;
        mine.Changed += () => changes++;

        mine.Apply(null);
        changes.Should().Be(0);

        mine.Apply(preset);
        changes.Should().Be(1);
        mine.TryGetOverride("jump", out var jump).Should().BeTrue();
        jump.Key.Should().Be(Key.K);
        jump.Should().NotBeSameAs(preset.TryGetOverride("jump", out var theirs) ? theirs : null, "a copy");
        mine.HasOverride("fire").Should().BeTrue("a merge keeps what the preset does not say");
        mine.TryGetOverride("crouch", out var crouch).Should().BeTrue();
        crouch.Should().BeNull();
        mine.GetSetting("sensitivity").Should().Be(2);
        mine.GetSetting("invert").Should().Be(1);
        mine.Layout.Should().Be("left", "a preset without a layout keeps the profile's");

        preset.Layout = "south";
        mine.Apply(preset, replace: true);
        changes.Should().Be(2);
        mine.OverriddenIds.Should().BeEquivalentTo(new[] { "jump", "crouch" });
        mine.HasSetting("sensitivity").Should().BeFalse("replacing drops the profile's own settings");
        mine.Layout.Should().Be("south");
    }

    // ------------------------------------------------------------------
    //  JSON
    // ------------------------------------------------------------------

    [Fact]
    public void Json_RoundTripsSettingsLayoutAndName_InASortedStableForm()
    {
        var profile = new InputProfile { Name = "couch", Layout = "south" };
        profile.SetOverride("zeta", InputSource.ForKey(Key.Z));
        profile.SetOverride("alpha", InputSource.ForMouseButton(MouseButton.Right));
        profile.SetSetting("zoom", 1.5);
        profile.SetFlag("invert_y", true);

        var json = profile.ToJson();
        var root = JsonNode.Parse(json).AsObject();
        root["overrides"].AsArray().Select(o => (string)o["id"]).Should().Equal("alpha", "zeta");
        root["settings"].AsObject().Select(p => p.Key).Should().Equal("invert_y", "zoom");
        ((string)root["layout"]).Should().Be("south");

        var back = InputProfile.FromJson(json, null, out var status);
        status.Should().Be(ProfileLoadStatus.Loaded);
        back.Name.Should().Be("couch");
        back.Layout.Should().Be("south");
        back.GetSetting("zoom").Should().Be(1.5);
        back.GetFlag("invert_y").Should().BeTrue();
        back.ToJson().Should().Be(json, "writing what was read gives the same text");

        JsonNode.Parse(new InputProfile().ToJson()).AsObject().ContainsKey("layout").Should().BeFalse("no layout is not written as one");
    }

    public static TheoryData<string, ProfileLoadStatus> Documents => new()
    {
        { null, ProfileLoadStatus.NotAProfile },
        { "", ProfileLoadStatus.NotAProfile },
        { "   ", ProfileLoadStatus.NotAProfile },
        { "{", ProfileLoadStatus.NotAProfile },
        { "null", ProfileLoadStatus.NotAProfile },
        { "[]", ProfileLoadStatus.NotAProfile },
        { "42", ProfileLoadStatus.NotAProfile },
        { "{}", ProfileLoadStatus.NotAProfile },
        { """{ "format": "1" }""", ProfileLoadStatus.NotAProfile },
        { """{ "format": 1.5 }""", ProfileLoadStatus.NotAProfile },
        { """{ "format": null }""", ProfileLoadStatus.NotAProfile },
        { """{ "format": true }""", ProfileLoadStatus.NotAProfile },
        { """{ "format": 0 }""", ProfileLoadStatus.UnsupportedFormat },
        { """{ "format": -1 }""", ProfileLoadStatus.UnsupportedFormat },
        { """{ "format": 2 }""", ProfileLoadStatus.UnsupportedFormat },
        { """{ "format": 1 }""", ProfileLoadStatus.Loaded },
        { """{ "format": 1.0 }""", ProfileLoadStatus.Loaded },
        { """{ "format": 2.0 }""", ProfileLoadStatus.UnsupportedFormat },
    };

    [Theory]
    [MemberData(nameof(Documents))]
    public void FromJson_SaysWhatADocumentIs(string text, ProfileLoadStatus expected)
    {
        var warnings = new List<string>();
        var profile = InputProfile.FromJson(text, warnings, out var status);
        status.Should().Be(expected);
        if (expected == ProfileLoadStatus.Loaded)
        {
            profile.Should().NotBeNull();
            profile.Count.Should().Be(0);
            profile.Name.Should().Be("default");
            profile.Layout.Should().BeNull();
            warnings.Should().BeEmpty();
        }
        else
        {
            profile.Should().BeNull();
            warnings.Should().ContainSingle();
            InputProfile.FromJson(text).Should().BeNull("the public form agrees");
        }
        if (expected == ProfileLoadStatus.UnsupportedFormat)
            warnings[0].Should().Contain($"reads up to {InputProfile.FormatVersion}");
    }

    [Fact]
    public void FromJson_KeepsWhatItCanRead_AndSaysWhatItSkipped()
    {
        const string text = """
        {
          "format": 1,
          "name": 7,
          "layout": ["not", "text"],
          "overrides": [
            { "id": "ok", "source": { "kind": "Key", "key": "J" } },
            { "id": "ok", "source": { "kind": "Key", "key": "K" } },
            { "id": "", "source": { "kind": "Key", "key": "J" } },
            { "id": 5, "source": { "kind": "Key", "key": "J" } },
            "a string",
            null,
            { "id": "no_source" },
            { "id": "bad_kind", "source": { "kind": "Laser" } },
            { "id": "missing_key", "source": { "kind": "Key" } },
            { "id": "cleared", "source": { "kind": "None" } },
            { "id": "numeric_key", "source": { "kind": "Key", "key": 32 } },
            { "id": "unknown_key_name", "source": { "kind": "Key", "key": "NotAKey" } },
            { "id": "from_a_future_context", "source": { "kind": "MouseButton", "mouseButton": "Right" } }
          ],
          "settings": { "a": 0.5, "b": true, "c": false, "d": "1", "e": null, "f": [1], "g": -3 }
        }
        """;
        var warnings = new List<string>();
        var profile = InputProfile.FromJson(text, warnings, out var status);
        status.Should().Be(ProfileLoadStatus.Loaded);
        profile.Name.Should().Be("default", "a name that is not text is ignored");
        profile.Layout.Should().BeNull();
        profile.OverriddenIds.Should().BeEquivalentTo(new[] { "ok", "cleared", "from_a_future_context" }, "an id no context has yet is kept");
        profile.TryGetOverride("ok", out var ok).Should().BeTrue();
        ok.Key.Should().Be(Key.K, "a repeated id: the last one counts");
        profile.TryGetOverride("cleared", out var cleared).Should().BeTrue();
        cleared.Should().BeNull();
        profile.GetSetting("a").Should().Be(0.5);
        profile.GetSetting("b").Should().Be(1);
        profile.GetSetting("c").Should().Be(0);
        profile.GetSetting("g").Should().Be(-3);
        profile.SettingNames.Should().BeEquivalentTo(new[] { "a", "b", "c", "g" });

        warnings.Should().HaveCount(13);   // the repeated id (S5-7) and the unknown key name each add one
        warnings.Should().Contain("'ok' is repeated; its last entry is used", "a repeated id is said (owner decision S5-7)");
        warnings.Should().ContainSingle(w => w.StartsWith("skipped 'unknown_key_name':"));
        warnings.Count(w => w == "skipped an entry without an id").Should().Be(4);
        warnings.Should().Contain("skipped 'no_source': not an object");
        warnings.Should().Contain("skipped 'bad_kind': unknown kind 'Laser'");
        warnings.Should().Contain("skipped 'missing_key': missing key");
        warnings.Should().ContainSingle(w => w.StartsWith("skipped 'numeric_key':"));
        warnings.Should().Contain("skipped setting 'd': not a number");
        warnings.Should().Contain("skipped setting 'e': not a number");
        warnings.Should().Contain("skipped setting 'f': not a number");
    }

    [Fact]
    public void FromJson_IgnoresSectionsOfTheWrongShape()
    {
        var warnings = new List<string>();
        var profile = InputProfile.FromJson("""{ "format": 1, "overrides": {"id": "x"}, "settings": [1, 2], "extra": {"future": true} }""", warnings);
        profile.Should().NotBeNull();
        profile.Count.Should().Be(0);
        profile.SettingNames.Should().BeEmpty();
        warnings.Should().BeEmpty("unknown and misshapen sections are left alone, as a newer minor writer may add them");
    }

    [Fact]
    public void SourceJson_RefusesMalformedSources_WithAReason()
    {
        string Error(string json)
        {
            InputSourceJson.FromJson(json == null ? null : JsonNode.Parse(json), out var error).Should().BeNull(json);
            return error;
        }

        Error(null).Should().Be("not an object");
        Error("[]").Should().Be("not an object");
        Error("{}").Should().Be("missing kind");
        Error("""{"kind": "Key", "key": "Space", "keyMatch": "Sideways"}""").Should().Be("unknown keyMatch 'Sideways'");
        Error("""{"kind": "Key", "key": "space"}""").Should().Be("unknown key 'space'", "enum names are case-sensitive");
        Error("""{"kind": "Key", "key": "99999"}""").Should().Be("unknown key '99999'", "a number that is no key");
        Error("""{"kind": "InputMapAction"}""").Should().Be("missing inputMapAction");
        Error("""{"kind": "Virtual"}""").Should().Be("missing virtualName");
        Error("""{"kind": "DeviceControl", "deviceType": "glove"}""").Should().Be("missing control");
        Error("""{"kind": "Composite", "mode": "AnyOf"}""").Should().Be("missing parts");
        Error("""{"kind": "Composite", "mode": "AnyOf", "parts": [{"kind": "Key"}]}""").Should().Be("bad part: missing key");

        InputSourceJson.FromJson(JsonNode.Parse("""{"kind": "JoyButton", "joyButton": "A"}"""), out var error).Device
            .Should().Be(SourceKey.AnyDevice, "no device: any device");
        error.Should().BeNull();
        InputSourceJson.FromJson(JsonNode.Parse("""{"kind": "Key", "key": "Space"}"""), out _).KeyMatch
            .Should().Be(KeyMatch.Physical, "an old file without a key match reads as physical");
    }

    [Fact]
    public void SourceJson_RefusesCompositesNestedDeeperThanPlayersRead()
    {
        var deep = InputSource.ForKey(Key.J);
        for (int i = 0; i < InputSource.MaxCompositeDepth; i++) deep = InputSource.Composite(CompositeMode.AnyOf, deep);
        var json = InputSourceJson.ToJson(deep);
        InputSourceJson.FromJson(json, out var error).Should().NotBeNull("as deep as players read is fine");
        error.Should().BeNull();

        var deeper = InputSource.Composite(CompositeMode.AnyOf, deep);
        Assert.Throws<InvalidOperationException>(() => InputSourceJson.ToJson(deeper));
        var wrapped = new JsonObject { ["kind"] = "Composite", ["mode"] = "AnyOf", ["parts"] = new JsonArray(json) };
        InputSourceJson.FromJson(wrapped, out error).Should().BeNull();
        error.Should().Contain("nested more than");
    }

    // ------------------------------------------------------------------
    //  A user's profiles
    // ------------------------------------------------------------------

    private sealed class UserSetup : IDisposable
    {
        public readonly EnhancedInput Host = new() { TickMode = TickMode.Manual };
        public readonly InputUser User;
        public readonly string Folder = Path.Combine(Path.GetTempPath(), "gei-profile-cov-" + Guid.NewGuid().ToString("N"));
        public readonly string ProfileId = "gei_cov_" + Guid.NewGuid().ToString("N");
        public int Changes;

        public UserSetup(EnhancedInputConfig config = null)
        {
            Directory.CreateDirectory(Folder);
            var context = Make.Context("game");
            context.Add(Make.Action("jump"), InputSource.ForKey(Key.Space)).Rebindable("jump_key");
            context.Add(Make.Action("fire"), InputSource.ForKey(Key.F)).Rebindable("fire_key");
            User = Host.CreateUser(InputRoute.Manual(), new InputUserOptions { ProfileId = ProfileId, Configuration = config });
            User.PushContext(context);
            User.Rebinding.BindingsChanged += () => Changes++;
        }

        public InputUserProfiles Profiles => User.Profiles;

        public string Write(string name, string text)
        {
            var path = Path.Combine(Folder, name);
            File.WriteAllText(path, text);
            return path.Replace('\\', '/');
        }

        public string PathOf(string name) => Path.Combine(Folder, name).Replace('\\', '/');

        public Key? Bound(string id) => User.Rebinding.GetSlot(id).CurrentSource?.Key;

        public void Dispose()
        {
            Host.Free();
            Directory.Delete(Folder, true);
            var file = ProjectSettings.GlobalizePath($"user://input/{ProfileId}.json");
            if (File.Exists(file)) File.Delete(file);
            var dir = ProjectSettings.GlobalizePath($"user://input/{ProfileId}");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void AFailedLoad_KeepsTheCurrentProfile_AndRaisesNothing()
    {
        using var s = new UserSetup();
        s.User.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.J));
        var current = s.Profiles.Current;
        s.Changes = 0;

        foreach (var (path, status) in new[]
                 {
                     (s.PathOf("none.json"), ProfileLoadStatus.Missing),
                     (s.Write("garbage.json", "{{{"), ProfileLoadStatus.NotAProfile),
                     (s.Write("future.json", """{ "format": 2, "overrides": [] }"""), ProfileLoadStatus.UnsupportedFormat),
                 })
        {
            s.Profiles.Load(path).Should().Be(status, path);
            s.Profiles.LastLoadStatus.Should().Be(status, path);
            s.Profiles.Current.Should().BeSameAs(current, path);
        }
        s.Bound("jump_key").Should().Be(Key.J);
        s.Changes.Should().Be(0);
    }

    [Fact]
    public void ALoad_ReplacesTheProfile_AndAppliesIt_WithOneChange()
    {
        using var s = new UserSetup();
        s.User.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.J));
        var before = s.Profiles.Current;
        var path = s.Write("fire.json", """{ "format": 1, "name": "shared", "overrides": [ { "id": "fire_key", "source": { "kind": "Key", "key": "G" } } ] }""");
        s.Changes = 0;

        s.Profiles.Load(path).Should().Be(ProfileLoadStatus.Loaded);
        s.Profiles.LastLoadStatus.Should().Be(ProfileLoadStatus.Loaded);
        s.Profiles.LastLoadWarnings.Should().BeEmpty();
        s.Profiles.Current.Should().NotBeSameAs(before);
        s.Profiles.Current.Name.Should().Be("shared");
        s.Bound("fire_key").Should().Be(Key.G);
        s.Bound("jump_key").Should().Be(Key.Space, "a load replaces: the old profile's rebinds are gone");
        s.Changes.Should().Be(1);

        before.SetOverride("fire_key", InputSource.ForKey(Key.H));
        s.Bound("fire_key").Should().Be(Key.G, "the replaced profile no longer reaches the user");
        s.Changes.Should().Be(1);
    }

    [Fact]
    public void SettingTheCurrentProfile_AppliesIt_AndNullGivesAnEmptyOne()
    {
        using var s = new UserSetup();
        var given = new InputProfile();
        given.SetOverride("jump_key", InputSource.ForKey(Key.U));
        s.Profiles.Current = given;
        s.Profiles.Current.Should().BeSameAs(given);
        s.Bound("jump_key").Should().Be(Key.U);

        given.SetOverride("jump_key", InputSource.ForKey(Key.I));
        s.Bound("jump_key").Should().Be(Key.I, "the user follows the profile it was given");

        s.Profiles.Current = null;
        s.Profiles.Current.Should().NotBeNull();
        s.Profiles.Current.Count.Should().Be(0);
        s.Bound("jump_key").Should().Be(Key.Space);
    }

    [Fact]
    public void SaveAndLoad_ByDefaultPath_RoundTrip()
    {
        using var s = new UserSetup();
        s.Profiles.DefaultPath.Should().Be($"user://input/{s.ProfileId}.json");
        s.Profiles.Folder.Should().Be($"user://input/{s.ProfileId}");
        s.User.Rebinding.Rebind("jump_key", InputSource.ForMouseButton(MouseButton.Middle));
        s.Profiles.Current.SetSetting("sensitivity", 0.75);
        s.Profiles.Save().Should().Be(Error.Ok);
        Godot.FileAccess.FileExists(s.Profiles.DefaultPath + ".tmp").Should().BeFalse("the temporary file is moved over the target");

        s.User.Rebinding.ResetAll();
        s.Profiles.Current.SetSetting("sensitivity", 3);
        s.Profiles.Load().Should().Be(ProfileLoadStatus.Loaded);
        s.User.Rebinding.GetSlot("jump_key").CurrentSource.MouseButton.Should().Be(MouseButton.Middle);
        s.Profiles.Current.GetSetting("sensitivity").Should().Be(0.75);
    }

    [Fact]
    public void Presets_MergeOrReplace_ByNameOrPath()
    {
        var folder = Path.Combine(Path.GetTempPath(), "gei-presets-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var lefty = Path.Combine(folder, "left-handed.json").Replace('\\', '/');
        File.WriteAllText(lefty, """{ "format": 1, "overrides": [ { "id": "jump_key", "source": { "kind": "Key", "key": "Kp0" } } ], "settings": { "invert": 1 } }""");
        var config = new EnhancedInputConfig { ProfilePresets = new[] { lefty, "", null } };
        try
        {
            using var s = new UserSetup(config);
            s.Profiles.GetPresets().Should().Equal("left-handed");
            s.User.Rebinding.Rebind("fire_key", InputSource.ForKey(Key.G));
            s.Changes = 0;

            s.Profiles.ApplyPreset("left-handed").Should().Be(ProfileLoadStatus.Loaded);
            s.Bound("jump_key").Should().Be(Key.Kp0);
            s.Bound("fire_key").Should().Be(Key.G, "merged: the user's own rebinds stay");
            s.Profiles.Current.GetFlag("invert").Should().BeTrue();
            s.Changes.Should().Be(1, "a preset is one change");

            s.Profiles.ApplyPreset(lefty, replace: true).Should().Be(ProfileLoadStatus.Loaded, "by its path too");
            s.Bound("fire_key").Should().Be(Key.F, "replaced: only the preset's rebinds");

            s.Changes = 0;
            s.Profiles.ApplyPreset(null).Should().Be(ProfileLoadStatus.InvalidName);
            s.Profiles.ApplyPreset("").Should().Be(ProfileLoadStatus.InvalidName);
            s.Profiles.ApplyPreset("right-handed").Should().NotBe(ProfileLoadStatus.Loaded, "no such preset or file");
            s.Profiles.ApplyPreset(s.PathOf("missing.json")).Should().Be(ProfileLoadStatus.Missing);
            s.Profiles.ApplyPreset(s.Write("bad.json", "nope"), replace: true).Should().Be(ProfileLoadStatus.NotAProfile);
            s.Profiles.ApplyPreset(null).Should().Be(ProfileLoadStatus.InvalidName, "a blank path, as ApplyPreset(null) and GDScript's apply_preset(\"\")");
            s.Profiles.ApplyPreset("").Should().Be(ProfileLoadStatus.InvalidName);
            s.Bound("jump_key").Should().Be(Key.Kp0, "a preset that does not load changes nothing, even with replace");
            s.Changes.Should().Be(0);
            s.Profiles.LastLoadStatus.Should().Be(ProfileLoadStatus.None, "presets are not loads of the user's profile");
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void GetPresets_IsEmpty_WithoutAConfiguration()
    {
        using var s = new UserSetup();
        s.Profiles.GetPresets().Should().BeEmpty();
        s.Profiles.get_presets().Should().BeEmpty();
    }

    [Fact]
    public void Export_WritesAProfileAnotherUserLoads()
    {
        using var s = new UserSetup();
        s.User.Rebinding.Clear("fire_key");
        var path = s.PathOf("sub/dir/export.json");
        s.Profiles.Save(path).Should().Be(Error.Ok, "missing folders are made");
        File.Exists(path).Should().BeTrue();

        var other = s.Host.CreateUser(InputRoute.Manual());
        other.PushContext(s.User.Contexts[0]);
        other.Profiles.Load(path).Should().Be(ProfileLoadStatus.Loaded);
        other.Rebinding.GetSlot("fire_key").CurrentSource.Should().BeNull("a cleared slot travels as cleared");
    }

    [Fact]
    public void GDScript_Profiles_UseEmptyPathsForTheDefault_AndReportErrorCodes()
    {
        using var s = new UserSetup();
        var p = s.Profiles;
        p.get_id().Should().Be(s.ProfileId);
        p.get_default_path().Should().Be(p.DefaultPath);
        p.get_folder().Should().Be(p.Folder);
        p.get_last_load_status().Should().Be((int)ProfileLoadStatus.None);
        p.get_last_load_warnings().Should().BeEmpty();

        s.User.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.Y));
        p.save("").Should().Be((int)Error.Ok);
        File.Exists(ProjectSettings.GlobalizePath(p.DefaultPath)).Should().BeTrue("\"\" is the default path");
        s.User.Rebinding.ResetAll();
        p.load("").Should().Be(ProfileLoadStatus.Loaded);
        s.Bound("jump_key").Should().Be(Key.Y);

        p.save_as("../out").Should().Be(Error.InvalidParameter);
        p.save_as("slot1").Should().Be(Error.Ok);
        p.list().Should().Equal("slot1");
        p.load_named("slot1").Should().Be(ProfileLoadStatus.Loaded);
        p.load_named("a:b").Should().Be(ProfileLoadStatus.InvalidName);
        p.get_last_load_status().Should().Be(ProfileLoadStatus.InvalidName);
        p.delete("slot1").Should().Be(Error.Ok);
        p.delete("slot1").Should().Be(Error.FileNotFound, "gone already");
        p.list().Should().BeEmpty();

        var exported = s.PathOf("exp.json");
        p.save(exported).Should().Be(Error.Ok);
        p.apply_preset(exported, true).Should().Be(ProfileLoadStatus.Loaded);
        p.apply_preset("nothing-like-it", false).Should().NotBe(ProfileLoadStatus.Loaded);
        p.apply_preset(s.PathOf("none.json"), false).Should().Be(ProfileLoadStatus.Missing);
    }

    [Fact]
    public void OnAClosedUser_ReadsAreEmpty_AndChangesAreRefused()
    {
        using var s = new UserSetup();
        var p = s.Profiles;
        p.Load(s.PathOf("none.json"));
        s.User.Close();

        p.Current.Should().BeNull();
        p.Id.Should().BeEmpty();
        p.DefaultPath.Should().BeEmpty();
        p.Folder.Should().BeEmpty();
        p.IsIdPersistent.Should().BeFalse();
        p.LastLoadStatus.Should().Be(ProfileLoadStatus.None);
        p.LastLoadWarnings.Should().BeEmpty();
        p.List().Should().BeEmpty();
        p.GetPresets().Should().BeEmpty();
        Assert.Throws<ObjectDisposedException>(() => p.Save());
        Assert.Throws<ObjectDisposedException>(() => p.Load());
        Assert.Throws<ObjectDisposedException>(() => p.SaveAs("x"));
        Assert.Throws<ObjectDisposedException>(() => p.LoadNamed("x"));
        Assert.Throws<ObjectDisposedException>(() => p.Delete("x"));
        Assert.Throws<ObjectDisposedException>(() => p.ApplyPreset("x"));
        Assert.Throws<ObjectDisposedException>(() => p.ApplyPreset("x"));
        Assert.Throws<ObjectDisposedException>(() => p.Save("x"));
        Assert.Throws<ObjectDisposedException>(() => p.Current = new InputProfile());

        p.save("").Should().Be(Error.Unavailable);
        p.save_as("x").Should().Be(Error.Unavailable);
        p.save("x").Should().Be(Error.Unavailable);
        p.load("").Should().Be(ProfileLoadStatus.None);
        p.load_named("x").Should().Be(ProfileLoadStatus.None);
        p.delete("x").Should().Be(Error.Unavailable);
        p.apply_preset("x", false).Should().Be((int)ProfileLoadStatus.None);
        p.apply_preset("x", false).Should().Be((int)ProfileLoadStatus.None);
        p.get_id().Should().BeEmpty();
        p.list().Should().BeEmpty();
    }

    // ------------------------------------------------------------------
    //  Hand-edited and damaged files
    // ------------------------------------------------------------------

    [Theory]
    [InlineData("{\"format\": 1, \"format\": 1}")]
    [InlineData("{\"format\": 1, \"settings\": {\"look\": 1, \"look\": 2}}")]
    [InlineData("{\"format\": 1, \"overrides\": [{\"id\": \"jump\", \"id\": \"jump\", \"source\": {\"kind\": \"Key\", \"key\": \"J\"}}]}")]
    public void ADuplicateKey_IsReported_NotThrown(string text)
    {
        var warnings = new List<string>();
        var act = () => InputProfile.FromJson(text, warnings, out _);
        act.Should().NotThrow("a hand-edited file with a repeated key is a damaged file, not a crash");
        warnings.Should().NotBeEmpty();
    }

    [Fact]
    public void ADuplicateKey_InTheRoot_IsNotAProfile()
    {
        InputProfile.FromJson("{\"format\": 1, \"format\": 1}", new List<string>(), out var status).Should().BeNull();
        status.Should().Be(ProfileLoadStatus.NotAProfile);
    }

    [Fact]
    public void ADuplicateKey_InOneEntry_SkipsThatEntryOnly()
    {
        var warnings = new List<string>();
        var profile = InputProfile.FromJson(
            "{\"format\": 1, \"overrides\": [{\"id\": \"a\", \"id\": \"a\"}, {\"id\": \"b\", \"source\": {\"kind\": \"Key\", \"key\": \"B\"}}],"
            + " \"settings\": {\"look\": 2}}", warnings, out var status);
        status.Should().Be(ProfileLoadStatus.Loaded);
        profile.HasOverride("a").Should().BeFalse();
        profile.HasOverride("b").Should().BeTrue();
        profile.GetSetting("look").Should().Be(2);
        warnings.Should().ContainSingle();
    }

    [Fact]
    public void ASettingTooLargeForADouble_IsSkipped_SoTheProfileStillSaves()
    {
        var warnings = new List<string>();
        var profile = InputProfile.FromJson("{\"format\": 1, \"settings\": {\"look\": 1e400, \"aim\": 0.5}}", warnings, out var status);
        status.Should().Be(ProfileLoadStatus.Loaded);
        profile.HasSetting("look").Should().BeFalse("JSON has no infinity: the value could never be saved again");
        profile.GetSetting("aim").Should().Be(0.5);
        warnings.Should().ContainSingle(w => w.Contains("look"));
        profile.Invoking(p => p.ToJson()).Should().NotThrow();
    }
}
