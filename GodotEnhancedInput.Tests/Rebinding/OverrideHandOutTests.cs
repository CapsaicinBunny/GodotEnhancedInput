using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Rebinding;

/// <summary>
/// A profile's overrides leave the runtime only as copies: every public read that can carry one (the profile itself,
/// the effective source, slots, conflicts, a rebind's result, prompts, the fully resolved binding and their GDScript
/// dictionaries) hands out a deep copy, so changing it, or one of a composite's parts, never changes what is stored.
/// Sources the game authored are handed out as they are. Also the blank names and paths of profile loads.
/// </summary>
[Collection("Godot")]
public sealed class OverrideHandOutTests
{
    private sealed class Setup : IDisposable
    {
        public readonly UserRig Rig = new();
        public readonly EnhancedInputAction Jump = Make.Action("handout_jump");
        public readonly EnhancedInputAction Fire = Make.Action("handout_fire");
        public readonly EnhancedInputMappingContext Game = Make.Context("handout_game");
        public readonly ActionBinding JumpKey, FireKey;

        public Setup()
        {
            JumpKey = Game.Add(Jump, InputSource.ForKey(Key.Space)).Rebindable("jump_key");
            FireKey = Game.Add(Fire, InputSource.ForKey(Key.F)).Rebindable("fire_key");
            Rig.Add(Game).Tick();
        }

        public InputUser User => Rig.User;

        public InputProfile Profile => User.Profiles.Current;

        public void Dispose() => Rig.Dispose();
    }

    // Ctrl + J: a composite whose parts are sources of their own.
    private static InputSource CtrlJ() => InputSource.Composite(CompositeMode.WithModifiers, InputSource.ForKey(Key.Ctrl), InputSource.ForKey(Key.J));

    private static string Json(InputSource source) => InputSourceJson.ToJson(source).ToJsonString();

    // Changes a handed-out source everywhere a caller could: itself, its parts, and its list of parts.
    private static void Vandalise(InputSource source)
    {
        source.Should().NotBeNull();
        var parts = source.Parts;
        parts.Count.Should().Be(2, "the composite's parts come with it");
        parts[0].Key = Key.Alt;
        parts[1].Key = Key.Q;
        parts.Add(InputSource.ForKey(Key.Z));
        source.CompositeMode = CompositeMode.AnyOf;
    }

    // The stored override, its parts, and what it says: taken before, compared after.
    private sealed record Stored(InputSource Source, InputSource First, InputSource Second, string Json);

    private static Stored Peek(InputProfile profile, string id)
    {
        profile.TryPeekOverride(id, out var stored).Should().BeTrue();
        return new Stored(stored, stored.Parts[0], stored.Parts[1], Json(stored));
    }

    private static void ShouldBeUntouched(InputProfile profile, string id, Stored before, string because)
    {
        profile.TryPeekOverride(id, out var now).Should().BeTrue();
        now.Should().BeSameAs(before.Source, because);
        Json(now).Should().Be(before.Json, because);
        now.Parts.Count.Should().Be(2, because);
        now.Parts[0].Should().BeSameAs(before.First);
        now.Parts[1].Should().BeSameAs(before.Second);
        before.First.Key.Should().Be(Key.Ctrl, because);
        before.Second.Key.Should().Be(Key.J, because);
        now.CompositeMode.Should().Be(CompositeMode.WithModifiers, because);
    }

    [Fact]
    public void EveryPublicRead_HandsOutACopyOfACompositeOverride_AndNeverTheStoredOneOrItsParts()
    {
        using var s = new Setup();
        s.User.Rebinding.Rebind("fire_key", CtrlJ()).Applied.Should().BeTrue();
        s.Rig.Tick();
        var before = Peek(s.Profile, "fire_key");
        int changes = 0;
        s.Profile.Changed += () => changes++;

        s.Profile.TryGetOverride("fire_key", out var fromProfile).Should().BeTrue();
        fromProfile.Should().NotBeSameAs(before.Source);
        Vandalise(fromProfile);
        ShouldBeUntouched(s.Profile, "fire_key", before, "TryGetOverride hands out a copy");

        var effective = s.User.Rebinding.GetEffectiveSource(s.FireKey, s.Game);
        Json(effective).Should().Be(before.Json);
        Vandalise(effective);
        ShouldBeUntouched(s.Profile, "fire_key", before, "GetEffectiveSource hands out a copy");

        var slot = s.User.Rebinding.GetSlot("fire_key");
        slot.IsOverridden.Should().BeTrue();
        Vandalise(slot.CurrentSource);
        ShouldBeUntouched(s.Profile, "fire_key", before, "GetSlot hands out a copy");
        var listed = s.User.Rebinding.GetSlots().Single(x => x.Id == "fire_key");
        Vandalise(listed.CurrentSource);
        ShouldBeUntouched(s.Profile, "fire_key", before, "GetSlots hands out a copy");

        var conflict = s.User.Rebinding.FindConflicts("jump_key", CtrlJ()).Should().ContainSingle().Which;
        conflict.RebindId.Should().Be("fire_key");
        Json(conflict.Source).Should().Be(before.Json);
        Vandalise(conflict.Source);
        ShouldBeUntouched(s.Profile, "fire_key", before, "FindConflicts hands out a copy");

        var prompt = s.User.Prompts.List(s.Fire, InputDeviceKind.KeyboardMouse).Should().ContainSingle().Which;
        Json(prompt.Source).Should().Be(before.Json);
        var text = prompt.Text;
        Vandalise(prompt.Source);
        ShouldBeUntouched(s.Profile, "fire_key", before, "Prompts.List hands out a copy");
        s.User.Prompts.Text(s.Fire, InputDeviceKind.KeyboardMouse).Should().Be(text, "the user's prompts still read the stored override");

        var resolved = s.User.Layouts.ResolveEffectiveBinding(s.FireKey, s.Game);
        resolved.IsRebound.Should().BeTrue();
        Json(resolved.Source).Should().Be(before.Json);
        Vandalise(resolved.Source);
        ShouldBeUntouched(s.Profile, "fire_key", before, "ResolveEffectiveBinding hands out a copy");

        // A rebind that meets the override: its conflicts, and the result's sources, are copies too.
        var result = s.User.Rebinding.Rebind("jump_key", CtrlJ(), RebindConflictPolicy.Allow);
        result.Applied.Should().BeTrue();
        var met = result.Conflicts.Should().ContainSingle().Which;
        met.RebindId.Should().Be("fire_key");
        Vandalise(met.Source);
        ShouldBeUntouched(s.Profile, "fire_key", before, "RebindResult.Conflicts hands out copies");
        var jumpBefore = Peek(s.Profile, "jump_key");
        Vandalise(result.Source);
        ShouldBeUntouched(s.Profile, "jump_key", jumpBefore, "the source given to Rebind is stored as a copy");
        var again = s.User.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.K));
        Vandalise(again.PreviousSource);
        s.Profile.TryGetOverride("jump_key", out var jumpNow).Should().BeTrue();
        jumpNow.Key.Should().Be(Key.K);
        ShouldBeUntouched(s.Profile, "fire_key", before, "nothing above reached the fire slot");

        changes.Should().Be(2, "only the two rebinds changed the profile");
        s.Rig.Tick();
        s.User.Rebinding.GetEffectiveSource(s.FireKey, s.Game).Should().Match<InputSource>(x => Json(x) == before.Json, "the binding still reads Ctrl + J");
    }

    [Fact]
    public void TheGDScriptDictionaries_CarryCopiesOfACompositeOverride()
    {
        using var s = new Setup();
        s.User.Rebinding.Rebind("fire_key", CtrlJ());
        var before = Peek(s.Profile, "fire_key");
        var r = s.User.Rebinding;

        foreach (var slot in r.get_slots())
            if ((string)slot["id"] == "fire_key") Vandalise(slot["current_source"].As<InputSource>());
        ShouldBeUntouched(s.Profile, "fire_key", before, "get_slots");
        Vandalise(r.get_slot("fire_key")["current_source"].As<InputSource>());
        ShouldBeUntouched(s.Profile, "fire_key", before, "get_slot");
        Vandalise(r.get_effective_source(s.FireKey, s.Game));
        ShouldBeUntouched(s.Profile, "fire_key", before, "get_effective_source");
        var conflicts = r.find_conflicts("jump_key", CtrlJ(), (int)ConflictScope.SameContext);
        conflicts.Count.Should().Be(1);
        Vandalise(conflicts[0]["source"].As<InputSource>());
        ShouldBeUntouched(s.Profile, "fire_key", before, "find_conflicts");
        var resolved = s.User.Layouts.resolve_effective_binding(s.FireKey, s.Game);
        resolved["rebound"].AsBool().Should().BeTrue();
        Vandalise(resolved["source"].As<InputSource>());
        ShouldBeUntouched(s.Profile, "fire_key", before, "resolve_effective_binding");
        var result = r.rebind("jump_key", CtrlJ(), (int)RebindConflictPolicy.Allow, (int)ConflictScope.SameContext);
        Vandalise(result["conflicts"].AsGodotArray()[0].AsGodotDictionary()["source"].As<InputSource>());
        ShouldBeUntouched(s.Profile, "fire_key", before, "rebind's conflicts");
    }

    [Fact]
    public void AuthoredSources_AreHandedOutAsTheyAre_SoAReadWithoutARebindCopiesNothing()
    {
        using var s = new Setup();
        s.User.Rebinding.GetEffectiveSource(s.JumpKey, s.Game).Should().BeSameAs(s.JumpKey.Source, "the game's own resource");
        s.User.Rebinding.GetSlot("jump_key").CurrentSource.Should().BeSameAs(s.JumpKey.Source);
        s.User.Prompts.List(s.Jump, InputDeviceKind.KeyboardMouse).Should().ContainSingle()
            .Which.Source.Should().BeSameAs(s.JumpKey.Source, "a binding's own glyph is found by its source");
        s.User.Rebinding.FindConflicts("fire_key", InputSource.ForKey(Key.Space)).Should().ContainSingle()
            .Which.Source.Should().BeSameAs(s.JumpKey.Source);
        var resolved = s.User.Layouts.ResolveEffectiveBinding(s.JumpKey, s.Game);
        resolved.IsRebound.Should().BeFalse();
        resolved.Source.Should().BeSameAs(s.JumpKey.Source);
    }

    [Fact]
    public void ResolveEffectiveBinding_AppliesTheProfileOverResolveBinding()
    {
        using var s = new Setup();
        var glyph = new PlaceholderTexture2D();
        s.FireKey.PromptGlyph = glyph;
        var layouts = s.User.Layouts;

        var plain = layouts.ResolveEffectiveBinding(s.FireKey, s.Game);
        plain.IsRebound.Should().BeFalse();
        plain.IsChanged.Should().BeFalse();
        plain.PromptGlyph.Should().BeSameAs(glyph);
        plain.Source.Should().BeSameAs(layouts.ResolveBinding(s.FireKey, s.Game).Source);

        s.User.Rebinding.Rebind("fire_key", InputSource.ForKey(Key.G));
        var authored = layouts.ResolveBinding(s.FireKey, s.Game);
        authored.IsRebound.Should().BeFalse("the layout's resolution comes before the profile");
        authored.Source.Key.Should().Be(Key.F);
        authored.PromptGlyph.Should().BeSameAs(glyph);
        var rebound = layouts.ResolveEffectiveBinding(s.FireKey, s.Game);
        rebound.IsRebound.Should().BeTrue();
        rebound.IsChanged.Should().BeTrue();
        rebound.Source.Key.Should().Be(Key.G);
        rebound.PromptGlyph.Should().BeNull("a rebound input shows its own glyph");
        rebound.RebindId.Should().Be("fire_key");
        rebound.Enabled.Should().BeTrue();
        var data = layouts.resolve_effective_binding(s.FireKey, s.Game);
        data["source"].As<InputSource>().Key.Should().Be(Key.G);
        data["rebound"].AsBool().Should().BeTrue();
        layouts.resolve_binding(s.FireKey, s.Game)["rebound"].AsBool().Should().BeFalse();

        s.User.Rebinding.Clear("fire_key");
        var cleared = layouts.ResolveEffectiveBinding(s.FireKey, s.Game);
        cleared.IsRebound.Should().BeTrue("a cleared slot is the profile's too");
        cleared.Source.Should().BeNull();

        Assert.Throws<ArgumentNullException>(() => layouts.ResolveEffectiveBinding(null, s.Game));
        Assert.Throws<ArgumentNullException>(() => layouts.ResolveEffectiveBinding(s.FireKey, null));
        layouts.resolve_effective_binding(null, s.Game).Should().BeNull();

        s.User.Close();
        var closed = layouts.ResolveEffectiveBinding(s.FireKey, s.Game);
        closed.IsRebound.Should().BeFalse("a closed user reads the base binding");
        closed.Source.Should().BeSameAs(s.FireKey.Source);
    }

    [Fact]
    public void BlankNamesAndPaths_AreInvalid_InCSharpAndGDScript()
    {
        using var s = new Setup();
        var p = s.User.Profiles;
        s.User.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.K));
        var profile = p.Current;
        foreach (var blank in new[] { "", " ", "\t ", "\n" })
        {
            p.ImportPreset(blank).Should().Be(ProfileLoadStatus.InvalidName, $"ImportPreset(\"{blank}\")");
            p.ApplyPreset(blank).Should().Be(ProfileLoadStatus.InvalidName, $"ApplyPreset(\"{blank}\")");
            p.LoadNamed(blank).Should().Be(ProfileLoadStatus.InvalidName);
            p.Load(blank).Should().Be(ProfileLoadStatus.InvalidName, "a blank path is no file, as Save refuses it");
            p.LastLoadStatus.Should().Be(ProfileLoadStatus.InvalidName);
            p.Save(blank).Should().Be(Error.InvalidParameter);
            p.Export(blank).Should().Be(Error.InvalidParameter);
            p.SaveAs(blank).Should().Be(Error.InvalidParameter);
            profile.Save(blank).Should().Be(Error.InvalidParameter);
            InputProfile.Load(blank).Should().BeNull();
            if (blank.Length == 0) continue;   // "" is the default path in GDScript's load and save
            p.import_preset(blank, false).Should().Be((int)ProfileLoadStatus.InvalidName);
            p.apply_preset(blank, true).Should().Be((int)ProfileLoadStatus.InvalidName);
            p.load(blank).Should().Be((int)ProfileLoadStatus.InvalidName);
            p.save(blank).Should().Be((int)Error.InvalidParameter);
            p.export(blank).Should().Be((int)Error.InvalidParameter);
        }
        p.import_preset("", false).Should().Be((int)ProfileLoadStatus.InvalidName);
        p.apply_preset("", false).Should().Be((int)ProfileLoadStatus.InvalidName);
        p.Current.Should().BeSameAs(profile, "nothing was loaded");
        s.User.Rebinding.GetSlot("jump_key").CurrentSource.Key.Should().Be(Key.K, "nor applied");
        p.Folder.Should().NotBeNullOrWhiteSpace();
    }
}
