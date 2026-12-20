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
        public int OwnChannels;           // how many of the channels gathered for its dependents are its own
        public InputSource CompiledFrom;  // the source its program was compiled from, at InputSource.EditVersion CompiledAt
        public int CompiledAt;
        public ActionValueKind CompiledKind;   // the action's kind it was compiled for (a pose reads as one sample only for pose actions)
        public ActionProgram[] Dependents = System.Array.Empty<ActionProgram>();
        public StructuredReadMemory PeekMemory;   // what a sample reading follows before the binding has read once
        public bool FollowsMemory;       // takes the device or finger a sample reading follows (its memory changes as it reads)
        public ulong CheckedAt;          // the event whose dependents were last looked at for it
    }

    /// <summary>A leaf of a claimant's program that reads a channel.</summary>
    private readonly record struct ClaimRef(Claimant Claimant, int Node, int Rank);

    // Tests: every action is evaluated at every input event while a claim exists (what Claimant.Dependents narrows down).
    [IgnoreMember]
    internal bool EvaluateEveryActionAtEachEvent;
    // Tests: instead of the claimants' Dependents, every action is asked at each event whether its input claimed from
    // above changes (AddEveryActionWhoseClaimsChange).
    [IgnoreMember]
    internal bool CheckEveryActionsClaimsAtEachEvent;
    [IgnoreMember]
    private ulong _claimChecked;
    [IgnoreMember]
    private readonly List<SourceKey> _claimedAfter = new(), _claimedBefore = new();

    [IgnoreMember]
    private readonly List<Claimant> _claimants = new();
    // Leaves by the channel they read (physical, on any device), highest priority first.
    [IgnoreMember]
    private readonly Dictionary<SourceKey, ClaimList> _claimsByChannel = new();
    // Conditional claimants by the channels (physical, on any device) whose change can change what they claim.
    [IgnoreMember]
    private readonly Dictionary<SourceKey, List<Claimant>> _conditionalByChannel = new();
    [IgnoreMember]
    private readonly List<ClaimNode> _claimScratch = new();
    // Kept from one build of the claimants to the next (BuildClaimants).
    [IgnoreMember]
    private readonly Stack<ClaimList> _claimRefLists = new();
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
        _claimBuild++;   // every answer kept for the claims before (ClaimSlot) is out of date
        foreach (var entry in _ordered) entry.ClaimsAbove = false;

        int lowest = _ordered.Count - 1;
        foreach (var binding in _plan)
        {
            binding.ClaimAbove = false;
            binding.Claimant = null;
            if (!binding.Action.ConsumeInput || binding.Entry.Rank >= lowest || binding.Source == null || binding.Source.Kind == SourceKind.None) continue;
            var claimant = binding.ClaimantCache ??= new Claimant { Binding = binding };
            int editVersion = InputSource.EditVersion;
            if (!ReferenceEquals(claimant.CompiledFrom, binding.Source) || claimant.CompiledAt != editVersion || claimant.CompiledKind != binding.Action.ValueKind)
            {
                _claimScratch.Clear();
                binding.Source.CompileClaim(_claimScratch, _useScratch, binding.Action.ValueKind);
                if (!System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_claimScratch).SequenceEqual(claimant.Program.AsSpan()))
                {
                    claimant.Program = _claimScratch.ToArray();
                    claimant.Parent = new int[claimant.Program.Length];
                }
                _claimScratch.Clear();
                claimant.CompiledFrom = binding.Source;
                claimant.CompiledAt = editVersion;
                claimant.CompiledKind = binding.Action.ValueKind;
            }
            var program = claimant.Program;
            claimant.Rank = binding.Entry.Rank;
            claimant.HasAllOf = claimant.Conditional = claimant.Frame = claimant.FollowsMemory = false;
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
                if (node.Sample || node.Test == ClaimTest.FingerDown) claimant.FollowsMemory = true;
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
                    _claimsByChannel[channel] = refs = _claimRefLists.TryPop(out var reuse) ? reuse : new ClaimList();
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
        if (CheckEveryActionsClaimsAtEachEvent)
        {
            AddEveryActionWhoseClaimsChange();
            return;
        }
        if (_conditionalByChannel.Count == 0) return;
        _claimChecked++;
        for (int i = 0; i < _stepKeys.Count; i++)
        {
            if (!_conditionalByChannel.TryGetValue(ClaimChannel(_stepKeys[i]), out var claimants)) continue;
            for (int c = 0; c < claimants.Count; c++)
            {
                var claimant = claimants[c];
                if (claimant.CheckedAt == _claimChecked) continue;
                claimant.CheckedAt = _claimChecked;
                // A claim that follows a sample reading's memory is known only once its binding has read this event:
                // the actions below it are evaluated at every event on what it reads.
                if (claimant.FollowsMemory)
                {
                    foreach (var dependent in claimant.Dependents) AddAffected(dependent);
                    continue;
                }
                // Otherwise only the actions below whose input claimed from above changes with this event: an action
                // evaluated at an event that changes nothing it sees would end a one-shot or split its time there instead
                // of at the frame.
                var dependents = claimant.Dependents;
                for (int d = 0; d < dependents.Length; d++)
                    if (dependents[d].AffectedAt != _affectedAt && HiddenChanges(dependents[d])) AddAffected(dependents[d]);
            }
        }
    }

    /// <summary>
    /// Tests: at an event, every action whose input claimed from above (on any channel it reads, any device) differs
    /// before and after, found by asking every one (what the claimants' Dependents narrow down).
    /// </summary>
    [IgnoreMember]
    private void AddEveryActionWhoseClaimsChange()
    {
        foreach (var program in _planActions)
            if (HiddenChanges(program)) AddAffected(program);
        // A claim following a sample reading's memory is known only once its binding has read this event: as above.
        for (int i = 0; i < _stepKeys.Count; i++)
        {
            if (!_conditionalByChannel.TryGetValue(ClaimChannel(_stepKeys[i]), out var claimants)) continue;
            foreach (var claimant in claimants)
                if (claimant.FollowsMemory)
                    foreach (var dependent in claimant.Dependents) AddAffected(dependent);
        }
    }

    /// <summary>Whether the input claimed from above that an action reads (any channel, any device) differs before and after the event.</summary>
    [IgnoreMember]
    private bool HiddenChanges(ActionProgram program)
    {
        var after = _claimedAfter;
        var before = _claimedBefore;
        after.Clear();
        before.Clear();
        HiddenFrom(program, after);
        Raw.ObserveBefore();
        HiddenFrom(program, before);
        Raw.ObserveStep();
        bool changed = !System.Runtime.InteropServices.CollectionsMarshal.AsSpan(after).SequenceEqual(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(before));
        after.Clear();
        before.Clear();
        return changed;
    }

    /// <summary>The exact channels an action reads that are claimed from above now, binding by binding (on any device: device by device).</summary>
    [IgnoreMember]
    private void HiddenFrom(ActionProgram program, List<SourceKey> into)
    {
        foreach (var binding in program.Bindings)
        {
            if (!binding.ClaimAbove) continue;
            foreach (var key in binding.Keys)
            {
                var physical = Raw.PhysicalOf(key);
                if (!physical.IsPerDevice || physical.Device != SourceKey.AnyDevice)
                {
                    if (ClaimedAbove(binding.Entry.Rank, physical)) into.Add(physical);
                    continue;
                }
                var devices = Raw.DeviceList(physical.Kind);
                for (int n = 0; n < devices.Count; n++)
                {
                    var exact = physical with { Device = devices[n] };
                    if (ClaimedAbove(binding.Entry.Rank, exact)) into.Add(exact);
                }
            }
        }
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
        if (!_claimsByChannel.TryGetValue(channel, out var refs) || refs[0].Rank >= rank) return -1;
        // A binding whose stages fail claims from its own memory of what it held (KeepOnlyHeldClaims): asked afresh.
        if (!UseClaimCache || _failingStages != 0) return RawInUse(key) ? ClaimingRankFrom(refs, 0, rank, key) : -1;
        int found = CachedClaimingRank(refs, rank, key);
        if (VerifyClaimCache)
        {
            int fresh = RawInUse(key) ? ClaimingRankFrom(refs, 0, rank, key) : -1;
            if (fresh != found)
                throw new InvalidOperationException($"[GodotEnhancedInput] The claim kept for {key} from above rank {rank} is {found}, worked out afresh {fresh}.");
        }
        return found;
    }

    /// <summary>The first claim among a channel's leaves, from <paramref name="from"/> on, above <paramref name="rank"/> (the channel in use).</summary>
    [IgnoreMember]
    private int ClaimingRankFrom(ClaimList refs, int from, int rank, in SourceKey key)
    {
        for (int i = from; i < refs.Count; i++)
        {
            var claim = refs[i];
            if (claim.Rank >= rank) break;
            if (Claims(claim, key)) return claim.Rank;
        }
        return -1;
    }

    // Claims are asked for many times in a step with nothing they read changed in between: every binding below a claim
    // asks for each channel it reads at each evaluation, and every masked read asks again. What a channel's leaves claim
    // depends only on the input as the step sees it (RawInputState.Version and View), on which claimants run and what
    // each context ignores (_maskVersion), on the claimants themselves (_claimBuild) and on whether InputMap actions are
    // polled. An answer is kept on the channel's slot for the device while all of them stay the same, and is worked out
    // again as soon as one changes. What may change with none of them is never kept (Volatile, _claimVolatile): an
    // InputMap action read live from Godot, a device's kind of controller, the memory a sample reading follows.
    // Leaves are asked in priority order as the uncached loop asks them, one more only when a lower context needs it,
    // so the claimants asked are the ones the loop would ask; Claims does not depend on the rank asked from.

    /// <summary>
    /// Tests and diagnostics: off works every claim out afresh at each ask (the reference the kept answers are tested
    /// against); <see cref="VerifyClaimCache"/> works it out afresh too and throws where the two differ.
    /// </summary>
    [IgnoreMember]
    internal bool UseClaimCache = true;

    [IgnoreMember]
    internal bool VerifyClaimCache = VerifyClaimCacheByDefault;

    /// <summary>Tests: <see cref="VerifyClaimCache"/> for every player made from now on.</summary>
    [IgnoreMember]
    internal static bool VerifyClaimCacheByDefault;

    [IgnoreMember]
    private int _claimBuild;

    // Set by what a claim reads that no version counts (see above), while a claim is worked out.
    [IgnoreMember]
    private bool _claimVolatile;

    /// <summary>A channel's claim leaves (physical, on any device), highest priority first, with what was found of them per device.</summary>
    private sealed class ClaimList : List<ClaimRef>
    {
        private ClaimSlot _anyDevice;
        private ClaimSlot[] _byDevice;
        private Dictionary<int, ClaimSlot> _farDevices;

        public ClaimList() : base(2) { }

        public ClaimSlot SlotOf(int device)
        {
            if (device < 0) return _anyDevice ??= new ClaimSlot();
            if (device < 64)
            {
                if (_byDevice == null || _byDevice.Length <= device) System.Array.Resize(ref _byDevice, System.Math.Max(4, System.Math.Min(64, device * 2 + 2)));
                return _byDevice[device] ??= new ClaimSlot();
            }
            _farDevices ??= new Dictionary<int, ClaimSlot>();
            if (!_farDevices.TryGetValue(device, out var slot)) _farDevices[device] = slot = new ClaimSlot();
            return slot;
        }
    }

    /// <summary>What a channel's leaves claim on one device, for one view of the input and one set of claims.</summary>
    private sealed class ClaimSlot
    {
        public ulong Version = ulong.MaxValue, Mask;
        public long View;
        public int Build;
        public bool Volatile;   // depends on something no version counts: worked out afresh at each ask
        public sbyte InUse;     // −1 not known yet
        public int Asked;       // how many leaves were asked (each claimed nothing, but the one at First)
        public int First;       // the leaf that claims it, or −1 when none of the ones asked does
    }

    [IgnoreMember]
    private int ClaimBuildStamp => _claimBuild * 2 + (PollInputMap && _replay == null ? 1 : 0);

    [IgnoreMember]
    private bool IsCurrent(ClaimSlot slot)
        => slot.Version == Raw.Version && slot.View == Raw.View && slot.Mask == _maskVersion && slot.Build == ClaimBuildStamp;

    [IgnoreMember]
    private int CachedClaimingRank(ClaimList refs, int rank, in SourceKey key)
    {
        var slot = refs.SlotOf(key.Device);
        if (!IsCurrent(slot))
        {
            slot.Version = Raw.Version;
            slot.View = Raw.View;
            slot.Mask = _maskVersion;
            slot.Build = ClaimBuildStamp;
            slot.Volatile = false;
            slot.InUse = -1;
            slot.Asked = 0;
            slot.First = -1;
        }
        if (slot.Volatile) return RawInUse(key) ? ClaimingRankFrom(refs, 0, rank, key) : -1;

        bool outer = _claimVolatile;
        try
        {
            if (slot.InUse < 0)
            {
                _claimVolatile = false;
                bool inUse = RawInUse(key);
                if (_claimVolatile || !IsCurrent(slot))
                {
                    slot.Volatile |= _claimVolatile;
                    return inUse ? ClaimingRankFrom(refs, 0, rank, key) : -1;
                }
                slot.InUse = inUse ? (sbyte)1 : (sbyte)0;
            }
            if (slot.InUse == 0) return -1;
            if (slot.First >= 0) return refs[slot.First].Rank < rank ? refs[slot.First].Rank : -1;
            for (int i = slot.Asked; i < refs.Count; i++)
            {
                var claim = refs[i];
                if (claim.Rank >= rank) return -1;
                _claimVolatile = false;
                bool claims = Claims(claim, key);
                // A lower context asking for the same channel inside Claims asks only from above this leaf's rank, so
                // never past it: Asked is still i.
                if (_claimVolatile || !IsCurrent(slot) || slot.Asked != i)
                {
                    slot.Volatile |= _claimVolatile;
                    return claims ? claim.Rank : ClaimingRankFrom(refs, i + 1, rank, key);
                }
                slot.Asked = i + 1;
                if (claims)
                {
                    slot.First = i;
                    return claim.Rank;
                }
            }
            return -1;
        }
        finally
        {
            _claimVolatile |= outer;
        }
    }

    /// <summary>Whether a claimant's leaf claims a channel (physical, exact, in use) now.</summary>
    [IgnoreMember]
    private bool Claims(in ClaimRef claim, in SourceKey key)
    {
        var claimant = claim.Claimant;
        if (!claimant.Eligible) return false;
        // A binding whose stages fail takes no new input: it claims only what it held when they started failing, for as
        // long as that is held (KeepOnlyHeldClaims), on the device or finger it was claimed on then.
        bool failing = _failingStages != 0 && MemoryOf(claimant.Binding) is { ClaimsOnlyHeld: true };
        if (failing && !MemoryOf(claimant.Binding).HeldClaims.Contains(key)) return false;
        var program = claimant.Program;
        int at = claim.Node;
        var node = program[at];
        var own = Raw.PhysicalOf(node.Key);
        if (own.IsPerDevice && own.Device != SourceKey.AnyDevice && own.Device != key.Device) return false;
        if (!Visible(claimant, key, node.Test, ownView: false)) return false;
        int parent = claimant.Parent[at];
        if (node.SelectsDevice && !failing)
        {
            int device = SelectedDevice(claimant, parent >= 0 && program[parent].Op == ClaimOp.Unit ? parent : at);
            if (device != InputSource.EveryDevice && device != key.Device) return false;
        }
        if (claimant.HasAllOf)
            for (int up = parent; up >= 0; up = claimant.Parent[up])
                if (program[up].Op == ClaimOp.AllOf && !InUse(claimant, up)) return false;
        return true;
    }

    /// <summary>A compiled binding's memory, when it has one of its own (null before it was first evaluated).</summary>
    [IgnoreMember]
    private static BindingMemory MemoryOf(CompiledBinding binding)
    {
        var memories = binding.Entry.Memories;
        var own = binding.Index < memories.Length ? memories[binding.Index] : null;
        return own != null && ReferenceEquals(own.Binding, binding.Binding) && ReferenceEquals(own.Source, binding.Source) ? own : null;
    }

    /// <summary>
    /// A consuming binding refused because one of its stages failed (not cut for its nesting, which claims as before): it
    /// keeps the claims it had before the failure, on the input in use then and still in use, and takes no new one
    /// (owner decision D8 of the Step 7 closure). At the first refusal of a failure, what it claims now and was in use
    /// before this step is kept; at the next ones, what was let go since (released, lost, disconnected) is dropped, so a
    /// press made again within the failure is the lower contexts' own. Over when the binding evaluates whole
    /// (StageEvaluated) or leaves the plan; while it is hidden it keeps nothing.
    /// </summary>
    [IgnoreMember]
    private void KeepOnlyHeldClaims(CompiledBinding compiled)
    {
        if (compiled.Claimant is not { } claimant || MemoryOf(compiled) is not { } memory) return;
        var held = memory.HeldClaims ??= new List<SourceKey>(2);
        if (memory.ClaimsOnlyHeld)
        {
            ForgetReleasedClaims(compiled);
            return;
        }
        held.Clear();
        var program = claimant.Program;
        for (int at = 0; at < program.Length; at++)
        {
            if (program[at].Op != ClaimOp.Leaf) continue;
            var claim = new ClaimRef(claimant, at, claimant.Rank);
            var own = Raw.PhysicalOf(program[at].Key);
            if (!own.IsPerDevice || own.Device != SourceKey.AnyDevice)
            {
                KeepIfHeldBefore(claim, own, held, memory.Held);
                continue;
            }
            var devices = Raw.DeviceList(own.Kind);
            for (int n = 0; n < devices.Count; n++) KeepIfHeldBefore(claim, own with { Device = devices[n] }, held, memory.Held);
        }
        memory.ClaimsOnlyHeld = true;
    }

    // Drops what a failing binding kept and is no longer in use (released, lost, disconnected): a press made again within
    // the failure is the lower contexts' own. A failing binding is evaluated (refused) every step: only built-in stages
    // let an action settle at rest (CanSettleBinding), and a binding fails only through a project's stage.
    [IgnoreMember]
    private void ForgetReleasedClaims(CompiledBinding compiled)
    {
        if (MemoryOf(compiled) is not { ClaimsOnlyHeld: true, HeldClaims: { Count: > 0 } held }) return;
        for (int i = held.Count - 1; i >= 0; i--)
        {
            var key = held[i];
            if (RawInUse(key)) continue;
            held.RemoveAt(i);
            // The bindings below it may sleep hidden under the claim (SettledSuppressed), with nothing waking them when
            // input without an event of its own is let go: they are woken, so they see it at rest and a press again is one.
            if (_sleepingPrograms == 0 || !_claimReaders.TryGetValue(ClaimChannel(key), out var below)) continue;
            foreach (var reader in below)
                if (reader.Entry.Rank > compiled.Entry.Rank && _programs.TryGetValue(reader.Action, out var program) && program.SettledSuppressed)
                    WakeFinalProgram(program);
        }
    }

    // A channel (exact) the binding claims now, kept if it was in use before this step: one that went down with this
    // step's change is new input, never the failing binding's. An InputMap action polled live has no earlier reading:
    // its poll counts as in use before only if the binding gave input when it was last evaluated (bindingHeld).
    [IgnoreMember]
    private void KeepIfHeldBefore(in ClaimRef claim, in SourceKey key, List<SourceKey> held, bool bindingHeld)
    {
        if (held.Contains(key) || !RawInUse(key) || !Claims(claim, key)) return;
        long view = Raw.PeekBefore();
        bool before;
        try { before = PolledLive(key) && !bindingHeld ? Raw.Read(key, null) != Vector4.Zero : RawInUse(key); }
        finally { Raw.EndPeekBefore(view); }
        if (before) held.Add(key);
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
        if (binding.Controllers != ControllerFamilies.None && key.Device >= 0 && IsControllerKey(key))
        {
            _claimVolatile = true;   // a device's kind can change with no input (CachedClaimingRank)
            if (!ControllerSets.Allows(binding.Controllers, ControllerFamilyOf(key))) return false;
        }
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
                if (!node.SelectsDevice) return Visible(claimant, own, node.Test, ownView: true);
                // On any device: the device its reading takes (or, summed, any).
                int parent = claimant.Parent[at];
                int device = SelectedDevice(claimant, parent >= 0 && program[parent].Op == ClaimOp.Unit ? parent : at);
                if (device >= 0) return Visible(claimant, own with { Device = device }, node.Test, ownView: true);
                if (device != InputSource.EveryDevice) return false;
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
    /// The device or finger a claimant's input on any device takes (a leaf, or a unit read as one sample): asked of the
    /// source itself, through the claimant's own view of the input (what is hidden from its context, its controllers),
    /// so it is the device its reading takes, by the same code (<see cref="InputSource.ReadingDevice"/>). A sample
    /// reading's followed device or finger is the binding's own memory of it, read but not changed.
    /// <see cref="InputSource.EveryDevice"/> for a reading that sums them; −1 when none.
    /// </summary>
    [IgnoreMember]
    private int SelectedDevice(Claimant claimant, int at)
    {
        var node = claimant.Program[at];
        var source = node.Source;
        if (source == null) return SourceKey.AnyDevice;
        var binding = claimant.Binding;
        StructuredReadMemory memory = null;
        if (node.Sample)
        {
            _claimVolatile = true;   // follows the binding's memory, which changes as it reads (CachedClaimingRank)
            var memories = binding.Entry.Memories;
            var own = binding.Index < memories.Length ? memories[binding.Index] : null;
            memory = (own != null && ReferenceEquals(own.Binding, binding.Binding) && ReferenceEquals(own.Source, binding.Source) ? own.Structured : null) ?? (claimant.PeekMemory ??= new StructuredReadMemory());
        }
        var (entry, controllers, keys) = (_readEntry, _readControllers, _readKeys);
        BeginBindingRead(binding);
        try
        {
            return source.ReadingDevice(this, node.Sample, memory);
        }
        finally
        {
            _readEntry = entry;
            _readControllers = controllers;
            _readKeys = keys;
        }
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
