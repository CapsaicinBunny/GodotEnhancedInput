using System.Collections.Generic;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Diagnostics;

/// <summary>
/// The shared helpers behind the screens' styling passes and search lists: the walk that styles a screen
/// (<see cref="DiagnosticsUi.StyleTree"/>), clearing controls built by an older layout
/// (<see cref="DiagnosticsUi.ClearStaleLayout"/>), and which rows of a search list can be picked (<see cref="TreeChoices"/>).
/// </summary>
[Collection("Godot")]
public class UiHelperTests
{
    [Fact]
    public void StyleTree_StylesTheRootAndEveryControlUnderIt_ParentsFirst_InOrder()
    {
        var root = new VBoxContainer { Name = "Root" };
        var a = new Label { Name = "A" };
        var holder = new Node { Name = "Holder" };   // not a control: not styled, but what is under it is
        var b = new Label { Name = "B" };
        var c = new Button { Name = "C" };
        var hidden = new Label { Name = "Internal" };
        root.AddChild(a);
        a.AddChild(c);
        root.AddChild(holder);
        holder.AddChild(b);
        root.AddChild(hidden, false, Node.InternalMode.Back);
        try
        {
            var styled = new List<string>();
            DiagnosticsUi.StyleTree(root, control => styled.Add(control.Name));
            styled.Should().Equal("Root", "A", "C", "B");
        }
        finally { root.Free(); }
    }

    [Fact]
    public void ClearStaleLayout_LeavesACurrentOrEmptyScreen_AndTakesOutWhatAnOlderLayoutBuilt()
    {
        var screen = new VBoxContainer();
        var one = new Label();
        var two = new Label();
        try
        {
            DiagnosticsUi.ClearStaleLayout(screen, 1, 2).Should().BeFalse("nothing is built yet");

            screen.AddChild(one);
            screen.AddChild(two);
            DiagnosticsUi.ClearStaleLayout(screen, 2, 2).Should().BeFalse("the layout is current");
            screen.GetChildCount().Should().Be(2);

            DiagnosticsUi.ClearStaleLayout(screen, 1, 2).Should().BeTrue();
            screen.GetChildCount().Should().Be(0);
            one.IsQueuedForDeletion().Should().BeTrue();
            two.IsQueuedForDeletion().Should().BeTrue();
        }
        finally
        {
            // No frames run here, so what was queued is freed by hand.
            one.Free();
            two.Free();
            screen.Free();
        }
    }

    [Fact]
    public void TreeChoices_FindTheFirstChoiceDepthFirst_AndPreferTheSelectedOne()
    {
        var tree = new Tree();
        try
        {
            var root = tree.CreateItem();
            var group = tree.CreateItem(root);
            group.SetText(0, "Group");   // a heading: no metadata
            var wrongKind = tree.CreateItem(group);
            wrongKind.SetMetadata(0, 7);   // another list's kind of choice
            var first = tree.CreateItem(group);
            first.SetMetadata(0, "pad:a");
            var second = tree.CreateItem(root);
            second.SetMetadata(0, "pad:b");

            TreeChoices.IsChoice(null, Variant.Type.String).Should().BeFalse();
            TreeChoices.IsChoice(group, Variant.Type.String).Should().BeFalse();
            TreeChoices.IsChoice(wrongKind, Variant.Type.String).Should().BeFalse();
            TreeChoices.IsChoice(wrongKind, Variant.Type.Int).Should().BeTrue();

            TreeChoices.First(root, Variant.Type.String).Should().BeSameAs(first, "the first choice inside the first group comes before a later row");
            TreeChoices.First(root, Variant.Type.Int).Should().BeSameAs(wrongKind);
            TreeChoices.First(second, Variant.Type.String).Should().BeNull("it has no rows under it");
            TreeChoices.First(null, Variant.Type.String).Should().BeNull();

            TreeChoices.SelectedOrFirst(tree, Variant.Type.String).Should().BeSameAs(first, "nothing is selected");
            group.Select(0);
            TreeChoices.SelectedOrFirst(tree, Variant.Type.String).Should().BeSameAs(first, "a heading is selected, not a choice");
            second.Select(0);
            TreeChoices.SelectedOrFirst(tree, Variant.Type.String).Should().BeSameAs(second);
        }
        finally { tree.Free(); }
    }
}
