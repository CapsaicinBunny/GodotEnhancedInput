using System.Collections.Generic;
using System.Linq;
using Godot;
using Godot.Collections;

namespace GodotEnhancedInput;

/// <summary>
/// A sequence read as a list of stages, top to bottom: each stage is the steps that may come next (one step, or
/// alternatives where the first done wins), each linked from every step of the stage before. Most macros have this
/// shape, which a binding's container shows as a vertical stack. Graphs of other shapes (merges, skips, loops) have no
/// stages and are edited as a graph.
/// </summary>
internal static class SequenceStages
{
    /// <summary>The stages of a sequence, or null when it does not have that shape.</summary>
    public static List<List<SequenceNode>> Of(InputSequence sequence)
    {
        var start = sequence?.Start;
        if (start == null) return null;
        var stages = new List<List<SequenceNode>>();
        var seen = new HashSet<int> { start.Id };
        var current = new List<SequenceNode> { start };
        while (true)
        {
            var next = sequence.NextIds(current[0].Id).Select(sequence.Find).Where(n => n is { IsStep: true }).ToList();
            var ids = next.Select(n => n.Id).ToHashSet();
            // Every step of a stage leads to the same steps.
            foreach (var node in current)
                if (!sequence.NextIds(node.Id).Where(id => sequence.Find(id) is { IsStep: true }).ToHashSet().SetEquals(ids)) return null;
            if (next.Count == 0) return null;   // a dead end, not an end node
            if (next.Any(n => n is EndNode)) return next.Count == 1 ? AllCovered(sequence, seen) ? stages : null : null;
            if (next.Any(n => n is StartNode || !seen.Add(n.Id))) return null;
            stages.Add(next);
            current = next;
        }
    }

    // Every step of the sequence is in a stage (or is the start or the end).
    private static bool AllCovered(InputSequence sequence, HashSet<int> seen)
        => sequence.Nodes.All(n => n == null || !n.IsStep || n is StartNode or EndNode || seen.Contains(n.Id));

    /// <summary>
    /// The nodes and links of a sequence made of these stages: its start, the stages, its end, and its modifier nodes and
    /// value wires as they were. Steps without an id get one; steps are placed in the graph by stage.
    /// </summary>
    public static (Array<SequenceNode> Nodes, Array<SequenceLink> Links) Write(InputSequence sequence, List<List<SequenceNode>> stages)
    {
        var start = sequence.Start ?? new StartNode();
        var end = sequence.Nodes.OfType<EndNode>().FirstOrDefault() ?? new EndNode();
        var nodes = new Array<SequenceNode> { start };
        int nextId = sequence.Nodes.Where(n => n != null).Select(n => n.Id).DefaultIfEmpty(0).Max() + 1;
        if (start.Id <= 0) start.Id = nextId++;
        foreach (var stage in stages)
            foreach (var node in stage)
            {
                if (node.Id <= 0 || nodes.Any(n => n.Id == node.Id)) node.Id = nextId++;
                nodes.Add(node);
            }
        if (end.Id <= 0 || nodes.Any(n => n.Id == end.Id)) end.Id = nextId++;
        nodes.Add(end);
        foreach (var modifier in sequence.Nodes.OfType<ModifierNode>()) nodes.Add(modifier);

        var links = new Array<SequenceLink>();
        var previous = new List<SequenceNode> { start };
        for (int s = 0; s < stages.Count; s++)
        {
            for (int a = 0; a < stages[s].Count; a++)
            {
                stages[s][a].GraphPosition = new Vector2((s + 1) * 240, a * 140);
                foreach (var from in previous) links.Add(SequenceLink.Create(from.Id, stages[s][a].Id));
            }
            if (stages[s].Count > 0) previous = stages[s];
        }
        foreach (var from in previous) links.Add(SequenceLink.Create(from.Id, end.Id));
        start.GraphPosition = Vector2.Zero;
        end.GraphPosition = new Vector2((stages.Count + 1) * 240, 0);
        return (nodes, links);
    }
}
