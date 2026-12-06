using System;

namespace GodotEnhancedInput;

/// <summary>One node's progress while it is waited for, per player (sequence resources are shared).</summary>
public sealed class NodeRun
{
    /// <summary>Seconds since the node was reached.</summary>
    public double Elapsed;

    /// <summary>A general timer (a hold, a charge, a flick).</summary>
    public double Timer;

    /// <summary>The angle swept so far, in degrees (motions).</summary>
    public double Swept;

    /// <summary>The furthest a turn got so far, in degrees (motions: how far it may go back is measured from here).</summary>
    public double Peak;

    /// <summary>The last angle read, in radians (motions).</summary>
    public double LastAngle;

    /// <summary>Whether <see cref="LastAngle"/> is set.</summary>
    public bool HasLast;

    /// <summary>Whether the input was down at the last step (a press needs a fresh press).</summary>
    public bool WasDown;

    /// <summary>A general flag for custom steps (set by <see cref="Fresh"/> on a run's first step).</summary>
    public bool Armed;

    // A Flick step's recognizer state (see FlickRecognizer).
    internal int Flick;

    /// <summary>The modifier nodes wired into the node's value, in the order they run.</summary>
    public ModifierNode[] Chain = Array.Empty<ModifierNode>();

    /// <summary>
    /// The markers (by node index) on the way to this node that wait for it: on an alternative, they run only if this node
    /// is the one done first.
    /// </summary>
    public readonly System.Collections.Generic.List<int> Markers = new();

    /// <summary>Each of those modifiers' memory.</summary>
    public ModifierMemory[] Memories = Array.Empty<ModifierMemory>();

    /// <summary>The memories of a trigger step's triggers.</summary>
    public TriggerMemory[] TriggerMemories = Array.Empty<TriggerMemory>();

    /// <summary>When each part of a chord was pressed (seconds since the node was reached; negative: not yet).</summary>
    public double[] PartTimes = Array.Empty<double>();

    /// <summary>Treats inputs held now as just pressed (for a run's very first step).</summary>
    public void Fresh()
    {
        WasDown = false;
        Armed = true;
        for (int i = 0; i < PartTimes.Length; i++)
            if (PartTimes[i] == -2) PartTimes[i] = -1;
    }

    /// <summary>Starts over.</summary>
    public void Reset(int parts)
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
}

/// <summary>A sequence's progress for one player (kept in the trigger's memory).</summary>
public sealed class SequenceRun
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

    /// <summary>Why the last run broke (for the editor's test view).</summary>
    public SequenceBreak LastBreak;

    /// <summary>The id of the node the last run broke at, or -1.</summary>
    public int LastBreakNode = -1;

    /// <summary>How many times the sequence has completed.</summary>
    public int Completions;

    internal NodeRun NodeAt(int index, int parts)
    {
        if (Nodes.Length <= index) Array.Resize(ref Nodes, index + 1);
        var run = Nodes[index] ??= new NodeRun();
        if (run.PartTimes.Length < parts) run.PartTimes = new double[parts];
        return run;
    }
}
