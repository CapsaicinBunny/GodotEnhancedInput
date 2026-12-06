using FluentAssertions;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// The shared walk behind every "does this resource hold itself" check (conditions, branch chains, composite parts,
/// nested sequences): the way to the first repeat, found depth first in the children's order and by identity; shared
/// nodes are not cycles and are walked once; "would this make a cycle" is reachability.
/// </summary>
public class ResourceGraphTests
{
    // A node whose equality is by name, so a test can tell an identity check from a value one.
    private sealed class Node
    {
        public Node(string name) => Name = name;
        public string Name { get; }
        public List<Node> Children { get; } = new();
        public Node Holds(params Node[] children)
        {
            Children.AddRange(children);
            return this;
        }
        public override bool Equals(object obj) => obj is Node other && other.Name == Name;
        public override int GetHashCode() => Name.GetHashCode();
        public override string ToString() => Name;
    }

    private static IEnumerable<Node> ChildrenOf(Node node) => node.Children;

    private static string Text(List<Node> path) => path == null ? null : string.Join(" ", path);

    [Fact]
    public void FindCycle_GivesTheWayFromTheRootToTheRepeat()
    {
        var root = new Node("R");
        var a = new Node("A");
        var b = new Node("B");
        root.Holds(a);
        a.Holds(b);
        b.Holds(a);

        var path = ResourceGraph.FindCycle(root, ChildrenOf);
        Text(path).Should().Be("R A B A");
        path[1].Should().BeSameAs(path[^1]);
        Text(ResourceGraph.FindCycle(new Node("S").Holds(), ChildrenOf)).Should().BeNull();
    }

    [Fact]
    public void FindCycle_SelfHoldingNode_IsACycleOfOne()
    {
        var root = new Node("R");
        root.Holds(root);
        Text(ResourceGraph.FindCycle(root, ChildrenOf)).Should().Be("R R");
    }

    [Fact]
    public void FindCycle_FollowsTheChildrensOrder()
    {
        var a = new Node("A");
        var b = new Node("B");
        a.Holds(a);
        b.Holds(b);
        Text(ResourceGraph.FindCycle(new Node("R").Holds(a, b), ChildrenOf)).Should().Be("R A A");
        Text(ResourceGraph.FindCycle(new Node("R").Holds(b, a), ChildrenOf)).Should().Be("R B B");
    }

    [Fact]
    public void FindCycle_SharedNode_IsNotACycle_AndIsWalkedOnce()
    {
        var shared = new Node("S");
        var root = new Node("R").Holds(new Node("A").Holds(shared), new Node("B").Holds(shared));
        int walked = 0;

        ResourceGraph.FindCycle(root, n =>
        {
            walked++;
            return n.Children;
        }).Should().BeNull();
        walked.Should().Be(4, "R, A, S and B; S is not walked again through B");
    }

    [Fact]
    public void FindCycle_ComparesByIdentity_NotByValue()
    {
        // Two different nodes that are equal by value: holding one in the other is not a cycle.
        var outer = new Node("X");
        var inner = new Node("X");
        outer.Holds(inner);
        ResourceGraph.FindCycle(outer, ChildrenOf).Should().BeNull();
        ResourceGraph.Reaches(outer, new Node("X"), ChildrenOf).Should().BeFalse();
        ResourceGraph.Reaches(outer, inner, ChildrenOf).Should().BeTrue();
    }

    [Fact]
    public void FindCycle_SkipsNullsAndANullRoot()
    {
        var root = new Node("R").Holds(null, new Node("A"));
        ResourceGraph.FindCycle(root, ChildrenOf).Should().BeNull();
        ResourceGraph.FindCycle(root, _ => null).Should().BeNull();
        ResourceGraph.FindCycle<Node>(null, ChildrenOf).Should().BeNull();
    }

    [Fact]
    public void WouldCycle_IsTrueWhenTheChildIsOrHoldsTheParent()
    {
        var inner = new Node("I");
        var outer = new Node("O").Holds(inner);
        var loop = new Node("L");
        loop.Holds(loop);

        ResourceGraph.WouldCycle(inner, outer, ChildrenOf).Should().BeTrue("outer already holds inner");
        ResourceGraph.WouldCycle(outer, outer, ChildrenOf).Should().BeTrue("nothing holds itself");
        ResourceGraph.WouldCycle(outer, new Node("P").Holds(inner), ChildrenOf).Should().BeFalse("sharing inner is fine");
        ResourceGraph.WouldCycle(outer, loop, ChildrenOf).Should().BeFalse("a cycle elsewhere ends the walk without the parent");
        ResourceGraph.WouldCycle(null, outer, ChildrenOf).Should().BeFalse();
        ResourceGraph.WouldCycle(outer, null, ChildrenOf).Should().BeFalse();
    }
}
