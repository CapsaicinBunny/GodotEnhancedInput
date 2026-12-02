using System;
using System.Collections.Generic;
using Godot;
using Godot.Collections;

namespace GodotEnhancedInput;

/// <summary>
/// A macro: a graph of steps a player performs in order — presses, chords, stick motions, waits, conditions — with
/// markers on the way that raise events, fire actions or play haptics. It starts at its <see cref="StartNode"/>; after
/// each node come the nodes it links to, and when several follow one, the first to be done wins (alternatives). Reaching
/// an <see cref="EndNode"/> completes it. A <see cref="SequenceTrigger"/> on a mapping (usually one with no input) fires
/// its action then. Each player's progress is its own; the resource is shared.
/// </summary>
[Tool]
[Icon("res://addons/godot_enhanced_input/Icons/InputTrigger.svg")]
public partial class InputSequence : Resource
{
    private const double Epsilon = 1e-6;

    private Array<SequenceNode> _nodes = new();
    private Array<SequenceLink> _links = new();

    /// <summary>The steps. After changing nodes' ids in place, call <see cref="Invalidate"/>.</summary>
    [Export]
    public Array<SequenceNode> Nodes
    {
        get => _nodes;
        set { _nodes = value ?? new(); _indexed = false; }
    }

    /// <summary>What follows what. After changing links in place, call <see cref="Invalidate"/>.</summary>
    [Export]
    public Array<SequenceLink> Links
    {
        get => _links;
        set { _links = value ?? new(); _indexed = false; }
    }

    private Array<SequenceLink> _valueLinks = new();

    /// <summary>
    /// Value wires: from a <see cref="ModifierNode"/> to the step whose value it changes, or to another modifier node
    /// (which runs after it). After changing them in place, call <see cref="Invalidate"/>.
    /// </summary>
    [Export]
    public Array<SequenceLink> ValueLinks
    {
        get => _valueLinks;
        set { _valueLinks = value ?? new(); _indexed = false; }
    }

    /// <summary>While this holds, the sequence starts over (empty: never).</summary>
    [Help("While this holds, the sequence starts over: hit, knocked down, a menu open…")]
    [Export] public InputCondition CancelWhen { get; set; }

    /// <summary>Called after each step a player takes in this sequence (the editor's test view listens).</summary>
    public event Action<InputPlayer, SequenceRun> Stepped;

    // The graph, indexed: rebuilt when its shape (ids and links) changes.
    private readonly System.Collections.Generic.Dictionary<int, int> _indexById = new();
    private readonly List<List<int>> _next = new();
    private SequenceNode[] _nodeList = System.Array.Empty<SequenceNode>();
    private ModifierNode[][] _chains = System.Array.Empty<ModifierNode[]>();
    private int _start = -1, _nodeCount, _linkCount, _valueLinkCount, _shapeVersion;
    private bool _indexed;

    /// <summary>A sequence: start, the steps in order, end.</summary>
    public static InputSequence Chain(params SequenceNode[] steps)
    {
        var sequence = new InputSequence();
        var start = sequence.Add(new StartNode());
        int previous = start.Id;
        foreach (var step in steps)
        {
            sequence.Add(step);
            sequence.Link(previous, step.Id);
            previous = step.Id;
        }
        var end = sequence.Add(new EndNode());
        sequence.Link(previous, end.Id);
        sequence.LayOut();
        return sequence;
    }

    /// <summary>Adds a node with a new id and returns it.</summary>
    public T Add<T>(T node) where T : SequenceNode
    {
        node.Id = NextId();
        Nodes.Add(node);
        _indexed = false;
        return node;
    }

    /// <summary>Links two nodes by id (once).</summary>
    public void Link(int from, int to)
    {
        foreach (var link in Links)
            if (link != null && link.From == from && link.To == to) return;
        Links.Add(SequenceLink.Create(from, to));
        _indexed = false;
    }

    /// <summary>Wires a modifier node into a step's value, or into another modifier node (once; one wire into each).</summary>
    public void LinkValue(int modifier, int to)
    {
        for (int i = ValueLinks.Count - 1; i >= 0; i--)
            if (ValueLinks[i] != null && ValueLinks[i].To == to) ValueLinks.RemoveAt(i);
        ValueLinks.Add(SequenceLink.Create(modifier, to));
        _indexed = false;
    }

    /// <summary>The modifier nodes wired into a node's value, in the order they run (the furthest first).</summary>
    public List<ModifierNode> ModifiersOf(int id)
    {
        var chain = new List<ModifierNode>();
        var seen = new HashSet<int> { id };
        int at = id;
        while (true)
        {
            SequenceLink into = null;
            foreach (var link in ValueLinks)
                if (link != null && link.To == at) { into = link; break; }
            if (into == null || !seen.Add(into.From) || Find(into.From) is not ModifierNode modifier) break;
            chain.Insert(0, modifier);
            at = modifier.Id;
        }
        return chain;
    }

    /// <summary>An id no node has.</summary>
    public int NextId()
    {
        int max = 0;
        foreach (var node in Nodes)
            if (node != null && node.Id > max) max = node.Id;
        return max + 1;
    }

    /// <summary>The node with an id, or null.</summary>
    public SequenceNode Find(int id)
    {
        foreach (var node in Nodes)
            if (node != null && node.Id == id) return node;
        return null;
    }

    /// <summary>The start node, or null.</summary>
    public StartNode Start
    {
        get
        {
            foreach (var node in Nodes)
                if (node is StartNode start) return start;
            return null;
        }
    }

    /// <summary>The ids of the nodes that follow a node.</summary>
    public List<int> NextIds(int id)
    {
        var ids = new List<int>();
        foreach (var link in Links)
            if (link != null && link.From == id) ids.Add(link.To);
        return ids;
    }

    /// <summary>Places the nodes left to right by their distance from the start (for sequences made in code).</summary>
    public void LayOut()
    {
        var depth = new System.Collections.Generic.Dictionary<int, int>();
        var queue = new Queue<int>();
        if (Start is { } start) { depth[start.Id] = 0; queue.Enqueue(start.Id); }
        while (queue.Count > 0)
        {
            int id = queue.Dequeue();
            foreach (int next in NextIds(id))
                if (!depth.ContainsKey(next)) { depth[next] = depth[id] + 1; queue.Enqueue(next); }
        }
        var rows = new System.Collections.Generic.Dictionary<int, int>();
        foreach (var node in Nodes)
        {
            if (node == null || !node.IsStep) continue;
            int column = depth.TryGetValue(node.Id, out int d) ? d : 0;
            rows.TryGetValue(column, out int row);
            rows[column] = row + 1;
            node.GraphPosition = new Vector2(column * 240, row * 140);
        }
        // Modifier nodes: below and to the left of the step they feed, in their order.
        foreach (var node in Nodes)
        {
            if (node == null || !node.TakesValue) continue;
            var chain = ModifiersOf(node.Id);
            for (int i = 0; i < chain.Count; i++)
                chain[i].GraphPosition = node.GraphPosition + new Vector2(-200 * (chain.Count - i), 110);
        }
    }

    /// <summary>Forgets the indexed graph (after editing nodes or links in place).</summary>
    public void Invalidate() => _indexed = false;

    // Checked each step without allocating: nodes or links added, removed or replaced (in place: Invalidate).
    private void EnsureIndexed()
    {
        if (_indexed && _nodes.Count == _nodeCount && _links.Count == _linkCount && _valueLinks.Count == _valueLinkCount) return;
        _indexed = true;
        _nodeCount = _nodes.Count;
        _linkCount = _links.Count;
        _valueLinkCount = _valueLinks.Count;
        _shapeVersion++;
        _indexById.Clear();
        _start = -1;
        _nodeList = new SequenceNode[_nodeCount];
        for (int i = 0; i < _nodeCount; i++)
        {
            var node = _nodeList[i] = _nodes[i];
            if (node == null) continue;
            _indexById.TryAdd(node.Id, i);
            if (_start < 0 && node is StartNode) _start = i;
        }
        while (_next.Count < _nodeCount) _next.Add(new List<int>());
        for (int i = 0; i < _next.Count; i++) _next[i].Clear();
        for (int l = 0; l < _linkCount; l++)
        {
            var link = _links[l];
            if (link == null || !_indexById.TryGetValue(link.From, out int from) || !_indexById.TryGetValue(link.To, out int to)) continue;
            if (!_next[from].Contains(to)) _next[from].Add(to);
        }
        _chains = new ModifierNode[_nodeCount][];
        for (int i = 0; i < _nodeCount; i++)
            _chains[i] = _nodeList[i] is { TakesValue: true } step ? ModifiersOf(step.Id).ToArray() : System.Array.Empty<ModifierNode>();
    }

    /// <summary>True when a node of the sequence reads other actions (or raw inputs, which every sequence does).</summary>
    public bool ReadsOtherActions
    {
        get
        {
            if (CancelWhen != null && CancelWhen.ReadsOtherActions) return true;
            foreach (var node in Nodes)
                if (node != null && node.ReadsOtherActions) return true;
            return false;
        }
    }

    /// <summary>The actions the sequence reads.</summary>
    public void CollectActions(List<EnhancedInputAction> into)
    {
        CancelWhen?.CollectActions(into);
        foreach (var node in Nodes) node?.CollectActions(into);
    }

    /// <summary>
    /// One step of a player's run: the nodes waited for are updated, the first one done moves the run on (passing
    /// markers, which are queued on the player), and reaching the end completes it. Returns Triggered on the step it
    /// completes, Ongoing while partway, Idle before the first input.
    /// </summary>
    public TriggerPhase Step(SequenceRun run, in SequenceContext context)
    {
        EnsureIndexed();
        var phase = StepCore(run, context);
        Stepped?.Invoke(context.Player, run);
        return phase;
    }

    private TriggerPhase StepCore(SequenceRun run, in SequenceContext context)
    {
        if (_start < 0 || context.Player == null) return TriggerPhase.Idle;
        if (run.ShapeVersion != _shapeVersion)
        {
            // A new run: what is down now was pressed in this very step (nothing came before), so it counts as fresh.
            run.ShapeVersion = _shapeVersion;
            Restart(run, context);
            foreach (int index in run.Frontier) run.Nodes[index].Fresh();
        }
        var conditions = new ConditionContext(context.Player, context.Action, context.Delta);
        // Cancel When ends a run under way, and keeps one from starting while it holds (the steps still watch their
        // inputs, so a press made meanwhile is not taken as fresh later).
        bool canceled = CancelWhen != null && CancelWhen.Evaluate(conditions);
        if (canceled && run.Started)
        {
            Break(run, SequenceBreak.Canceled, -1, context);
            return TriggerPhase.Idle;
        }

        int done = -1, timedOut = -1;
        for (int i = 0; i < run.Frontier.Count; i++)
        {
            int index = run.Frontier[i];
            var node = _nodeList[index];
            var progress = run.NodeAt(index, node.Parts);
            progress.Elapsed += context.Delta;
            if (run.Started && node.HasWindow && node.MaxSeconds > 0f && progress.Elapsed > node.MaxSeconds + Epsilon)
            {
                timedOut = node.Id;
                run.Frontier.RemoveAt(i--);
                continue;
            }
            bool allowed = node.Only == null || node.Only.Evaluate(conditions);
            var result = node.Update(context, progress);   // always updated, so a press is fresh when the guard opens
            bool inWindow = !run.Started || !node.HasWindow || progress.Elapsed + Epsilon >= node.MinSeconds;
            if (result == NodeResult.Done && allowed && inWindow && done < 0) done = index;
        }

        if (done >= 0 && !canceled)
        {
            run.Started = true;
            // The markers waiting for this step (it won its alternatives) run first, then the step's moment.
            var markers = run.Nodes[done].Markers;
            for (int m = 0; m < markers.Count; m++)
                if (_nodeList[markers[m]] is EventNode marker) context.Player.QueueSequenceMarker(context.Action, marker);
            markers.Clear();
            context.Player.QueueActionMoment(context.Action, ActionEventMoment.MacroStep, step: _nodeList[done].Id);
            if (Advance(run, done, context, fire: true))
            {
                run.Completions++;
                context.Player.QueueActionMoment(context.Action, ActionEventMoment.MacroDone);
                run.LastBreak = SequenceBreak.None;
                Restart(run, context);
                return TriggerPhase.Triggered;
            }
            return TriggerPhase.Ongoing;
        }
        if (run.Frontier.Count == 0 && run.Started)
        {
            Break(run, SequenceBreak.TimedOut, timedOut, context);
            return TriggerPhase.Idle;
        }
        return run.Started ? TriggerPhase.Ongoing : TriggerPhase.Idle;
    }

    private void Break(SequenceRun run, SequenceBreak why, int node, in SequenceContext context)
    {
        context.Player.QueueActionMoment(context.Action, ActionEventMoment.MacroFailed, why, node);
        run.LastBreak = why;
        run.LastBreakNode = node;
        Restart(run, context);
    }

    private void Restart(SequenceRun run, in SequenceContext context)
    {
        run.Started = false;
        Advance(run, _start, context, fire: false);
    }

    // Moves the run past a node: the nodes after it are waited for, and the end passes at once. Markers on the way run
    // when the way they are on is taken: at once when every node now waited for (and every end) lies after them; when
    // they sit on one alternative, only once a node after them is done first (they wait in that node's Markers). With
    // fire off (a new run), every marker waits: a marker right after the start runs when the first step is done.
    private bool Advance(SequenceRun run, int from, in SequenceContext context, bool fire)
    {
        run.Frontier.Clear();
        run.FrontierEntry.Clear();
        run.EndEntries.Clear();
        bool ended = false;
        // Instant nodes are walked through; a node count bounds the walk, so a loop of markers cannot hang.
        int budget = _nodeList.Length * 2 + 4;
        var pending = run.Pending;
        var parents = run.PendingParent;
        pending.Clear();
        parents.Clear();
        pending.Add(from);
        parents.Add(-1);
        for (int p = 0; p < pending.Count && budget-- > 0; p++)
        {
            var next = _next[pending[p]];
            for (int n = 0; n < next.Count; n++)
            {
                int index = next[n];
                var node = _nodeList[index];
                if (node == null || !node.IsStep) continue;
                if (node is EndNode) { if (fire) { ended = true; run.EndEntries.Add(p); } continue; }
                if (node.IsInstant)
                {
                    if (!pending.Contains(index)) { pending.Add(index); parents.Add(p); }
                    continue;
                }
                if (run.Frontier.Contains(index)) continue;
                var progress = run.NodeAt(index, node.Parts);
                progress.Reset(node.Parts);
                progress.Chain = _chains[index];
                if (progress.Memories.Length < progress.Chain.Length)
                {
                    System.Array.Resize(ref progress.Memories, progress.Chain.Length);
                    for (int m = 0; m < progress.Memories.Length; m++) progress.Memories[m] ??= new ModifierMemory();
                }
                for (int m = 0; m < progress.Chain.Length; m++) progress.Memories[m].Reset();
                node.Enter(context, progress);
                run.Frontier.Add(index);
                run.FrontierEntry.Add(p);
            }
        }

        // The markers walked through, in the order they were reached.
        for (int q = 1; q < pending.Count; q++)
        {
            if (_nodeList[pending[q]] is not EventNode) continue;
            if (ended)
            {
                // The end is reached now: the way to it is taken; markers on other ways never run.
                if (Covers(parents, q, run.EndEntries)) context.Player.QueueSequenceMarker(context.Action, (EventNode)_nodeList[pending[q]]);
                continue;
            }
            int covered = 0;
            for (int f = 0; f < run.FrontierEntry.Count; f++)
                if (IsAncestor(parents, q, run.FrontierEntry[f])) covered++;
            if (fire && covered == run.FrontierEntry.Count)
            {
                context.Player.QueueSequenceMarker(context.Action, (EventNode)_nodeList[pending[q]]);
                continue;
            }
            for (int f = 0; f < run.Frontier.Count; f++)
                if (IsAncestor(parents, q, run.FrontierEntry[f])) run.Nodes[run.Frontier[f]].Markers.Add(pending[q]);
        }
        return ended;
    }

    // Whether walk entry `ancestor` is on the way to walk entry `entry` (or is it).
    private static bool IsAncestor(List<int> parents, int ancestor, int entry)
    {
        for (int e = entry; e >= 0; e = parents[e])
            if (e == ancestor) return true;
        return false;
    }

    private static bool Covers(List<int> parents, int ancestor, List<int> entries)
    {
        for (int i = 0; i < entries.Count; i++)
            if (IsAncestor(parents, ancestor, entries[i])) return true;
        return false;
    }
}
