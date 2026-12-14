using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

// Consumption (ConsumeInput): a binding of a consuming action in a higher-priority context takes the input it is using,
// while it uses it, from every lower-priority context. What a binding uses is compiled with the plan as a claim program
// (InputSource.CompileClaim) and worked out when a lower context reads a channel, from the input as that step sees it:
// no claim table is kept from event to event. A plain channel (a key, a button, an axis half, motion) is claimed while it
// is in use. The rest is conditional: a key with modifiers only while every part is held, a stick or a pose as one
// sample of one device, an input on any device or finger only on the device or finger its reading takes. When an input a
// conditional claim reads changes, the actions below that read what it may claim are evaluated at that event too
// (Claimant.Dependents), so the context below loses the input at the very event the binding above starts using it.
internal partial class InputPlayer
{
    /// <summary>A consuming binding, as the plan has it, with its claim program.</summary>
    private sealed class Claimant
    {
        public CompiledBinding Binding;
        public int Rank;
        public ClaimNode[] Program = System.Array.Empty<ClaimNode>();
        public int[] Parent = System.Array.Empty<int>();             // each node's parent node, or −1
        public bool HasAllOf;            // a key with modifiers somewhere in it
        public bool Conditional;         // what it claims on one channel depends on other channels or devices
        public bool Frame;               // reads input that changes without an event of its own (motion, polled controls)
        public bool Eligible;            // its action runs: enabled, not paused out, its context not blocked
        public int OwnChannels;
        public InputSource CompiledFrom;  // the source its program was compiled from, at InputSource.EditVersion CompiledAt
        public int CompiledAt;          // how many of the channels gathered for its dependents are its own
        public ActionProgram[] Dependents = System.Array.Empty<ActionProgram>();
    }

    /// <summary>A leaf of a claimant's program that reads a channel.</summary>
    private readonly record struct ClaimRef(Claimant Claimant, int Node, int Rank);

    // Tests: every action is evaluated at every input event while a claim exists (what Claimant.Dependents narrows down).
    [IgnoreMember]
    internal bool EvaluateEveryActionAtEachEvent;

    [IgnoreMember]
    private readonly List<Claimant> _claimants = new();
    // Leaves by the channel they read (physical, on any device), highest priority first.
    [IgnoreMember]
    private readonly Dictionary<SourceKey, List<ClaimRef>> _claimsByChannel = new();
    // Conditional claimants by the channels (physical, on any device) whose change can change what they claim.
    [IgnoreMember]
    private readonly Dictionary<SourceKey, List<Claimant>> _conditionalByChannel = new();
    [IgnoreMember]
    private readonly List<ClaimNode> _claimScratch = new();
    // Kept from one build of the claimants to the next (BuildClaimants).
    [IgnoreMember]
    private readonly Stack<List<ClaimRef>> _claimRefLists = new();
    [IgnoreMember]
    private readonly Stack<List<Claimant>> _claimantLists = new();
    [IgnoreMember]
    private readonly Dictionary<SourceKey, List<CompiledBinding>> _claimReaders = new();
    [IgnoreMember]
    private readonly Stack<List<CompiledBinding>> _readerLists = new();
    [IgnoreMember]
    private readonly List<SourceKey> _channelScratch = new();
    [IgnoreMember]
    private readonly HashSet<SourceKey> _channelSetScratch = new();
    [IgnoreMember]
    private readonly HashSet<ActionProgram> _programSetScratch = new();
    [IgnoreMember]
    private readonly List<SourceKey> _useScratch = new();
    [IgnoreMember]
    private bool _frameClaims;        // a conditional claim reads input that changes without an event
    [IgnoreMember]
    private bool _controllerClaims;   // a claim limited to some controllers (it follows the families of the devices present)
    [IgnoreMember]
    private (int Enabled, bool Paused, int BlockRank) _eligibleVersion = (-1, false, -1);

    /// <summary>The channel a claim is indexed by: physical, on any device.</summary>
    [IgnoreMember]
    private SourceKey ClaimChannel(in SourceKey key)
    {
        var physical = Raw.PhysicalOf(key);
        return physical.IsPerDevice ? physical.WithoutDevice() : physical;
    }

    // Builds the claimants from the plan: when the plan, an action's ConsumeInput or the keyboard's physical keys change.
    // What it keeps (claimants, programs, lists) is reused from one build to the next, so a context switch allocates no
    // more than the plan compile itself.
    [IgnoreMember]
    private void BuildClaimants()
    {
        _claimants.Clear();
        foreach (var refs in _claimsByChannel.Values)
        {
            refs.Clear();
            _claimRefLists.Push(refs);
        }
        _claimsByChannel.Clear();
        foreach (var conditional in _conditionalByChannel.Values)
        {
            conditional.Clear();
            _claimantLists.Push(conditional);
        }
        _conditionalByChannel.Clear();
        _frameClaims = _controllerClaims = false;
        foreach (var entry in _ordered) entry.ClaimsAbove = false;

        int lowest = _ordered.Count - 1;
        foreach (var binding in _plan)
        {
            binding.ClaimAbove = false;
            binding.Claimant = null;
            if (!binding.Action.ConsumeInput || binding.Entry.Rank >= lowest || binding.Source == null || binding.Source.Kind == SourceKind.None) continue;
            var claimant = binding.ClaimantCache ??= new Claimant { Binding = binding };
            int editVersion = InputSource.EditVersion;
            if (!ReferenceEquals(claimant.CompiledFrom, binding.Source) || claimant.CompiledAt != editVersion)
            {
                _claimScratch.Clear();
                binding.Source.CompileClaim(_claimScratch, _useScratch);
                if (!System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_claimScratch).SequenceEqual(claimant.Program.AsSpan()))
                {
                    claimant.Program = _claimScratch.ToArray();
                    claimant.Parent = new int[claimant.Program.Length];
                }
                _claimScratch.Clear();
                claimant.CompiledFrom = binding.Source;
                claimant.CompiledAt = editVersion;
            }
            var program = claimant.Program;
            claimant.Rank = binding.Entry.Rank;
            claimant.HasAllOf = claimant.Conditional = claimant.Frame = false;
            bool any = false;
            for (int i = 0; i < program.Length; i++) claimant.Parent[i] = -1;
            for (int i = 0; i < program.Length; i++)
            {
                var node = program[i];
                if (node.Op is ClaimOp.AllOf or ClaimOp.AnyOf or ClaimOp.Unit)
                {
                    for (int child = i + 1; child < i + node.Size; child += program[child].Size) claimant.Parent[child] = i;
                    if (node.Op == ClaimOp.AllOf) claimant.HasAllOf = true;
                    if (node.Op == ClaimOp.Unit) claimant.Conditional = true;
                }
                if (node.Op != ClaimOp.Leaf) continue;
                any = true;
                if (node.SelectsDevice || node.Test == ClaimTest.FingerDown) claimant.Conditional = true;
                if (!IsEventKind(node.Key.Kind)) claimant.Frame = true;
            }
            if (!any) continue;
            claimant.Conditional |= claimant.HasAllOf;
            binding.Claimant = claimant;
            _controllerClaims |= binding.Controllers != ControllerFamilies.None;
            _claimants.Add(claimant);
            for (int i = 0; i < program.Length; i++)
            {
                if (program[i].Op != ClaimOp.Leaf) continue;
                var channel = ClaimChannel(program[i].Key);
                if (!_claimsByChannel.TryGetValue(channel, out var refs))
                    _claimsByChannel[channel] = refs = _claimRefLists.TryPop(out var reuse) ? reuse : new List<ClaimRef>(2);
                refs.Add(new ClaimRef(claimant, i, claimant.Rank));   // the plan is in priority order
            }
        }
        if (_claimants.Count == 0) return;

        // Which bindings below a claim read what it claims.
        int highest = int.MaxValue;
        foreach (var claimant in _claimants) highest = System.Math.Min(highest, claimant.Rank);
        foreach (var entry in _ordered) entry.ClaimsAbove = entry.Rank > highest;
        foreach (var list in _claimReaders.Values)
        {
            list.Clear();
            _readerLists.Push(list);
        }
        _claimReaders.Clear();
        foreach (var binding in _plan)
        {
            if (binding.Entry.Rank <= highest) continue;
            foreach (var key in binding.Keys)
            {
                var channel = ClaimChannel(key);
                if (!_claimsByChannel.TryGetValue(channel, out var refs)) continue;
                if (refs[0].Rank < binding.Entry.Rank) binding.ClaimAbove = true;
                if (!_claimReaders.TryGetValue(channel, out var list))
                    _claimReaders[channel] = list = _readerLists.TryPop(out var reuse) ? reuse : new List<CompiledBinding>(2);
                if (list.Count == 0 || !ReferenceEquals(list[^1], binding)) list.Add(binding);
            }
        }

        // A conditional claim changes with any channel it reads: the actions below reading those channels (and, through
        // the conditional claims among them, what those read in turn) are evaluated at an event on any of them.
        var channels = _channelScratch;
        var seenChannels = _channelSetScratch;
        var programs = _programSetScratch;
        foreach (var claimant in _claimants)
        {
            if (!claimant.Conditional) continue;
            _frameClaims |= claimant.Frame;
            channels.Clear();
            seenChannels.Clear();
            programs.Clear();
            AddProgramChannels(claimant, channels, seenChannels);
            for (int c = 0; c < channels.Count; c++)
            {
                var channel = channels[c];
                if (c < claimant.OwnChannels)
                {
                    if (!_conditionalByChannel.TryGetValue(channel, out var conditional))
                        _conditionalByChannel[channel] = conditional = _claimantLists.TryPop(out var reuse) ? reuse : new List<Claimant>(1);
                    if (conditional.Count == 0 || conditional[^1] != claimant) conditional.Add(claimant);
                }
                if (!_claimReaders.TryGetValue(channel, out var below)) continue;
                foreach (var binding in below)
                {
                    if (binding.Entry.Rank <= claimant.Rank) continue;
                    if (_programs.TryGetValue(binding.Action, out var program)) programs.Add(program);
                    if (binding.Claimant is { Conditional: true } lower) AddProgramChannels(lower, channels, seenChannels);
                }
            }
            if (!SameItems(claimant.Dependents, programs))
            {
                claimant.Dependents = new ActionProgram[programs.Count];
                programs.CopyTo(claimant.Dependents);
            }
        }
        _channelScratch.Clear();
        _channelSetScratch.Clear();
        _programSetScratch.Clear();
        _eligibleVersion = (-1, false, -1);
    }

    [IgnoreMember]
    private static bool SameItems(ActionProgram[] array, HashSet<ActionProgram> set)
    {
        if (array.Length != set.Count) return false;
        foreach (var item in array)
            if (!set.Contains(item)) return false;
        return true;
    }

    [IgnoreMember]
    private void AddProgramChannels(Claimant claimant, List<SourceKey> channels, HashSet<SourceKey> seen)
    {
        bool own = channels.Count == 0;
        foreach (var node in claimant.Program)
        {
            if (node.Op != ClaimOp.Leaf) continue;
            var channel = ClaimChannel(node.Key);
            if (seen.Add(channel)) channels.Add(channel);
            // A finger's channels are in use while it is down.
            if (channel.IsTouch && seen.Add(SourceKey.ForTouch(TouchChannel.Pressed))) channels.Add(SourceKey.ForTouch(TouchChannel.Pressed));
        }
        if (own) claimant.OwnChannels = channels.Count;   // the channels of its own program come first
    }

    // Kinds whose every change arrives as an input event of their own.
    [IgnoreMember]
    private static bool IsEventKind(RawKind kind) => kind is RawKind.PhysicalKey or RawKind.LogicalKey or RawKind.KeyLabel or RawKind.MouseButton
        or RawKind.JoyButton or RawKind.JoyAxis or RawKind.TouchPressed or RawKind.TouchPosition or RawKind.TouchPressure or RawKind.TouchVelocity;

    /// <summary>Which claimants run (their action enabled, not paused out, their context not blocked): when that changes.</summary>
    [IgnoreMember]
    private void RefreshClaimEligibility()
    {
        if (_claimants.Count == 0) return;
        bool paused = IsTreePaused;
        var version = (_actionEnableVersion, paused, _blockRank);
        if (version == _eligibleVersion) return;
        _eligibleVersion = version;
        _maskVersion++;
        foreach (var claimant in _claimants)
        {
            var action = claimant.Binding.Action;
            claimant.Eligible = claimant.Rank <= _blockRank && !IsDisabled(action) && (!paused || action.TriggerWhenPaused);
        }
    }

    /// <summary>
    /// At an input event: the actions below a conditional claim that reads one of the event's channels are evaluated at
    /// this event too (what it claims from them may change with it).
    /// </summary>
    [IgnoreMember]
    private void AddClaimDependents()
    {
        if (_claimants.Count == 0) return;
        if (_eligibleVersion.Enabled != _actionEnableVersion) RefreshClaimEligibility();   // a callback changed it
        if (EvaluateEveryActionAtEachEvent)
        {
            for (int i = 0; i < _planActions.Count; i++) AddAffected(_planActions[i]);
            return;
        }
        if (_conditionalByChannel.Count == 0) return;
        for (int i = 0; i < _stepKeys.Count; i++)
        {
            if (!_conditionalByChannel.TryGetValue(ClaimChannel(_stepKeys[i]), out var claimants)) continue;
            for (int c = 0; c < claimants.Count; c++)
            {
                var dependents = claimants[c].Dependents;
                for (int d = 0; d < dependents.Length; d++) AddAffected(dependents[d]);
            }
        }
    }

    /// <summary>At the frame: what a conditional claim reading input without events claims may have changed.</summary>
    [IgnoreMember]
    private void WakeFrameClaimDependents()
    {
        if (!_frameClaims || _sleepingPrograms == 0) return;
        foreach (var claimant in _claimants)
            if (claimant.Conditional && claimant.Frame)
                foreach (var program in claimant.Dependents) WakeFinalProgram(program);
    }

    /// <summary>Whether a channel (exact: one device or finger) has input now, unmasked: non-zero or tracked; a finger's channels while it is down.</summary>
    [IgnoreMember]
    private bool RawInUse(in SourceKey exact)
    {
        if (exact.IsTouch) return exact.Device >= 0 && Raw.Read(SourceKey.ForTouch(TouchChannel.Pressed, exact.Device)) != Vector4.Zero;
        return ReadRaw(exact, null) != Vector4.Zero || Raw.IsTracked(exact);
    }

    /// <summary>
    /// Whether a channel (physical, exact) is claimed now by a consuming binding in a context ranked above
    /// <paramref name="rank"/>. Only a channel in use is claimed: input nobody uses reaches every context.
    /// </summary>
    [IgnoreMember]
    private bool ClaimedAbove(int rank, in SourceKey key) => ClaimingRank(rank, key) >= 0;

    /// <summary>The rank of the highest-priority context claiming a channel above <paramref name="rank"/>, or −1.</summary>
    [IgnoreMember]
    private int ClaimingRank(int rank, in SourceKey key)
    {
        if (rank == 0 || _claimsByChannel.Count == 0) return -1;
        if (key.IsPerDevice && key.Device == SourceKey.AnyDevice) return -1;   // one device at a time
        var channel = key.IsPerDevice ? key.WithoutDevice() : key;
        if (!_claimsByChannel.TryGetValue(channel, out var refs) || refs[0].Rank >= rank || !RawInUse(key)) return -1;
        for (int i = 0; i < refs.Count; i++)
        {
            var claim = refs[i];
            if (claim.Rank >= rank) break;
            if (Claims(claim, key)) return claim.Rank;
        }
        return -1;
    }

    /// <summary>Whether a claimant's leaf claims a channel (physical, exact, in use) now.</summary>
    [IgnoreMember]
    private bool Claims(in ClaimRef claim, in SourceKey key)
    {
        var claimant = claim.Claimant;
        if (!claimant.Eligible) return false;
        var program = claimant.Program;
        int at = claim.Node;
        var node = program[at];
        var own = Raw.PhysicalOf(node.Key);
        if (own.IsPerDevice && own.Device != SourceKey.AnyDevice && own.Device != key.Device) return false;
        if (!Visible(claimant, key, node.Test, ownView: false)) return false;
        int parent = claimant.Parent[at];
        if (own.IsPerDevice && own.Device == SourceKey.AnyDevice)
        {
            if (parent >= 0 && program[parent].Op == ClaimOp.Unit)
            {
                if (SelectedDevice(claimant, parent) != key.Device) return false;
            }
            else if (node.SelectsDevice && SelectedDevice(claimant, at) != key.Device) return false;
        }
        if (claimant.HasAllOf)
            for (int up = parent; up >= 0; up = claimant.Parent[up])
                if (program[up].Op == ClaimOp.AllOf && !InUse(claimant, up)) return false;
        return true;
    }

    /// <summary>
    /// Whether a claimant has a channel (physical, exact) in use as it reads it: its test holds, its controllers allow
    /// the device, its context does not ignore it until released — and, with <paramref name="ownView"/>, no context
    /// above the claimant claims it (needed where the claimant's choice depends on it; a channel claimed above is
    /// hidden below anyway).
    /// </summary>
    [IgnoreMember]
    private bool Visible(Claimant claimant, in SourceKey key, ClaimTest test, bool ownView)
    {
        switch (test)
        {
            case ClaimTest.Positive when ReadRaw(key, null).X <= 0f:
            case ClaimTest.Negative when ReadRaw(key, null).X >= 0f:
                return false;
            case ClaimTest.InUse or ClaimTest.FingerDown when !RawInUse(key):
                return false;
        }
        var binding = claimant.Binding;
        if (binding.Controllers != ControllerFamilies.None && key.Device >= 0 && IsControllerKey(key) &&
            !ControllerSets.Allows(binding.Controllers, ControllerFamilyOf(key))) return false;
        var entry = binding.Entry;
        if (entry.Ignored.Count > 0 && (entry.Ignored.Contains(key) || entry.Ignored.Contains(key.WithoutDevice()))) return false;
        return !ownView || !ClaimedAbove(claimant.Rank, key);
    }

    /// <summary>Whether a node of a claimant's program has input it sees (a key with modifiers needs every part).</summary>
    [IgnoreMember]
    private bool InUse(Claimant claimant, int at)
    {
        var program = claimant.Program;
        var node = program[at];
        switch (node.Op)
        {
            case ClaimOp.Leaf:
            {
                var own = Raw.PhysicalOf(node.Key);
                if (!own.IsPerDevice || own.Device != SourceKey.AnyDevice) return Visible(claimant, own, node.Test, ownView: true);
                var devices = Raw.DeviceList(own.Kind);
                for (int n = 0; n < devices.Count; n++)
                    if (Visible(claimant, own with { Device = devices[n] }, node.Test, ownView: true)) return true;
                return false;
            }
            case ClaimOp.Unit or ClaimOp.AnyOf:
                for (int child = at + 1; child < at + node.Size; child += program[child].Size)
                    if (InUse(claimant, child)) return true;
                return false;
            case ClaimOp.AllOf:
                for (int child = at + 1; child < at + node.Size; child += program[child].Size)
                    if (!InUse(claimant, child)) return false;
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// The device or finger a claimant's input on any device takes (a leaf, or a unit read as one sample), as its reading
    /// does: the one it follows while that has input, else the lowest finger down (positions), the first or last finger
    /// down (contacts), the first device with input (poses), or the strongest — of equals, the one that became active
    /// first. −1 when none has input.
    /// </summary>
    [IgnoreMember]
    private int SelectedDevice(Claimant claimant, int at)
    {
        var program = claimant.Program;
        var node = program[at];
        int first = node.Op == ClaimOp.Unit ? at + 1 : at, end = at + node.Size;
        var kind = Raw.PhysicalOf(program[first].Key).Kind;
        var select = node.Select;

        if (select is ClaimSelect.Followed or ClaimSelect.FirstFinger or ClaimSelect.LatestFinger)
        {
            var memories = claimant.Binding.Entry.Memories;
            int index = claimant.Binding.Index;
            var followed = index < memories.Length ? memories[index]?.Structured : null;
            int device = followed == null ? -1 : select == ClaimSelect.Followed ? followed.Locked : followed.WasDown ? followed.LastFinger : -1;
            if (device >= 0 && DeviceInUse(claimant, first, end, device, out _, out _)) return device;
        }

        var devices = Raw.DeviceList(kind);
        int best = -1;
        float bestStrength = -1f;
        ulong bestOrder = 0;
        for (int n = 0; n < devices.Count; n++)
        {
            int device = devices[n];
            if (!DeviceInUse(claimant, first, end, device, out float strength, out ulong order)) continue;
            switch (select)
            {
                case ClaimSelect.Followed or ClaimSelect.LowestFinger:
                    return device;
                case ClaimSelect.FirstFinger:
                    if (best < 0 || order < bestOrder) (best, bestOrder) = (device, order);
                    break;
                case ClaimSelect.LatestFinger:
                    if (best < 0 || order > bestOrder) (best, bestOrder) = (device, order);
                    break;
                default:
                    if (best < 0 || strength > bestStrength || (strength == bestStrength && order < bestOrder))
                        (best, bestStrength, bestOrder) = (device, strength, order);
                    break;
            }
        }
        return best;
    }

    // Whether a claimant has any of the leaves first..end in use on a device as it reads them, how strong they are
    // together, and when the earliest of them became active.
    [IgnoreMember]
    private bool DeviceInUse(Claimant claimant, int first, int end, int device, out float strength, out ulong order)
    {
        var program = claimant.Program;
        bool any = false;
        strength = 0f;
        order = ulong.MaxValue;
        for (int i = first; i < end; i++)
        {
            var node = program[i];
            if (node.Op != ClaimOp.Leaf) continue;
            var key = Raw.PhysicalOf(node.Key) with { Device = device };
            if (!Visible(claimant, key, node.Test, ownView: true)) continue;
            any = true;
            strength += ReadRaw(key, null).LengthSquared();
            var pressed = key.IsTouch ? SourceKey.ForTouch(TouchChannel.Pressed, device) : key;
            ulong at = Raw.PressOrder(pressed);
            if (at != 0 && at < order) order = at;
        }
        return any;
    }

    // What ChannelUse finds among a binding's channels that have input now: hidden by a claim and had by the binding
    // before (taken from it), seen by the binding, or hidden and never its own (claimed above from its press, or held
    // since before its context opened and ignored until released).
    private const int HiddenTaken = 1, VisibleInUse = 2, HiddenFresh = 4, HiddenInUse = HiddenTaken | HiddenFresh;

    /// <summary>Whether a binding can have input hidden from it: claims above read what it reads, or its context ignores held input.</summary>
    [IgnoreMember]
    private static bool MaskedAbove(CompiledBinding binding) => binding.ClaimAbove || binding.Entry.Ignored.Count > 0;

    /// <summary>
    /// Which of a binding's channels that have input now (on any device, each device that gives it input) are hidden from
    /// its context and which it sees (<see cref="HiddenTaken"/>, <see cref="HiddenFresh"/>, <see cref="VisibleInUse"/>).
    /// With <paramref name="memory"/>, remembers what the binding has, so a channel taken later is told from one that
    /// never was its own (before it knows, input it was holding counts as taken).
    /// </summary>
    [IgnoreMember]
    private int ChannelUse(CompiledBinding binding, BindingMemory memory)
    {
        var entry = binding.Entry;
        var source = binding.Source;
        if (source == null || source.Kind == SourceKind.None || binding.Keys.Length == 0) return 0;
        int use = 0;
        var had = memory?.HadTracked == true ? memory.Had : null;
        bool heldBefore = memory != null && (memory.Held || memory.ActuatedSince != 0);
        var next = _useScratch;
        next.Clear();
        var keys = binding.Keys;
        for (int i = 0; i < keys.Length; i++)
        {
            var key = Raw.PhysicalOf(keys[i]);
            if (!key.IsPerDevice || key.Device != SourceKey.AnyDevice)
            {
                use |= ExactUse(binding, key, had, heldBefore, next);
                continue;
            }
            var devices = Raw.DeviceList(key.Kind);
            for (int n = 0; n < devices.Count; n++)
            {
                var exact = key with { Device = devices[n] };
                // A device the mapping's controllers leave out is not its input at all.
                if (binding.Controllers != ControllerFamilies.None && IsControllerKey(exact) && !ControllerSets.Allows(binding.Controllers, ControllerFamilyOf(exact))) continue;
                use |= ExactUse(binding, exact, had, heldBefore, next);
            }
        }
        if (memory != null)
        {
            memory.Had ??= new List<SourceKey>(2);
            memory.Had.Clear();
            memory.Had.AddRange(next);
            memory.HadTracked = true;
        }
        next.Clear();
        return use;
    }

    [IgnoreMember]
    private int ExactUse(CompiledBinding binding, in SourceKey exact, List<SourceKey> had, bool heldBefore, List<SourceKey> next)
    {
        if (!RawInUse(exact)) return 0;
        var entry = binding.Entry;
        if (entry.Ignored.Count > 0 && (entry.Ignored.Contains(exact) || entry.Ignored.Contains(exact.WithoutDevice()))) return HiddenFresh;
        if (binding.ClaimAbove && ClaimedAbove(entry.Rank, exact))
        {
            if (!(had != null ? had.Contains(exact) : heldBefore)) return HiddenFresh;
            if (!next.Contains(exact)) next.Add(exact);
            return HiddenTaken;
        }
        if (!next.Contains(exact)) next.Add(exact);
        return VisibleInUse;
    }

    /// <summary>The rank of a context claiming one of a binding's channels from it now (for the profiler), or −1.</summary>
    [IgnoreMember]
    private int ClaimingRankOf(CompiledBinding binding)
    {
        if (!binding.ClaimAbove) return -1;
        foreach (var key in binding.Keys)
        {
            var physical = Raw.PhysicalOf(key);
            if (!physical.IsPerDevice || physical.Device != SourceKey.AnyDevice)
            {
                int rank = ClaimingRank(binding.Entry.Rank, physical);
                if (rank >= 0) return rank;
                continue;
            }
            var devices = Raw.DeviceList(physical.Kind);
            for (int n = 0; n < devices.Count; n++)
            {
                int rank = ClaimingRank(binding.Entry.Rank, physical with { Device = devices[n] });
                if (rank >= 0) return rank;
            }
        }
        return -1;
    }
}
