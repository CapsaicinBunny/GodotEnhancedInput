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

    /// <summary>
    /// Places the nodes so none overlaps: the steps in columns, left to right by their distance from the start (steps
    /// nothing leads to in a column after the rest), each column as wide as its widest node; under them, the modifier
    /// nodes, each chain in a row ending under the step it feeds, chains that would touch in rows of their own.
    /// <paramref name="sizeOf"/> gives each node's size (an editor passes the drawn sizes; null: an estimate).
    /// </summary>
    public void LayOut(Func<SequenceNode, Vector2> sizeOf = null, float gapX = 80f, float gapY = 40f)
    {
        Vector2 Size(SequenceNode node)
        {
            var size = sizeOf?.Invoke(node) ?? Vector2.Zero;
            return new Vector2(size.X > 0 ? size.X : 220f, size.Y > 0 ? size.Y : 90f);
        }

        // Columns: the shortest distance from the start.
        var depth = new System.Collections.Generic.Dictionary<int, int>();
        var queue = new Queue<int>();
        if (Start is { } start) { depth[start.Id] = 0; queue.Enqueue(start.Id); }
        while (queue.Count > 0)
        {
            int id = queue.Dequeue();
            foreach (int next in NextIds(id))
                if (!depth.ContainsKey(next) && Find(next) is { IsStep: true }) { depth[next] = depth[id] + 1; queue.Enqueue(next); }
        }
        int unreached = 0;
        foreach (int d in depth.Values) unreached = Math.Max(unreached, d + 1);
        var columns = new SortedDictionary<int, List<SequenceNode>>();
        foreach (var node in Nodes)
        {
            if (node == null || !node.IsStep) continue;
            int column = depth.TryGetValue(node.Id, out int d) ? d : unreached;
            if (!columns.TryGetValue(column, out var list)) columns[column] = list = new List<SequenceNode>();
            list.Add(node);
        }

        // Each column: as wide as its widest node; its steps top to bottom, in the order of the steps before them.
        var placed = new System.Collections.Generic.Dictionary<int, Vector2>();
        float x = 0f, bottom = 0f;
        foreach (var (_, steps) in columns)
        {
            float Before(SequenceNode node)
            {
                float best = float.MaxValue;
                foreach (var link in Links)
                    if (link != null && link.To == node.Id && placed.TryGetValue(link.From, out var from)) best = Math.Min(best, from.Y);
                return best;
            }
            var order = new List<SequenceNode>(steps);
            var rank = new System.Collections.Generic.Dictionary<SequenceNode, (float, int)>();
            for (int i = 0; i < order.Count; i++) rank[order[i]] = (Before(order[i]), i);
            order.Sort((p, q) => rank[p].CompareTo(rank[q]));
            float width = 0f, y = 0f;
            foreach (var step in order)
            {
                var size = Size(step);
                step.GraphPosition = new Vector2(x, y);
                placed[step.Id] = step.GraphPosition;
                y += size.Y + gapY;
                width = Math.Max(width, size.X);
                bottom = Math.Max(bottom, step.GraphPosition.Y + size.Y);
            }
            x += width + gapX;
        }

        // The modifiers: each chain in a row under the steps, ending just left of the step it feeds; a chain that
        // would touch another goes down a row. Modifiers in no chain come last, one by one.
        var chains = new List<(List<ModifierNode> Chain, float Right)>();
        var inChain = new HashSet<int>();
        foreach (var (_, steps) in columns)
            foreach (var step in steps)
            {
                if (!step.TakesValue) continue;
                var chain = ModifiersOf(step.Id);
                if (chain.Count == 0) continue;
                foreach (var modifier in chain) inChain.Add(modifier.Id);
                chains.Add((chain, step.GraphPosition.X - gapX * 0.5f));
            }
        float looseRight = 0f;
        foreach (var node in Nodes)
            if (node is ModifierNode loose && !inChain.Contains(loose.Id))
            {
                looseRight += Size(loose).X + gapX;
                chains.Add((new List<ModifierNode> { loose }, looseRight - gapX));
            }

        var rows = new List<List<(float Left, float Right)>>();
        var rowHeights = new List<float>();
        var rowOf = new int[chains.Count];
        var lefts = new float[chains.Count];
        for (int c = 0; c < chains.Count; c++)
        {
            var (chain, right) = chains[c];
            float span = -gapX * 0.5f, height = 0f;
            foreach (var modifier in chain) { var size = Size(modifier); span += size.X + gapX * 0.5f; height = Math.Max(height, size.Y); }
            float left = right - span;
            int row = 0;
            for (; row < rows.Count; row++)
            {
                bool free = true;
                foreach (var (l, r) in rows[row])
                    if (left < r + gapX * 0.5f && right > l - gapX * 0.5f) { free = false; break; }
                if (free) break;
            }
            if (row == rows.Count) { rows.Add(new List<(float, float)>()); rowHeights.Add(0f); }
            rows[row].Add((left, right));
            rowHeights[row] = Math.Max(rowHeights[row], height);
            rowOf[c] = row;
            lefts[c] = left;
        }
        var rowY = new float[rows.Count];
        float top = bottom + gapY * 2f;
        for (int r = 0; r < rows.Count; r++) { rowY[r] = top; top += rowHeights[r] + gapY; }
        for (int c = 0; c < chains.Count; c++)
        {
            float at = lefts[c];
            foreach (var modifier in chains[c].Chain)
            {
                modifier.GraphPosition = new Vector2(at, rowY[rowOf[c]]);
                at += Size(modifier).X + gapX * 0.5f;
            }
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
    /// When the sequence contains itself — a Trigger step holding a Sequence trigger whose sequence leads back to it,
    /// directly or through others — the sequences on the way, from this one to the repeated one; null when it does not.
    /// The nested copy never fires (a player refuses to step a sequence inside itself) and the validator reports it
    /// (<c>sequence-nested-cycle</c>). A sequence that loops back to an earlier step in its own graph is not this: that
    /// waits for new input.
    /// </summary>
    public List<InputSequence> FindNestedCycle()
    {
        var path = new List<InputSequence>();
        return Walk(this, path) ? path : null;

        static bool Walk(InputSequence sequence, List<InputSequence> path)
        {
            bool repeat = path.Contains(sequence);
            path.Add(sequence);
            if (repeat) return true;
            foreach (var node in sequence.Nodes)
                if (node is TriggerNode step && step.Triggers != null)
                    foreach (var trigger in step.Triggers)
                        if (trigger is SequenceTrigger { Sequence: { } inner } && Walk(inner, path)) return true;
            path.RemoveAt(path.Count - 1);
            return false;
        }
    }

    /// <summary>The raw inputs the sequence's steps read (keys, buttons, sticks), those of macros nested in it included.</summary>
    public void CollectInputs(List<InputSource> into) => CollectInputs(into, new HashSet<InputSequence>());

    internal void CollectInputs(List<InputSource> into, HashSet<InputSequence> visiting)
    {
        if (!visiting.Add(this)) return;   // nested in itself: walked once
        foreach (var node in Nodes) node?.CollectInputs(into, visiting);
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
