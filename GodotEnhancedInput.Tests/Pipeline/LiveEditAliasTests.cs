using FluentAssertions;
using Godot;
using Godot.Collections;
using Xunit;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// Edits through aliases of a binding's lists (docs/ownership.md, "When an edit is seen") in the ways a game makes them:
/// a reorder, a list two players share, an edit from a callback, GDScript edits through the getter, the inspector's
/// way (properties read and set by name), and bindings loaded from a .tres file, whose loader hands every list in.
/// </summary>
[Collection("Godot")]
public class LiveEditAliasTests
{
    // Scale then clamp gives 1; clamp then scale gives 2: the order is the only difference.
    private static (EnhancedInputAction Steer, ActionBinding Binding) ScaleThenClamp()
    {
        var steer = Make.Action("steer", ActionValueKind.Axis1D);
        return (steer, ActionBinding.Create(steer, InputSource.ForKey(Key.D), new ScaleModifier { Scale = new Vector3(2f, 2f, 2f) }, new ClampModifier()));
    }

    [Fact]
    public void AReorderThroughAnAlias_TakesEffectAtTheNextTick()
    {
        var (steer, binding) = ScaleThenClamp();
        using var rig = new Rig().Add(Make.Context("C", binding));
        rig.Press(Key.D).Tick();
        rig.Player.GetValue(steer).AsFloat().Should().Be(1f);
        var modifiers = binding.Modifiers;
        (modifiers[0], modifiers[1]) = (modifiers[1], modifiers[0]);   // same items, same count, swapped
        rig.Tick();
        rig.Player.GetValue(steer).AsFloat().Should().Be(2f, "clamping first leaves the scaled value");
    }

    [Fact]
    public void AListTwoPlayersShare_EditedThroughAnAlias_IsSeenByBoth()
    {
        var jump = Make.Action("jump");
        var shared = new Array<InputTrigger>();
        var first = Make.Bind(jump, Key.K);
        var second = Make.Bind(jump, Key.K);
        first.Triggers = shared;
        second.Triggers = shared;
        using var a = new Rig().Add(Make.Context("A", first));
        using var b = new Rig().Add(Make.Context("B", second));
        a.Tick();
        b.Tick();
        shared.Add(new PressedTrigger());
        a.Press(Key.K).Tick();
        b.Press(Key.K).Tick();
        a.Tick();
        b.Tick();
        a.Player.IsTriggered(jump).Should().BeFalse("the Pressed trigger fires once, not while K is held");
        b.Player.IsTriggered(jump).Should().BeFalse("the same list, read by the other player");
    }

    [Fact]
    public void AListEditedFromACallback_TakesEffectAtTheNextTick()
    {
        var open = Make.Action("open");
        var jump = Make.Action("jump");
        var jumpBinding = Make.Bind(jump, Key.Space);
        var triggers = jumpBinding.Triggers;
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(open, Key.Tab), jumpBinding));
        rig.Player.Bind(open, ActionEvents.Triggered, _ => { if (triggers.Count == 0) triggers.Add(new HoldTrigger { HoldSeconds = 0.5f }); });
        rig.Tick();
        rig.Press(Key.Tab).Tick();
        rig.Release(Key.Tab).Press(Key.Space).Tick();
        rig.Player.IsTriggered(jump).Should().BeFalse("the hold the callback added applies from the next tick");
        rig.TickFor(0.6);
        rig.Player.IsTriggered(jump).Should().BeTrue();
    }

    private const string Editor = """
        extends RefCounted
        func append(binding, trigger):
            binding.Triggers.append(trigger)
        func replace_first(binding, trigger):
            binding.Triggers[0] = trigger
        func keep(binding):
            return binding.Triggers
        """;

    private static RefCounted ScriptEditor()
    {
        var script = new GDScript { SourceCode = Editor };
        script.Reload().Should().Be(Error.Ok);
        var editor = new RefCounted();
        editor.SetScript(script);
        return editor;
    }

    [Fact]
    public void ATriggerAppendedFromGdscriptThroughTheGetter_TakesEffectAtTheNextTick()
    {
        var editor = ScriptEditor();
        var jump = Make.Action("jump");
        var binding = Make.Bind(jump, Key.K);
        using var rig = new Rig().Add(Make.Context("C", binding));
        rig.Tick();
        editor.Call("append", binding, new PressedTrigger());
        rig.Press(Key.K).Tick();
        rig.Player.IsTriggered(jump).Should().BeTrue();
        rig.Tick();
        rig.Player.IsTriggered(jump).Should().BeFalse("Pressed fires once");
    }

    [Fact]
    public void ATriggerReplacedFromGdscriptThroughTheGetter_TakesEffectAtTheNextTick()
    {
        var editor = ScriptEditor();
        var jump = Make.Action("jump");
        var binding = ActionBinding.Create(jump, InputSource.ForKey(Key.K), new DownTrigger());
        using var rig = new Rig().Add(Make.Context("C", binding));
        rig.Press(Key.K).Tick().Tick();
        rig.Player.IsTriggered(jump).Should().BeTrue("Down fires while K is held");
        editor.Call("replace_first", binding, new PressedTrigger());   // same count, another trigger
        rig.Tick().Tick();
        rig.Player.IsTriggered(jump).Should().BeFalse("the Pressed trigger the script put in place of Down fires only at a press");
    }

    [Fact]
    public void AListAScriptKeptBeforeTheCompile_EditedLater_TakesEffectAtTheNextTick()
    {
        var editor = ScriptEditor();
        var jump = Make.Action("jump");
        var binding = Make.Bind(jump, Key.K);
        var kept = editor.Call("keep", binding).AsGodotArray();
        using var rig = new Rig().Add(Make.Context("C", binding));
        rig.Tick();
        kept.Add(new PressedTrigger());
        rig.Press(Key.K).Tick();
        rig.Tick();
        rig.Player.IsTriggered(jump).Should().BeFalse("Pressed fires once");
    }

    // The inspector reads and sets properties by name (Object.Get/Set), not through C#.
    [Fact]
    public void EditsByPropertyName_TakeEffectAtTheNextTick()
    {
        var jump = Make.Action("jump");
        var binding = Make.Bind(jump, Key.K);
        using var rig = new Rig().Add(Make.Context("C", binding));
        rig.Press(Key.K).Tick();
        rig.Player.IsTriggered(jump).Should().BeTrue();

        var given = new Array<InputTrigger> { new PressedTrigger() };
        binding.Set(ActionBinding.PropertyName.Triggers, given);
        rig.Tick().Tick();
        rig.Player.IsTriggered(jump).Should().BeFalse("the Pressed list set by name applies: it fired at the press only");

        given[0] = new DownTrigger();   // through the list handed in by name
        rig.Tick();
        rig.Player.IsTriggered(jump).Should().BeTrue("Down fires while K is held");

        var read = binding.Get(ActionBinding.PropertyName.Triggers).AsGodotArray();
        read[0] = new PressedTrigger();   // through the list read by name
        rig.Tick().Tick();
        rig.Player.IsTriggered(jump).Should().BeFalse();
    }

    // Godot's loader reads each list property and then sets the loaded list: every list of a loaded binding is handed in.
    [Fact]
    public void ABindingLoadedFromAFile_IsEditedLiveLikeAnyOther_AndUneditedListsCompileOnce()
    {
        var (_, built) = ScaleThenClamp();
        string folder = $"user://gei-alias-{System.Environment.ProcessId}";
        DirAccess.MakeDirRecursiveAbsolute(folder);
        string path = $"{folder}/c.tres";
        ResourceSaver.Save(Make.Context("C", built), path).Should().Be(Error.Ok);
        var loaded = ResourceLoader.Load<EnhancedInputMappingContext>(path, null, ResourceLoader.CacheMode.Ignore);
        DirAccess.RemoveAbsolute(path);
        var binding = loaded.BindingList.Items[0];
        var steer = binding.Action;   // the file's own copy of the action
        binding.ModifiersShared.Should().BeTrue("the loader set the list");

        using var rig = new Rig().Add(loaded);
        rig.Press(Key.D).Tick();
        rig.Player.GetValue(steer).AsFloat().Should().Be(1f);
        int compiles = rig.Player.PlanCompileCount;
        rig.Tick(3);
        rig.Player.PlanCompileCount.Should().Be(compiles, "nothing was edited");

        binding.ModifierList.RemoveAt(1);   // as an alias the loader kept would: no setter, no notice
        rig.Tick();
        rig.Player.GetValue(steer).AsFloat().Should().Be(2f, "the clamp is gone");
    }
}
