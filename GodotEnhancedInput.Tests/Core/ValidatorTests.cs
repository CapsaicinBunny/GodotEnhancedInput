using System.Linq;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>VAL-1: the binding validator used by the editor dock.</summary>
[Collection("Godot")]
public class ValidatorTests
{
    [Fact]
    public void CleanContexts_HaveNoWarnings()
    {
        var jump = Make.Action("jump");
        var move = Make.Action("move", ActionValueKind.Axis2D);
        var context = Make.Context("Game",
            Make.Bind(jump, Key.Space),
            Make.Bind(jump, InputSource.ForJoyButton(JoyButton.A)),
            Make.Bind(move, InputSourcePath.Parse("keys:w/s/a/d")));
        BindingValidator.Validate(new[] { context }).Should().NotContain(i => i.Severity >= IssueSeverity.Warning);
    }

    [Fact]
    public void FindsTheUsualMistakes()
    {
        var jump = Make.Action("jump");
        var fire = Make.Action("fire");
        var other = Make.Action("jump");                       // same name, different resource
        var move = Make.Action("move", ActionValueKind.Axis2D);
        var nameless = Make.Action("");
        var context = Make.Context("Game",
            Make.Bind(jump, Key.Space),
            Make.Bind(fire, Key.Space),                       // one key, two plain actions
            Make.Bind(null, Key.Q),                           // no action
            Make.Bind(other, (InputSource)null),             // no input
            Make.Bind(move, Key.D),                           // 1 axis for a 2D action
            Make.Bind(nameless, Key.N, new ConditionTrigger()),   // chord to nothing
            Make.Bind(jump, Key.J, new ConditionTrigger { Condition = ActionTriggeredCondition.Of(Make.Action("unbound")) }));
        context.Bindings[0].Rebindable("same");
        context.Bindings[1].Rebindable("same");
        context.Bindings[0].Modifiers.Add(null);

        var issues = BindingValidator.Validate(new[] { context });
        string all = string.Join("\n", issues);

        issues.Should().Contain(i => i.Severity == IssueSeverity.Error && i.BindingIndex == 2, all);
        issues.Should().Contain(i => i.Message.Contains("drives both"), all);
        issues.Should().Contain(i => i.Message.Contains("has no input"), all);
        issues.Should().Contain(i => i.Message.Contains("only the first axis"), all);
        issues.Should().Contain(i => i.Severity == IssueSeverity.Error && i.Message.Contains("Condition trigger has no condition"), all);
        issues.Should().Contain(i => i.Message.Contains("not bound in any"), all);
        issues.Should().Contain(i => i.Message.Contains("Rebind id \"same\""), all);
        issues.Should().Contain(i => i.Message.Contains("Empty modifier slot"), all);
        issues.Should().Contain(i => i.Message.Contains("named \"jump\""), all);
        issues.Should().Contain(i => i.Message.Contains("has no name"), all);
    }

    [Fact]
    public void TriggeredOverlaps_AndChordsAcrossContexts_AreFine()
    {
        var modifier = Make.Action("shift");
        var dash = Make.Action("dash");
        var walk = Make.Action("walk");
        var a = Make.Context("A", Make.Bind(modifier, Key.Shift));
        var b = Make.Context("B",
            Make.Bind(walk, Key.W),
            Make.Bind(dash, Key.W, new ConditionTrigger { Condition = ActionTriggeredCondition.Of(modifier) }));
        BindingValidator.Validate(new[] { a, b }).Should().NotContain(i => i.Severity >= IssueSeverity.Warning);
    }

    [Fact]
    public void MarkingOneIssueIntentional_NeverHidesAnotherOfTheSameRule()
    {
        // One binding, two empty slots and two chords to nothing: four issues, four keys.
        var jump = Make.Action("jump");
        var binding = Make.Bind(jump, Key.Space, new ConditionTrigger(), new ConditionTrigger());
        binding.Modifiers.Add(null);
        binding.Triggers.Add(null);
        var context = Make.Context("Game", binding);
        var issues = BindingValidator.Validate(new[] { context }).Where(i => i.Binding == binding).ToList();
        issues.Select(i => i.Key).Should().OnlyHaveUniqueItems();
        issues.Single(i => i.Message == "Empty modifier slot.").Key.Should().Be("empty-slot|jump|key:space|modifier 1");

        var firstChord = issues.First(i => i.Rule == IssueRules.MissingCondition);
        context.IntentionalIssues = new[] { firstChord.Key };
        var again = BindingValidator.Validate(new[] { context }).Where(i => i.Rule == IssueRules.MissingCondition).ToList();
        again.Should().HaveCount(2);
        again.Count(i => i.IsIntentional).Should().Be(1, "only the chord that was marked");
    }

    [Fact]
    public void EveryIssueHasARule_AndAStableKey()
    {
        var jump = Make.Action("jump");
        var fire = Make.Action("fire");
        var context = Make.Context("Game",
            Make.Bind(jump, Key.Space),
            Make.Bind(fire, Key.Space),
            Make.Bind(null, Key.Q),
            Make.Bind(jump, Key.J, new ConditionTrigger()));
        context.Bindings[0].Rebindable("same");
        context.Bindings[1].Rebindable("same");
        var issues = BindingValidator.Validate(new[] { context });
        issues.Should().NotBeEmpty();
        issues.Should().OnlyContain(i => !string.IsNullOrEmpty(i.Rule) && i.RuleTitle != i.Rule, "every check names its rule");
        IssueRules.All.Should().OnlyHaveUniqueItems();

        var shared = issues.Single(i => i.Rule == IssueRules.SharedRebindId);
        shared.RuleTitle.Should().Be("Shared rebind id");
        shared.Key.Should().Be("shared-rebind-id|fire|key:space");

        // Reordering keeps the key: it names the rule, the action and the input, not the index.
        var swapped = Make.Context("Game", Make.Bind(fire, Key.Space), Make.Bind(jump, Key.Space));
        swapped.Bindings[0].Rebindable("same");
        swapped.Bindings[1].Rebindable("same");
        BindingValidator.Validate(new[] { swapped }).Single(i => i.Rule == IssueRules.SharedRebindId).Key.Should().Be("shared-rebind-id|jump|key:space");
    }

    [Fact]
    public void IssuesMarkedIntentional_AreStillFound_AndReportedAsIntentional_AfterSavingAndLoading()
    {
        var jump = Make.Action("jump");
        var fire = Make.Action("fire");
        var context = Make.Context("Game", Make.Bind(jump, Key.Space), Make.Bind(fire, Key.Space));
        var both = BindingValidator.Validate(new[] { context }).Single(i => i.Rule == IssueRules.InputDrivesTwoActions);
        both.IsIntentional.Should().BeFalse();

        context.IntentionalIssues = new[] { both.Key };
        var path = "user://intentional_issues_test.tres";
        ResourceSaver.Save(context, path).Should().Be(Error.Ok);
        var loaded = ResourceLoader.Load<EnhancedInputMappingContext>(path, null, ResourceLoader.CacheMode.Ignore);
        loaded.IntentionalIssues.Should().Equal(new[] { both.Key });
        var again = BindingValidator.Validate(new[] { loaded }).Single(i => i.Rule == IssueRules.InputDrivesTwoActions);
        again.IsIntentional.Should().BeTrue("the mark travels with the context file");
        DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(path));

        // Issues about an action itself are marked on the action.
        var nameless = Make.Action("");
        var issue = BindingValidator.Validate(new[] { Make.Context("C", Make.Bind(nameless, Key.N)) }).Single(i => i.Rule == IssueRules.UnnamedAction);
        nameless.IntentionalIssues = new[] { issue.Key };
        BindingValidator.Validate(new[] { Make.Context("C", Make.Bind(nameless, Key.N)) }).Single(i => i.Rule == IssueRules.UnnamedAction).IsIntentional.Should().BeTrue();
    }
}

