using Godot;

namespace GodotEnhancedInput.Tests.Compatibility;

/// <summary>
/// Setup fingerprints (<see cref="InputFingerprint"/>): every stored property of every saved type is part of one (checked
/// over the whole saved schema, so a new property is covered without a test of its own), the same setup gives the same
/// fingerprint however it was made or loaded, and a replay into a different setup says so.
/// </summary>
[Collection("Godot")]
public class InputFingerprintTests
{
    /// <summary>Changing any one stored property of any saved resource type changes the resource's fingerprint.</summary>
    [Fact]
    public void Every_stored_property_is_part_of_the_fingerprint()
    {
        var missed = new List<string>();
        foreach (var type in SavedSchema.SavedTypes().Where(t => typeof(Resource).IsAssignableFrom(t)))
        {
            var plain = (Resource)Activator.CreateInstance(type);
            var filled = (Resource)Activator.CreateInstance(type);
            FixtureCapture.FillWithValues(filled);
            string before = InputFingerprint.Of(plain);
            foreach (var info in SavedSchema.StoredProperties(filled))
            {
                string name = (string)info["name"];
                var value = filled.Get(name);
                if (SavedValues.Text(value) == SavedValues.Text(plain.Get(name))) continue;   // no other value could be made
                var probe = (Resource)Activator.CreateInstance(type);
                probe.Set(name, value);
                if (SavedValues.Text(probe.Get(name)) == SavedValues.Text(plain.Get(name))) continue;   // the setter refused it here
                if (InputFingerprint.Of(probe) == before) missed.Add($"{type.Name}.{name}");
            }
        }
        Assert.True(missed.Count == 0, "Properties the fingerprint does not see:\n" + string.Join("\n", missed));
    }

    /// <summary>A resource saved and loaded again has the fingerprint it had; a copy made by hand does too.</summary>
    [Fact]
    public void The_same_setup_gives_the_same_fingerprint()
    {
        var context = Make.Context("fp", Make.Bind(Make.Action("jump"), Key.Space, new HoldTrigger { HoldSeconds = 0.4f }));
        var again = Make.Context("fp", Make.Bind(Make.Action("jump"), Key.Space, new HoldTrigger { HoldSeconds = 0.4f }));
        Assert.Equal(InputFingerprint.Of(context), InputFingerprint.Of(again));
        string path = "user://gei_compat/fingerprint.tres";
        DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath("user://gei_compat"));
        Assert.Equal(Error.Ok, ResourceSaver.Save(context, path));
        var loaded = ResourceLoader.Load<EnhancedInputMappingContext>(path, "", ResourceLoader.CacheMode.IgnoreDeep);
        Assert.Equal(InputFingerprint.Of(context), InputFingerprint.Of(loaded));
        ((HoldTrigger)again.Bindings[0].Triggers[0]).HoldSeconds = 0.5f;
        Assert.NotEqual(InputFingerprint.Of(context), InputFingerprint.Of(again));
    }

    /// <summary>
    /// Review finding B5: a user's fingerprint covers its whole setup data, not only its active contexts and profile.
    /// Two users with the same contexts and profile differ when their configuration's layout, control scheme or default
    /// settings differ, or when they use another scheme or layout; the same setup built twice is equal.
    /// </summary>
    [Fact]
    public void A_users_fingerprint_covers_its_configuration_scheme_and_layout()
    {
        string Fingerprint(Action<EnhancedInputConfig> change = null, Action<InputPlayer, EnhancedInputConfig> use = null)
        {
            var context = Make.Context("fp", Make.Bind(Make.Action("jump"), Key.Space));
            var keys = new InputControlScheme { Name = "keys", RequiredDevices = DeviceKinds.KeyboardMouse };
            var pad = new InputControlScheme { Name = "pad", RequiredDevices = DeviceKinds.Joypad };
            var layout = new InputBindingLayout { Id = "alt", DisplayName = "Alternative" };
            var config = new EnhancedInputConfig
            {
                Contexts = new() { context }, StartupContexts = new() { context },
                ControlSchemes = new() { keys, pad }, DefaultControlScheme = keys, Layouts = new() { layout },
            };
            config.DefaultSettings["look"] = 1.0;
            change?.Invoke(config);
            using var rig = new Rig();
            rig.Player.LoadConfiguration(config);
            rig.Player.ActiveMode = keys;
            use?.Invoke(rig.Player, config);
            return InputFingerprint.OfUser(rig.Player);
        }

        string plain = Fingerprint();
        Assert.Equal(plain, Fingerprint());
        var differ = new Dictionary<string, string>
        {
            ["a layout defined differently under the same id"] = Fingerprint(c => c.Layouts[0].DisplayName = "Other"),
            ["a control scheme defined differently"] = Fingerprint(c => c.ControlSchemes[1].RequiredDevices = DeviceKinds.Touch),
            ["another default setting"] = Fingerprint(c => c.DefaultSettings["look"] = 2.0),
            ["another active scheme"] = Fingerprint(use: (p, c) => p.ActiveMode = c.ControlSchemes[1]),
            ["another active layout"] = Fingerprint(use: (p, c) => p.SetLayout(c.Layouts[0])),
        };
        var same = differ.Where(d => d.Value == plain).Select(d => d.Key).ToList();
        Assert.True(same.Count == 0, "Not seen by the user's fingerprint: " + string.Join(", ", same));
    }

    /// <summary>
    /// A recording keeps its user's setup fingerprint through JSON; a replay into the same setup is quiet, one into a
    /// user with another binding warns that it may not play back the same.
    /// </summary>
    [Fact]
    public void A_replay_into_another_setup_says_so()
    {
        EnhancedInputMappingContext Setup(Key key) => Make.Context("fp", Make.Bind(Make.Action("jump"), key));
        InputRecording recording;
        using (var rig = new Rig().Add(Setup(Key.Space)))
        {
            rig.Player.StartRecording();
            rig.Press(Key.Space).Tick().Release(Key.Space).Tick();
            recording = InputRecording.FromJson(rig.Player.StopRecording().ToJson());
        }
        Assert.False(string.IsNullOrEmpty(recording.SetupFingerprint));
        Assert.Equal(1, Warnings(Setup(Key.Enter), recording));
        Assert.Equal(0, Warnings(Setup(Key.Space), recording));
    }

    private static int Warnings(EnhancedInputMappingContext context, InputRecording recording)
    {
        using var rig = new Rig().Add(context);
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        try { rig.Player.StartReplay(recording); }
        finally { OS.RemoveLogger(log); }
        return log.Entries.Count(e => e.Message.Contains("may not play back the same", StringComparison.Ordinal));
    }
}
