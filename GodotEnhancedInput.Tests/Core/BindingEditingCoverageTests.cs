using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// EDT-1, LAY-3: the editing helpers and binding addresses with missing, empty and malformed input — null bindings and
/// texts, paths that do not parse, names that name nothing, and addresses without a context or an id.
/// </summary>
[Collection("Godot")]
public class BindingEditingCoverageTests
{
    [Fact]
    public void TryParsePath_GivesAnErrorForEmptyAndMalformedPaths()
    {
        foreach (var text in new[] { null, "", "   " })
        {
            BindingEditing.TryParsePath(text, out var error).Should().BeNull();
            error.Should().Be("empty source path");
        }
        BindingEditing.TryParsePath("key:", out var noControl).Should().BeNull();
        noControl.Should().Be("'key:' has no control");
        BindingEditing.TryParsePath("composite(", out var notAPath).Should().BeNull();
        notAPath.Should().Contain("is not a source path");
    }

    [Fact]
    public void KeepSettings_CarriesTheOpposingRules_AndPassesNullsThrough()
    {
        var previous = InputSource.ForKeyAxis1D(Key.D, Key.A);
        previous.Opposing = OpposingInputs.LastWins;
        var parsed = InputSourcePath.Parse("keys:right/left");

        BindingEditing.KeepSettings(parsed, previous).Should().BeSameAs(parsed);
        parsed.Opposing.Should().Be(OpposingInputs.LastWins);
        BindingEditing.KeepSettings(null, previous).Should().BeNull();
        var untouched = InputSourcePath.Parse("keys:right/left");
        BindingEditing.KeepSettings(untouched, null).Should().BeSameAs(untouched);
        untouched.Opposing.Should().Be(new InputSource().Opposing, "nothing to carry");
    }

    [Fact]
    public void NullBindingsAndSources_GiveEmptyAnswers()
    {
        BindingEditing.PathOf(null).Should().Be("none");
        BindingEditing.GroupsText(null).Should().BeEmpty();
        BindingEditing.Summary(null).Should().BeEmpty();
        BindingEditing.IsMacro(null).Should().BeFalse();
        BindingEditing.MacroType(null).Should().Be("Macro");
        BindingEditing.ShortName((Resource)null).Should().Be("(empty)");
        BindingEditing.ParseGroups(null).Should().BeEmpty();
        BindingEditing.ParseGroups(" , ,").Should().BeEmpty();
        BindingEditing.Matches(null, "jump").Should().BeFalse();
        BindingEditing.Matches(null, "  ").Should().BeTrue("an empty search matches everything");
        BindingEditing.Matches(null, null).Should().BeTrue();
    }

    [Fact]
    public void ShortName_StripsOneKnownSuffix_ButNeverTheWholeName()
    {
        BindingEditing.ShortName(typeof(HoldTrigger)).Should().Be("Hold");
        BindingEditing.ShortName(typeof(ActionHeldCondition)).Should().Be("ActionHeld");
        BindingEditing.ShortName(typeof(StartNode)).Should().Be("Start");
        BindingEditing.ShortName(typeof(TriggerGroup)).Should().Be("TriggerGroup", "the suffix must end the name");
        BindingEditing.CreateModifier(null).Should().BeNull();
        BindingEditing.CreateTrigger("").Should().BeNull();
        BindingEditing.Create("hold").Should().BeNull("names are case-sensitive");
    }

    [Fact]
    public void Summary_ListsEmptySlots_AndAnUngroupedUnrebindableBindingHasNoTags()
    {
        var binding = Make.Bind(Make.Action("jump"), Key.Space);
        BindingEditing.Summary(binding).Should().BeEmpty();
        binding.Modifiers.Add(null);
        binding.Triggers.Add(new PressedTrigger());
        BindingEditing.Summary(binding).Should().Be("(empty)  ·  Pressed");
    }

    [Fact]
    public void MacroType_FollowsTheSteps()
    {
        var a = Make.Action("a");
        var b = Make.Action("b");
        var sequence = Make.Bind(Make.Action("combo"), (InputSource)null, Make.Macro(new[] { Make.Step(a), Make.Step(b) }));
        BindingEditing.IsMacro(sequence).Should().BeTrue();
        BindingEditing.MacroType(sequence).Should().Be("Sequence macro");

        var withInput = Make.Bind(Make.Action("combo"), Key.C, Make.Macro(new[] { Make.Step(a), Make.Step(b) }));
        BindingEditing.IsMacro(withInput).Should().BeFalse("a macro has no input of its own");
        BindingEditing.IsMacro(Make.Bind(Make.Action("plain"), (InputSource)null)).Should().BeFalse();

        var group = new TriggerGroup();
        group.Triggers.Add(Make.Macro(new[] { Make.Step(a), Make.Step(b) }));
        var grouped = Make.Bind(Make.Action("combo"), (InputSource)null, group);
        BindingEditing.IsMacro(grouped).Should().BeTrue("a macro inside a trigger group is a macro");
        BindingEditing.MacroType(grouped).Should().Be("Sequence macro");
    }

    [Fact]
    public void ActionsIn_ListsEachActionOnce_SortedByNameIgnoringCase_AndSkipsEmptySlots()
    {
        var beta = Make.Action("beta");
        var alpha = Make.Action("Alpha");
        var context = Make.Context("C", Make.Bind(beta, Key.B), Make.Bind(alpha, Key.A), Make.Bind(beta, Key.N), Make.Bind(null, Key.Q));
        context.Bindings.Add(null);

        BindingEditing.ActionsIn(new[] { context, Make.Context("D", Make.Bind(alpha, Key.Z)) }).Should().Equal(alpha, beta);
        BindingEditing.ActionsIn(Array.Empty<EnhancedInputMappingContext>()).Should().BeEmpty();
        BindingEditing.ActionsIn(null).Should().BeEmpty("no contexts list no actions");
    }

    [Fact]
    public void ABindingAddress_NeedsAContextAndAnId()
    {
        var context = Make.Context("C");
        FluentActions.Invoking(() => new BindingAddress(null, "id")).Should().Throw<ArgumentNullException>().WithParameterName("context");
        FluentActions.Invoking(() => new BindingAddress(context, null)).Should().Throw<ArgumentException>().WithParameterName("bindingId");
        FluentActions.Invoking(() => new BindingAddress(context, "")).Should().Throw<ArgumentException>().WithParameterName("bindingId");
        FluentActions.Invoking(() => BindingAddress.Of(context, null)).Should().Throw<ArgumentNullException>().WithParameterName("binding");
        FluentActions.Invoking(() => BindingAddress.Of(context, Make.Bind(Make.Action("a"), Key.A)))
            .Should().Throw<ArgumentException>("a binding without an id or rebind id has no address");
    }

    [Fact]
    public void BindingAddresses_CompareByContextIdentityAndId()
    {
        var context = Make.Context("C");
        var twin = Make.Context("C");
        var binding = Make.Bind(Make.Action("a"), Key.A).Rebindable("slot");

        var address = BindingAddress.Of(context, binding);
        address.BindingId.Should().Be("slot", "a binding without an id of its own is addressed by its rebind id");
        address.IsValid.Should().BeTrue();
        address.Should().Be(new BindingAddress(context, "slot"));
        (address == new BindingAddress(context, "slot")).Should().BeTrue();
        address.GetHashCode().Should().Be(new BindingAddress(context, "slot").GetHashCode());
        (address != new BindingAddress(twin, "slot")).Should().BeTrue("a context of the same name is another context");
        address.Should().NotBe(new BindingAddress(context, "Slot"));
        address.Equals((object)"slot").Should().BeFalse();
        address.ToString().Should().Be($"{context.Id}/slot");

        binding.Id = "own";
        BindingAddress.Of(context, binding).BindingId.Should().Be("own", "an id of its own wins over the rebind id");

        var none = default(BindingAddress);
        none.IsValid.Should().BeFalse();
        none.ToString().Should().Be("(no binding)");
        none.Should().Be(default(BindingAddress));
        none.Should().NotBe(address);
    }
}
