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
        foreach (var type in BindingEditing.ModifierTypes.Where(t => t.Assembly == typeof(InputModifier).Assembly))
        {
            StackEntryInfo.ModifierCategories.Should().Contain(StackEntryInfo.CategoryOf(type));
            StackEntryInfo.CategoryOf(type).Should().NotBe(StackEntryInfo.OwnCategory, $"{type.Name} is the plugin's own");
            StackEntryInfo.SummaryOf(type).Should().NotBeNullOrWhiteSpace(type.Name);
        }
        foreach (var type in BindingEditing.TriggerTypes.Where(t => t.Assembly == typeof(InputTrigger).Assembly))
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
        StackEntryInfo.Matches(typeof(AdaptiveDeadzoneModifier), "stick drift").Should().BeTrue("its line says what it is for");
        StackEntryInfo.Matches(typeof(MultiTapTrigger), "double tap").Should().BeTrue();
        StackEntryInfo.Matches(typeof(HoldTrigger), "timing").Should().BeTrue("its category");
        StackEntryInfo.Matches(typeof(HoldTrigger), "deadzone").Should().BeFalse();
        StackEntryInfo.Matches(typeof(HoldTrigger), "  ").Should().BeTrue();
    }
}
