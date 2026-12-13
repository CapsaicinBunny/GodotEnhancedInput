using System;

namespace GodotEnhancedInput;

/// <summary>One node's progress while it is waited for, per user (sequence resources are shared).</summary>
public sealed class NodeRun
{
    /// <summary>Seconds since the node was reached.</summary>
    public double Elapsed;

    /// <summary>A general timer (a hold, a charge, a flick).</summary>
    public double Timer;

    /// <summary>The angle swept so far, in degrees (motions).</summary>
    internal double Swept;

    /// <summary>The furthest a turn got so far, in degrees (motions: how far it may go back is measured from here).</summary>
    internal double Peak;

    /// <summary>The last angle read, in radians (motions).</summary>
    internal double LastAngle;

    /// <summary>Whether <see cref="LastAngle"/> is set.</summary>
    internal bool HasLast;

    /// <summary>Whether the input was down at the last step (a press needs a fresh press).</summary>
    internal bool WasDown;

    /// <summary>A general flag for custom steps (set on a run's first step).</summary>
    public bool Armed;

    // A Flick step's recognizer state (see FlickRecognizer).
    internal int Flick;

    // A custom node's own state (GetCustom): dropped when the run starts over.
    internal object Custom;

    /// <summary>The custom node's own state for this run: created the first time, dropped when the run starts over.</summary>
    public T GetCustom<T>() where T : class, new() => CustomSlot.Get<T>(ref Custom);

    /// <summary>This run's custom state if it is a <typeparamref name="T"/> (false before the first <see cref="GetCustom{T}"/> and after a reset).</summary>
    public bool TryGetCustom<T>(out T state) where T : class => CustomSlot.TryGet(Custom, out state);

    /// <summary>The modifier nodes wired into the node's value, in the order they run.</summary>
    internal ModifierNode[] Chain = Array.Empty<ModifierNode>();

    /// <summary>
    /// The markers (by node index) on the way to this node that wait for it: on an alternative, they run only if this node
    /// is the one done first.
    /// </summary>
    internal readonly System.Collections.Generic.List<int> Markers = new();

    /// <summary>Each of those modifiers' memory.</summary>
    internal ModifierMemory[] Memories = Array.Empty<ModifierMemory>();

    /// <summary>The memories of a trigger step's triggers.</summary>
    internal TriggerMemory[] TriggerMemories = Array.Empty<TriggerMemory>();

    /// <summary>When each part of a chord was pressed (seconds since the node was reached; negative: not yet).</summary>
    internal double[] PartTimes = Array.Empty<double>();

    /// <summary>Treats inputs held now as just pressed (for a run's very first step).</summary>
    internal void Fresh()
    {
        WasDown = false;
        Armed = true;
        for (int i = 0; i < PartTimes.Length; i++)
            if (PartTimes[i] == -2) PartTimes[i] = -1;
    }

    /// <summary>Starts over.</summary>
    internal void Reset(int parts)
    {
        Elapsed = 0;
        Timer = 0;
        Swept = 0;
        Peak = 0;
        LastAngle = 0;
        HasLast = false;
        WasDown = false;
        Armed = false;
        Flick = 0;
        Custom = null;
        Markers.Clear();
        if (PartTimes.Length < parts) PartTimes = new double[parts];
        for (int i = 0; i < PartTimes.Length; i++) PartTimes[i] = -1;
    }
}

/// <summary>Why a run of a sequence ended without reaching the end, for the editor's test view.</summary>
public enum SequenceBreak
{
    /// <summary>It did not break.</summary>
    None,
    /// <summary>The next input came too late (after the node's window).</summary>
    TimedOut,
    /// <summary>The sequence's cancel condition held.</summary>
    Canceled,
    /// <summary>A step's action fired out of turn (<see cref="InputSequence.StrictOrder"/>).</summary>
    OutOfTurn,
}

/// <summary>A sequence's progress for one user (kept in the trigger's memory).</summary>
internal sealed class SequenceRun
{
    /// <summary>The nodes being waited for, by index into the sequence's nodes.</summary>
    public readonly System.Collections.Generic.List<int> Frontier = new();

    // Instant nodes being walked through while the run moves on, and the walk entry each was reached from; then where
    // each node waited for, and each end, was reached from (kept to avoid allocating).
    internal readonly System.Collections.Generic.List<int> Pending = new();
    internal readonly System.Collections.Generic.List<int> PendingParent = new();
    internal readonly System.Collections.Generic.List<int> FrontierEntry = new();
    internal readonly System.Collections.Generic.List<int> EndEntries = new();

    /// <summary>Each node's progress, by index.</summary>
    public NodeRun[] Nodes = Array.Empty<NodeRun>();

    /// <summary>Whether the first input has come (before it, nothing times out).</summary>
    public bool Started;

    /// <summary>Whether the run has been set up for the sequence's current shape.</summary>
    public int ShapeVersion = -1;

    /// <summary>A node threw during this step (reported): the run starts over when the step ends.</summary>
    internal bool Faulted;

    // The sequence the run was set up for: every sequence's shape version starts at the same numbers, so the version
    // alone cannot tell a run of another sequence (a Sequence trigger given a different Sequence) from its own.
    internal InputSequence ShapeOwner;

    /// <summary>Why the last run broke (for the editor's test view).</summary>
    public SequenceBreak LastBreak;

    /// <summary>The id of the node the last run broke at, or -1.</summary>
    public int LastBreakNode = -1;

    /// <summary>How many times the sequence has completed.</summary>
    public int Completions;

    // With a tolerance: per node, the seconds since the events its step waits for last happened (infinite: not recently,
    // or used for a step already). Sized when first needed.
    internal double[] Ages = Array.Empty<double>();

    // With Strict Order, a tolerance or a late press (the sequence watches its action steps' actions): per node, whether
    // the events its step waits for happened in this step (for the Triggered moment: a fresh trigger, as the step itself
    // counts it), and whether its action was triggered at the step watched before. Sized when first needed.
    internal bool[] Happened = Array.Empty<bool>();
    internal bool[] WasTriggered = Array.Empty<bool>();

    // Whether the step before was watched, and whether it kept the ages: when not, what they hold is stale.
    internal bool Watched, AgesKept;

    // The actions the nodes waited for read (with Strict Order these are not strays), gathered when needed.
    internal readonly System.Collections.Generic.List<EnhancedInputAction> WaitedActions = new();

    internal NodeRun NodeAt(int index, int parts)
    {
        if (Nodes.Length <= index) Array.Resize(ref Nodes, index + 1);
        var run = Nodes[index] ??= new NodeRun();
        if (run.PartTimes.Length < parts) run.PartTimes = new double[parts];
        return run;
    }
}
