using System.Linq;
using FluentAssertions;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>EDT-2: the categories and lines the dock's Add modifier and Add trigger lists show and search.</summary>
[Collection("Godot")]
public class StackEntryInfoTests
{
    [Fact]
    public void EveryBuiltInModifierAndTrigger_HasACategoryAndALine()
    {
        var modifiers = BindingEditing.ModifierTypes.Where(BuiltInTypes.Contains).ToList();
        var triggers = BindingEditing.TriggerTypes.Where(BuiltInTypes.Contains).ToList();
        modifiers.Should().HaveCountGreaterThan(10).And.Contain(typeof(DeadzoneModifier));
        triggers.Should().HaveCountGreaterThan(5).And.Contain(typeof(HoldTrigger));
        foreach (var type in modifiers)
        {
            StackEntryInfo.ModifierCategories.Should().Contain(StackEntryInfo.CategoryOf(type));
            StackEntryInfo.CategoryOf(type).Should().NotBe(StackEntryInfo.OwnCategory, $"{type.Name} is the plugin's own");
            StackEntryInfo.SummaryOf(type).Should().NotBeNullOrWhiteSpace(type.Name);
        }
        foreach (var type in triggers)
        {
            StackEntryInfo.TriggerCategories.Should().Contain(StackEntryInfo.CategoryOf(type));
            StackEntryInfo.CategoryOf(type).Should().NotBe(StackEntryInfo.OwnCategory, $"{type.Name} is the plugin's own");
            StackEntryInfo.SummaryOf(type).Should().NotBeNullOrWhiteSpace(type.Name);
        }
        StackEntryInfo.CategoryOf(typeof(string)).Should().Be(StackEntryInfo.OwnCategory);
        StackEntryInfo.SummaryOf(typeof(string)).Should().BeEmpty();
    }

    [Fact]
    public void Search_FindsByNameByWhatItDoesAndByCategory()
    {
        StackEntryInfo.Matches(typeof(DeadzoneModifier), "dead").Should().BeTrue();
        StackEntryInfo.Matches(typeof(DeadzoneModifier), "stick drift").Should().BeTrue("its line says what it is for");
        StackEntryInfo.Matches(typeof(TapTrigger), "double tap").Should().BeTrue();
        StackEntryInfo.Matches(typeof(HoldTrigger), "timing").Should().BeTrue("its category");
        StackEntryInfo.Matches(typeof(HoldTrigger), "deadzone").Should().BeFalse();
        StackEntryInfo.Matches(typeof(HoldTrigger), "  ").Should().BeTrue();
    }
}
