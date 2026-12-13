using System;
using System.Collections.Generic;
using Godot;
using Godot.Collections;

namespace GodotEnhancedInput;

/// <summary>
/// A macro: a graph of steps a user performs in order — presses, chords, stick motions, waits, conditions — with
/// markers on the way that raise events, fire actions or play haptics. It starts at its <see cref="StartNode"/>; after
/// each node come the nodes it links to, and when several follow one, the first to be done wins (alternatives). Reaching
/// an <see cref="EndNode"/> completes it. A <see cref="SequenceTrigger"/> on a mapping (usually one with no input) fires
/// its action then. Each user's progress is its own; the resource is shared.
/// </summary>
[Tool]
[Icon("res://addons/godot_enhanced_input/Icons/InputTrigger.svg")]
public partial class InputSequence : Resource
{
    private const double Epsilon = 1e-6;

    [IgnoreMember]
    private Array<SequenceNode> _nodes = new();
    [IgnoreMember]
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

    [IgnoreMember]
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

    /// <summary>
    /// When the events one of the sequence's action steps waits for happen out of turn, the run starts over, and if that
    /// step begins the sequence, that press begins the new run: in "A, B, C", a C before B breaks the run; in "A, B", a
    /// second A before B starts the run again from it. Off: a stray press is ignored and the run goes on. An action that a
    /// step waited for now reads (a Press, Trigger, Chord or Motion step on it, or its Only) is never a stray. With
    /// <see cref="ToleranceSeconds"/>, steps further on are remembered instead of breaking the run. Only steps waiting for
    /// an action's events (Started, Triggered, Completed, Canceled, Any Of) count: the Triggered moment when the action
    /// becomes triggered (as the step itself counts it), the others at every step of a frame they happen in.
    /// </summary>
    [Help("A step's action firing out of turn starts the run over (and starts a new one if it is the first step's). Off: a stray press is ignored.")]
    [Export] public bool StrictOrder { get; set; }

    /// <summary>
    /// A step done up to this long before its turn still counts when its turn comes, so steps close together may come in
    /// either order (the button a moment before the last direction). 0: in order. Each done step's action is used once:
    /// one press never counts for two steps. Only steps waiting for an action's events (Started, Triggered, Completed,
    /// Canceled, Any Of) can come early, and only when there is no minimum time and their Only condition holds.
    /// Cancel When discards buffered events. With <see cref="StrictOrder"/>, a step further on (one a step waited
    /// for now leads to) is remembered instead of breaking
    /// the run; in a macro whose links loop back to an earlier step, every step is further on, so no stray breaks it.
    /// </summary>
    [Help("A step done up to this long before its turn still counts when its turn comes (steps close together in either order). 0: in order. With Strict Order, steps further on are remembered instead of breaking the run (in a macro that loops back: every step).")]
    [Export(PropertyHint.Range, "0,0.5,0.005,suffix:s")] public float ToleranceSeconds { get; set; }

    /// <summary>
    /// When a run times out, a step that begins the sequence and whose action's events happen at that same moment starts
    /// a new run at once: the press that came too late for the next step is the first of a new try. Off:
    /// that press is lost, and the first step waits for a fresh one. Only steps waiting for an action's events count.
    /// </summary>
    [Help("When a run times out, a first step's action firing at that same moment starts a new run at once (off: that press is lost).")]
    [Export] public bool RestartWithLatePress { get; set; }

    /// <summary>Called after each step a user takes in this sequence, with the user (null for a run made by a tool).</summary>
    internal event Action<InputUser, SequenceRun> Stepped;

    // The same, with the runtime: the editor's test view runs a sequence on a runtime of its own.
    internal event Action<InputPlayer, SequenceRun> SteppedOnRuntime;

    // The graph, indexed: rebuilt when its shape (ids and links) changes.
    private readonly System.Collections.Generic.Dictionary<int, int> _indexById = new();
    private readonly List<List<int>> _next = new();
    [IgnoreMember]
    private SequenceNode[] _nodeList = System.Array.Empty<SequenceNode>();
    private ModifierNode[][] _chains = System.Array.Empty<ModifierNode[]>();
    private bool[][] _reach;   // what each node leads to by links; null until needed
    [IgnoreMember]
    private int _start = -1, _nodeCount, _linkCount, _valueLinkCount, _shapeVersion;
    [IgnoreMember]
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
    [ApiTier(ApiTier.Tooling)]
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
    [ApiTier(ApiTier.Tooling)]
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
    [ApiTier(ApiTier.Tooling)]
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
    [ApiTier(ApiTier.Tooling)]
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
    [IgnoreMember]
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
        _reach = null;   // worked out when Strict Order with a tolerance first asks
        _chains = new ModifierNode[_nodeCount][];
        for (int i = 0; i < _nodeCount; i++)
            _chains[i] = _nodeList[i] is { TakesValue: true } step ? ModifiersOf(step.Id).ToArray() : System.Array.Empty<ModifierNode>();
    }

    /// <summary>True when a node of the sequence reads other actions (or raw inputs, which every sequence does).</summary>
    public bool ReadsOtherActions
    {
        get
        {
            if (GuardedMembers.ReadsOtherActions(CancelWhen)) return true;
            foreach (var node in Nodes)
                if (GuardedMembers.ReadsOtherActions(node)) return true;
            return false;
        }
    }

    /// <summary>The actions the sequence reads.</summary>
    [ApiTier(ApiTier.Tooling)]
    public void CollectActions(List<EnhancedInputAction> into)
    {
        CancelWhen?.CollectActions(into);
        foreach (var node in Nodes) node?.CollectActions(into);
    }

    /// <summary>
    /// When the sequence contains itself — a Trigger step holding a Sequence trigger whose sequence leads back to it,
    /// directly or through others — the sequences on the way, from this one to the repeated one; null when it does not.
    /// The nested copy never fires (a user refuses to step a sequence inside itself) and the validator reports it
    /// (<c>sequence-nested-cycle</c>). A sequence that loops back to an earlier step in its own graph is not this: that
    /// waits for new input.
    /// </summary>
    [ApiTier(ApiTier.Tooling)]
    public List<InputSequence> FindNestedCycle() => ResourceGraph.FindCycle(this, Nested);

    // The sequences a sequence holds directly: those of the Sequence triggers on its Trigger steps, in order.
    private static IEnumerable<InputSequence> Nested(InputSequence sequence)
    {
        foreach (var node in sequence.Nodes)
            if (node is TriggerNode step && step.Triggers != null)
                foreach (var trigger in TriggerGroup.Leaves(step.Triggers))
                    if (trigger is SequenceTrigger { Sequence: { } inner }) yield return inner;
    }

    /// <summary>The raw inputs the sequence's steps read (keys, buttons, sticks), those of macros nested in it included.</summary>
    [ApiTier(ApiTier.Tooling)]
    public void CollectInputs(List<InputSource> into) => CollectInputs(into, new HashSet<InputSequence>());

    internal void CollectInputs(List<InputSource> into, HashSet<InputSequence> visiting)
    {
        if (!visiting.Add(this)) return;   // nested in itself: walked once
        foreach (var node in Nodes) node?.CollectInputs(into, visiting);
    }

    /// <summary>
    /// One step of a user's run: the nodes waited for are updated, the first one done moves the run on (passing
    /// markers, which are queued on the user), and reaching the end completes it. Returns Triggered on the step it
    /// completes, Ongoing while partway, Idle before the first input.
    /// </summary>
    internal TriggerPhase Step(SequenceRun run, in SequenceContext context)
    {
        EnsureIndexed();
        var phase = StepCore(run, context);
        if (run.Faulted)
        {
            // A node of its own threw (reported): the run starts over, as for a new shape; the sequence does not fire.
            run.Faulted = false;
            run.ShapeVersion = -1;
            phase = TriggerPhase.Idle;
        }
        SteppedOnRuntime?.Invoke(context.Player, run);
        Stepped?.Invoke(context.User, run);
        return phase;
    }

    // A node that throws is reported and marks the run: Step then starts it over (a half-updated frontier is never kept).
    private static NodeResult UpdateNode(SequenceRun run, SequenceNode node, in SequenceContext context, NodeRun progress)
    {
        try { return node.Update(context, progress); }
        catch (Exception e)
        {
            ExtensionFaults.Report(ExtensionSlot.SequenceNode, node, nameof(SequenceNode.Update), e, context.Player, context.Action);
            run.Faulted = true;
            return NodeResult.Waiting;
        }
    }

    private static void EnterNode(SequenceRun run, SequenceNode node, in SequenceContext context, NodeRun progress)
    {
        try { node.Enter(context, progress); }
        catch (Exception e)
        {
            ExtensionFaults.Report(ExtensionSlot.SequenceNode, node, nameof(SequenceNode.Enter), e, context.Player, context.Action);
            run.Faulted = true;
        }
    }

    private TriggerPhase StepCore(SequenceRun run, in SequenceContext context)
    {
        if (_start < 0 || context.Player == null) return TriggerPhase.Idle;
        if (run.ShapeVersion != _shapeVersion || !ReferenceEquals(run.ShapeOwner, this))
        {
            // A new run: what is down now was pressed in this very step (nothing came before), so it counts as fresh.
            run.ShapeVersion = _shapeVersion;
            run.ShapeOwner = this;
            run.Ages = System.Array.Empty<double>();   // a new shape forgets what came early
            run.Happened = System.Array.Empty<bool>();
            run.WasTriggered = System.Array.Empty<bool>();
            run.Watched = true;   // as if watched before: an action triggered now became so in this very step
            run.AgesKept = false;
            Restart(run, context);
            foreach (int index in run.Frontier) run.Nodes[index].Fresh();
        }
        var conditions = new ConditionContext(context.Player, context.Action, context.Delta);
        // Keep tracking action events while blocked so a held action does not become a fresh edge when a gate opens.
        bool tolerant = ToleranceSeconds > 0f;
        if (tolerant || StrictOrder || RestartWithLatePress) Watch(run, context);
        else run.Watched = false;
        // Cancel When ends a run under way, and keeps one from starting while it holds (the steps still watch their
        // inputs, so a press made meanwhile is not taken as fresh later).
        bool canceled = CancelWhen != null && CancelWhen.IsMet(conditions);
        if (tolerant && !canceled) RememberEarlyEvents(run, conditions);
        else run.AgesKept = false;   // re-open with an empty buffer, even if there was no active run to break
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
            if (!GuardedMembers.TryHasWindow(node, context, out bool hasWindow))
            {
                run.Faulted = true;   // reported: the run starts over (Step)
                return TriggerPhase.Idle;
            }
            if (run.Started && hasWindow && node.MaxSeconds > 0f && progress.Elapsed > node.MaxSeconds + Epsilon)
            {
                timedOut = node.Id;
                run.Frontier.RemoveAt(i--);
                continue;
            }
            bool allowed = node.Only == null || node.Only.IsMet(conditions);
            var result = UpdateNode(run, node, context, progress);   // always updated, so a press is fresh when the guard opens
            bool inWindow = !run.Started || !hasWindow || progress.Elapsed + Epsilon >= node.MinSeconds;
            if (result == NodeResult.Done && allowed && inWindow && done < 0) done = index;
        }

        if (done >= 0 && !canceled)
        {
            run.Started = true;
            // The markers waiting for this step (it won its alternatives) run first, then the step's moment.
            RunMarkers(run, done, context);
            return Pass(run, done, context, conditions, early: tolerant) ? TriggerPhase.Triggered : TriggerPhase.Ongoing;
        }
        if (run.Frontier.Count == 0 && run.Started)
        {
            Break(run, SequenceBreak.TimedOut, timedOut, context);
            // The late press may be the first of a new try (steps after it may then come early, as after any step).
            return RestartWithLatePress ? StartAtOnce(run, context, conditions, early: tolerant) : TriggerPhase.Idle;
        }
        if (StrictOrder && !canceled && run.Started && StrayThisStep(run))
        {
            // A step out of turn: the run starts over, and that press may begin the new one; no step after it comes early
            // in the same step.
            Break(run, SequenceBreak.OutOfTurn, -1, context);
            return StartAtOnce(run, context, conditions, early: false);
        }
        return run.Started ? TriggerPhase.Ongoing : TriggerPhase.Idle;
    }

    // Right after a run broke: a first step whose action's events happened in this very step begins a new run (the
    // fresh press a step normally waits for is not asked again: the step was reached in this step).
    private TriggerPhase StartAtOnce(SequenceRun run, in SequenceContext context, in ConditionContext conditions, bool early)
    {
        for (int i = 0; i < run.Frontier.Count; i++)
        {
            int index = run.Frontier[i];
            if (!run.Happened[index]) continue;
            if (_nodeList[index].Only is { } only && !only.IsMet(conditions)) continue;
            run.Started = true;
            RunMarkers(run, index, context);
            return Pass(run, index, context, conditions, early) ? TriggerPhase.Triggered : TriggerPhase.Ongoing;
        }
        return TriggerPhase.Idle;
    }

    // The markers waiting for a node the run passes (it won its alternatives) run, in the order they were reached.
    private void RunMarkers(SequenceRun run, int index, in SequenceContext context)
    {
        var markers = run.Nodes[index].Markers;
        for (int m = 0; m < markers.Count; m++)
            if (_nodeList[markers[m]] is EventNode marker) context.Player.QueueSequenceMarker(context.Action, marker);
        markers.Clear();
    }

    // Moves the run past a step it has done (its markers already run): the step's moment, then the nodes after it; with
    // early on, steps after it done within the tolerance before their turn are passed too. True when the run completed.
    private bool Pass(SequenceRun run, int done, in SequenceContext context, in ConditionContext conditions, bool early)
    {
        while (true)
        {
            context.Player.QueueActionMoment(context.Action, ActionEventMoment.MacroStep, step: _nodeList[done].Id);
            if (ToleranceSeconds > 0f && _nodeList[done] is PressNode { IsEventStep: true } passed) Consume(run, passed.Action);
            if (Advance(run, done, context, fire: true))
            {
                run.Completions++;
                context.Player.QueueActionMoment(context.Action, ActionEventMoment.MacroDone);
                run.LastBreak = SequenceBreak.None;
                if (ToleranceSeconds > 0f) System.Array.Fill(run.Ages, double.PositiveInfinity);
                Restart(run, context);
                return true;
            }
            if (!early || (done = EarlyStep(run, conditions)) < 0) return false;
            RunMarkers(run, done, context);
        }
    }

    // Resolve watched actions in node order. A Triggered moment counts a fresh trigger on the current step.
    private void Watch(SequenceRun run, in SequenceContext context)
    {
        bool resume = !run.Watched;
        if (run.Happened.Length != _nodeCount)
        {
            run.Happened = new bool[_nodeCount];
            run.WasTriggered = new bool[_nodeCount];
        }
        run.Watched = true;
        for (int i = 0; i < _nodeCount; i++)
        {
            if (_nodeList[i] is not PressNode { IsEventStep: true } step)
            {
                run.Happened[i] = false;
                continue;
            }
            bool happened = step.EventThisStep(context.Player);
            if (step.ActionMoment == ActionStepMoment.Triggered)
            {
                // Triggered at every step it stays so; the step counts the one it becomes so.
                bool was = resume ? happened : run.WasTriggered[i];
                run.WasTriggered[i] = happened;
                happened &= !was;
            }
            run.Happened[i] = happened;
        }
    }

    // Start or refresh the tolerance window only for events the step could accept at the time they arrived.
    private void RememberEarlyEvents(SequenceRun run, in ConditionContext conditions)
    {
        if (!run.AgesKept || run.Ages.Length != _nodeCount)
        {
            if (run.Ages.Length != _nodeCount) run.Ages = new double[_nodeCount];
            System.Array.Fill(run.Ages, double.PositiveInfinity);
            run.AgesKept = true;
        }
        for (int i = 0; i < _nodeCount; i++)
        {
            run.Ages[i] += conditions.Delta;
            if (run.Happened[i] && _nodeList[i] is { MinSeconds: <= 0f } step && (step.Only?.IsMet(conditions) ?? true))
                run.Ages[i] = 0.0;
        }
    }

    // One happening counts for one step only: every step waiting for that action forgets it.
    private void Consume(SequenceRun run, EnhancedInputAction action)
    {
        if (run.Ages.Length != _nodeCount) return;
        for (int i = 0; i < _nodeCount; i++)
            if (_nodeList[i] is PressNode { IsEventStep: true } step && step.Action == action) run.Ages[i] = double.PositiveInfinity;
    }

    // A step now waited for whose events came within the tolerance before its turn (one with a minimum time cannot come
    // early; its Only must hold), or -1.
    private int EarlyStep(SequenceRun run, in ConditionContext conditions)
    {
        if (run.Ages.Length != _nodeCount) return -1;
        for (int i = 0; i < run.Frontier.Count; i++)
        {
            int index = run.Frontier[i];
            if (_nodeList[index] is not PressNode { IsEventStep: true } step || step.MinSeconds > 0f) continue;
            if (run.Ages[index] > ToleranceSeconds + Epsilon) continue;
            if (step.Only != null && !step.Only.IsMet(conditions)) continue;
            return index;
        }
        return -1;
    }

    // Whether, in this step, a step waiting for an action's events saw them out of turn: not a step waited for now, nor
    // one on an action a step waited for now reads (a Trigger or Chord step on it too), nor (with a tolerance) one
    // further on, which is remembered instead.
    private bool StrayThisStep(SequenceRun run)
    {
        bool gathered = false;
        for (int i = 0; i < _nodeCount; i++)
        {
            if (!run.Happened[i] || run.Frontier.Contains(i)) continue;
            if (ToleranceSeconds > 0f && IsAhead(run, i)) continue;
            if (!gathered)
            {
                // Only now, when something happened out of turn: what the nodes waited for read.
                run.WaitedActions.Clear();
                for (int f = 0; f < run.Frontier.Count; f++) GuardedMembers.CollectActions(_nodeList[run.Frontier[f]], run.WaitedActions);
                gathered = true;
            }
            if (run.WaitedActions.Contains(((PressNode)_nodeList[i]).Action)) continue;
            return true;
        }
        return false;
    }

    // Whether a node lies further on from a node waited for now (reached from it by links). In a graph that loops back
    // to an earlier step, every node is further on.
    private bool IsAhead(SequenceRun run, int index)
    {
        var reach = Reach();
        for (int f = 0; f < run.Frontier.Count; f++)
            if (reach[run.Frontier[f]][index]) return true;
        return false;
    }

    // What each node leads to by links, worked out once per shape (only Strict Order with a tolerance asks).
    private bool[][] Reach()
    {
        if (_reach != null) return _reach;
        var all = new bool[_nodeCount][];
        var walk = new Queue<int>();
        for (int i = 0; i < _nodeCount; i++)
        {
            var reach = all[i] = new bool[_nodeCount];
            walk.Clear();
            walk.Enqueue(i);
            while (walk.Count > 0)
                foreach (int next in _next[walk.Dequeue()])
                    if (!reach[next])
                    {
                        reach[next] = true;
                        walk.Enqueue(next);
                    }
        }
        return _reach = all;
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
                EnterNode(run, node, context, progress);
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
