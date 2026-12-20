using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

internal partial class InputPlayer
{
    /// <summary>Raised when the profile changes what a rebindable binding reads.</summary>
    [Signal] public delegate void BindingsChangedEventHandler();

    /// <summary>
    /// Raised when a capture bound a press to a slot: after the rebind was tried (the slot already reads it, unless the
    /// conflict policy refused it) and just before <see cref="RebindCompleted"/>.
    /// </summary>
    [Signal] public delegate void RebindCapturedEventHandler(string rebindId, InputSource source);

    /// <summary>Raised when a capture ended without a press, with the status it ended with (the capture's handle already reads it).</summary>
    [Signal] public delegate void RebindCaptureCanceledEventHandler(string rebindId, RebindCaptureStatus reason);

    /// <summary>Raised after every rebind (by code or by capture) with its full result.</summary>
    public event Action<RebindResult> RebindCompleted;

    private InputProfile _profile;
    private Action _profileChanged;
    private readonly List<EnhancedInputMappingContext> _rebindContexts = new();
    [IgnoreMember]
    private string _captureId;
    private CaptureOptions _captureOptions;
    // The controllers the slot's mappings are limited to (none: any): a capture takes only their pads' input.
    [IgnoreMember]
    private ControllerFamilies _captureControllers;

    /// <summary>The player's rebinding choices. Never null; assigning one applies it from the next tick.</summary>
    public InputProfile Profile
    {
        get
        {
            if (_profile == null)
            {
                // Created quietly: nothing changed from the bindings' point of view.
                AttachProfile(new InputProfile());
            }
            return _profile;
        }
        set
        {
            DetachProfile();
            var replaced = _profile;
            AttachProfile(value ?? new InputProfile());
            if (replaced != null && !ReferenceEquals(replaced, _profile)) ProfileReplaced?.Invoke();
            // Overrides saved under former rebind ids move to the current ids now (that raises Changed once).
            if (!MigrateFormerRebindIds(GetKnownContexts())) OnProfileChanged();
        }
    }

    // Another profile took the place of the one the player had (a load, an assignment): a rebinding session on the old
    // one ends.
    internal event Action ProfileReplaced;

    private void AttachProfile(InputProfile profile)
    {
        _profile = profile;
        // Profiles can outlive the Godot node and be shared by several runtimes. The runtime listens among the plugin's
        // own listeners (ChangedFirst), ahead of the game's Changed handlers, so one of those that throws does not keep
        // it from rebuilding its bindings.
        var owner = new WeakReference<InputPlayer>(this);
        Action changed = null;
        changed = () =>
        {
            if (owner.TryGetTarget(out var player) && IsInstanceValid(player)) player.OnProfileChanged();
            else profile.ChangedFirst -= changed;
        };
        _profileChanged = changed;
        profile.ChangedFirst += changed;
    }

    // Stops listening to the profile: when another takes its place, and when the runtime is freed (a closed user).
    [IgnoreMember]
    private void DetachProfile()
    {
        if (_profile != null && _profileChanged != null) _profile.ChangedFirst -= _profileChanged;
        _profileChanged = null;
    }

    [IgnoreMember]
    private void OnProfileChanged()
    {
        _planDirty = true;
        InvalidatePrompts();
        _planChangeReason = InputEndReason.BindingChanged;
        EmitSignal(SignalName.BindingsChanged);
        ApplyProfileLayout();
    }

    /// <summary>The default file for this player's profile.</summary>
    [IgnoreMember]
    public string DefaultProfilePath => $"user://input/{ProfileId}.json";

    [IgnoreMember]
    private string _profileId;

    /// <summary>
    /// A stable id for this player's saved profile (default <c>player_&lt;n&gt;</c>, given when the player
    /// is created and never changed by re-indexing). Set it to tie a profile to a user or save slot.
    /// </summary>
    [IgnoreMember]
    public string ProfileId
    {
        get => string.IsNullOrEmpty(_profileId) ? $"player_{PlayerIndex}" : _profileId;
        set => _profileId = value;
    }

    /// <summary>The profile id was made from the user's slot (none was given): it is not the same from one run to the next.</summary>
    [IgnoreMember]
    internal bool ProfileIdGenerated { get; set; }

    [IgnoreMember]
    private bool _warnedGeneratedProfileId;

    /// <summary>How the last load went, and what it warned about (entries skipped, why nothing loaded).</summary>
    [IgnoreMember]
    internal ProfileLoadStatus LastProfileLoadStatus { get; private set; }

    internal IReadOnlyList<string> LastProfileLoadWarnings { get; private set; } = System.Array.Empty<string>();

    /// <summary>Saves the profile (to <see cref="DefaultProfilePath"/> when no path is given).</summary>
    [IgnoreMember]
    public Error SaveProfile(string path = null)
    {
        if (path == null) WarnIfProfileIdGenerated();
        return Profile.Save(path ?? DefaultProfilePath);
    }

    // Saving under a made-up id stores rebinds a later run will not find: said once per user.
    [IgnoreMember]
    private void WarnIfProfileIdGenerated()
    {
        if (!ProfileIdGenerated || _warnedGeneratedProfileId) return;
        _warnedGeneratedProfileId = true;
        GD.PushWarning($"[GodotEnhancedInput] Saving the input profile under the id \"{ProfileId}\", which was made from the user's slot: "
                       + "a later run may give it to another user, or none. Give users a stable InputUserOptions.ProfileId "
                       + "(InputUserNode.ProfileId) to keep their rebinds.");
    }

    /// <summary>
    /// Loads a profile (null: <see cref="DefaultProfilePath"/>) and uses it. Anything but <see cref="ProfileLoadStatus.Loaded"/>
    /// keeps the current one; a blank path (empty or only white space) is <see cref="ProfileLoadStatus.InvalidName"/>, as
    /// saving to one is <see cref="Error.InvalidParameter"/>.
    /// </summary>
    [IgnoreMember]
    public ProfileLoadStatus LoadProfile(string path = null)
    {
        var warnings = new List<string>();
        var loaded = InputProfile.Load(path ?? DefaultProfilePath, warnings, out var status);
        LastProfileLoadStatus = status;
        LastProfileLoadWarnings = warnings.AsReadOnly();   // this load's, kept as they were (a later load does not change them)
        if (loaded != null) Profile = loaded;
        return status;
    }

    /// <summary>
    /// The source a binding reads for this player: the profile's override for its rebind id (or for one
    /// of its former ids), else what it reads in the player's layout (<see cref="Layout"/>), else the binding's own
    /// source. Reading never changes the profile: an override saved under a former id is moved to the current id
    /// when the profile and the binding's context meet (the profile given to the player, the context activated or
    /// registered for rebinding, or its layout selected), and the profile raises <see cref="InputProfile.Changed"/> then.
    /// <paramref name="context"/> is the context the binding is read in; only the layout's overrides for that context apply. A null context means the first of the player's known contexts (<see cref="GetKnownContexts"/>) that holds the binding.
    /// </summary>
    /// <remarks>
    /// The source as the runtime holds it, read without allocating: when it is the profile's override it is the stored
    /// object itself, so it never leaves the runtime as it is. A public read goes through
    /// <see cref="GetEffectiveSource(ActionBinding, EnhancedInputMappingContext, out bool)"/> and <see cref="HandOut"/>.
    /// </remarks>
    [IgnoreMember]
    public InputSource GetEffectiveSource(ActionBinding binding, EnhancedInputMappingContext context = null)
        => GetEffectiveSource(binding, context, out _);

    /// <summary>
    /// <see cref="GetEffectiveSource(ActionBinding, EnhancedInputMappingContext)"/>, saying whether the source is the
    /// profile's override (<paramref name="fromProfile"/>; then the binding is rebound, and a null source is a cleared slot).
    /// </summary>
    [IgnoreMember]
    internal InputSource GetEffectiveSource(ActionBinding binding, EnhancedInputMappingContext context, out bool fromProfile)
    {
        fromProfile = false;
        return binding == null ? null : EffectiveSource(ResolveBinding(binding, context), out fromProfile);
    }

    // The one resolver of what a binding reads: the profile's override for the binding's slot (as the layout has it in
    // the binding's context), else the source the layout gives the binding there. The reference itself, for the runtime:
    // fromProfile marks the profile's stored override, which leaves the runtime only through HandOut.
    private InputSource EffectiveSource(in ResolvedBinding binding, out bool fromProfile)
    {
        InputSource source = null;
        fromProfile = !string.IsNullOrEmpty(binding.RebindId) && TryGetProfileOverride(binding.Binding, binding.RebindId, out source);
        return fromProfile ? source : binding.Source;
    }

    /// <summary>
    /// A binding fully resolved for this player: <see cref="ResolveBinding"/> (the layout, its parents, the binding), then
    /// the profile's override for its slot. A rebound binding has <see cref="ResolvedBinding.IsRebound"/>, the override as
    /// its source (a copy, see <see cref="HandOut"/>) and no prompt glyph (prompts show the rebound input's own).
    /// </summary>
    public ResolvedBinding ResolveEffectiveBinding(ActionBinding binding, EnhancedInputMappingContext context = null)
    {
        var resolved = ResolveBinding(binding, context);
        if (binding == null) return resolved;
        var source = EffectiveSource(resolved, out bool rebound);
        return rebound ? resolved with { Source = HandOut(source, true), AuthoredSource = resolved.Source, PromptGlyph = null, IsRebound = true } : resolved;
    }

    /// <summary>
    /// The one boundary for a source leaving the runtime through a public API (a slot, a conflict, a prompt, an effective
    /// source or binding): a profile's override is handed out as a deep copy, so game code changes it only through the
    /// profile (or a rebind), which raises <see cref="InputProfile.Changed"/> and rebuilds the bindings. A source the game
    /// authored (a binding's, a layout's) is its own resource and is handed out as it is: game code already holds it,
    /// edits it in place by design (seen at the next tick), and prompts recognise it by reference
    /// (<see cref="PromptIconSet.GetIcon(ActionPrompt)"/>). Only a profile's source is copied, so a read that finds no
    /// rebind allocates nothing.
    /// </summary>
    [IgnoreMember]
    internal static InputSource HandOut(InputSource source, bool fromProfile)
        => fromProfile && source != null ? (InputSource)source.Duplicate(true) : source;

    // The profile's override for the binding's slot, or for one of its former ids (they belong to the binding's own
    // slot, not to one a layout gives it), read as it is.
    private bool TryGetProfileOverride(ActionBinding binding, string rebindId, out InputSource source)
    {
        var profile = Profile;
        if (profile.TryPeekOverride(rebindId, out source)) return true;
        var former = binding.RebindFormerIds;
        if (former != null && former.Length > 0 && rebindId == binding.RebindId)
            foreach (var old in former)
                if (profile.TryPeekOverride(old, out source)) return true;
        source = null;
        return false;
    }

    /// <summary>
    /// Moves the profile's overrides saved under a binding's former rebind ids to its current id, for the bindings of
    /// <paramref name="contexts"/>. True when something moved; the profile then raises <see cref="InputProfile.Changed"/>
    /// once (and this player its <see cref="BindingsChanged"/>).
    /// </summary>
    private bool MigrateFormerRebindIds(IEnumerable<EnhancedInputMappingContext> contexts)
    {
        var profile = _profile;
        if (profile == null || profile.Count == 0) return false;
        bool moved = false;
        foreach (var context in contexts)
        {
            if (context == null) continue;
            foreach (var binding in context.BindingList.Items) Move(binding);
            if (_layout != null)
                foreach (var binding in _layout.AddedBindings(context)) Move(binding);
        }
        if (moved) profile.NotifyChanged();
        return moved;

        void Move(ActionBinding binding)
        {
            if (binding == null || string.IsNullOrEmpty(binding.RebindId) || binding.RebindFormerIds is not { Length: > 0 } former) return;
            foreach (var old in former) moved |= profile.Migrate(old, binding.RebindId);
        }
    }

    // ------------------------------------------------------------------
    //  Slots
    // ------------------------------------------------------------------

    /// <summary>
    /// Makes a context's rebindable bindings appear in <see cref="GetRebindSlots"/> even while it is not
    /// active (e.g. gameplay bindings listed in a menu).
    /// </summary>
    [IgnoreMember]
    public void RegisterRebindContext(EnhancedInputMappingContext context)
    {
        if (context == null || _rebindContexts.Contains(context)) return;
        _rebindContexts.Add(context);
        MigrateFormerRebindIds(new[] { context });
    }

    /// <summary>Stops listing a context registered with <see cref="RegisterRebindContext"/>.</summary>
    [IgnoreMember]
    public void UnregisterRebindContext(EnhancedInputMappingContext context) => _rebindContexts.Remove(context);

    /// <summary>The active contexts (by priority) followed by the registered ones, without duplicates.</summary>
    public List<EnhancedInputMappingContext> GetKnownContexts()
    {
        var known = GetContexts();
        foreach (var context in _rebindContexts)
            if (!known.Contains(context)) known.Add(context);
        return known;
    }

    /// <summary>Every rebindable slot in the known contexts, in the order they are first found.</summary>
    public List<RebindSlot> GetRebindSlots()
    {
        var slots = new List<RebindSlot>();
        var byId = new System.Collections.Generic.Dictionary<string, RebindSlot>(StringComparer.Ordinal);
        foreach (var (context, binding, rebindId) in BindingsOf(GetKnownContexts()))
        {
            if (string.IsNullOrEmpty(rebindId)) continue;
            if (!byId.TryGetValue(rebindId, out var slot))
            {
                // A slot shows the profile's override as a copy: game code changes it through a rebind, never in place.
                var current = HandOut(GetEffectiveSource(binding, context, out bool overridden), overridden);
                slot = new RebindSlot(rebindId)
                {
                    DisplayName = string.IsNullOrEmpty(binding.RebindDisplayName) ? binding.Action?.GetDisplayName() ?? rebindId : binding.RebindDisplayName,
                    Category = binding.RebindCategory ?? string.Empty,
                    Action = binding.Action,
                    DefaultSource = LayoutSource(binding, context),   // the layout's input: resetting a rebind goes back to it
                    CurrentSource = current,
                    IsOverridden = overridden,
                };
                byId[rebindId] = slot;
                slots.Add(slot);
            }
            slot._bindings.Add((context, binding));
        }
        return slots;
    }

    // The bindings of the contexts as GetBindings gives them (null ones skipped), in order, with their effective rebind ids
    // (empty: not rebindable).
    private IEnumerable<(EnhancedInputMappingContext Context, ActionBinding Binding, string RebindId)> BindingsOf(List<EnhancedInputMappingContext> contexts)
    {
        foreach (var context in contexts)
            foreach (var binding in GetBindings(context))
                if (binding != null) yield return (context, binding, GetEffectiveRebindId(binding, context));
    }

    /// <summary>The slot with an id, or null.</summary>
    public RebindSlot GetRebindSlot(string id)
    {
        foreach (var slot in GetRebindSlots())
            if (slot.Id == id) return slot;
        return null;
    }

    // ------------------------------------------------------------------
    //  Conflicts and rebinding
    // ------------------------------------------------------------------

    /// <summary>
    /// Bindings, other than those of slot <paramref name="id"/>, whose current source conflicts with
    /// <paramref name="source"/>: the same input, or one press that fires both. A chord's main input is its last part:
    /// S and Ctrl + S conflict (pressing Ctrl + S fires S too), and so do Ctrl + S and Ctrl + Shift + S; Ctrl alone and
    /// Ctrl + S do not (Ctrl is only the chord's modifier), nor do Ctrl + S and Shift + S. Rebindable bindings are
    /// reported once per id.
    /// </summary>
    public List<RebindConflict> FindConflicts(string id, InputSource source, ConflictScope scope = ConflictScope.SameContext)
    {
        var conflicts = new List<RebindConflict>();
        if (source == null || source.Kind == SourceKind.None) return conflicts;

        var known = GetKnownContexts();
        var contexts = known;
        if (scope == ConflictScope.SameContext)
        {
            contexts = new List<EnhancedInputMappingContext>();
            foreach (var (context, _, rebindId) in BindingsOf(known))
                if (rebindId == id && !contexts.Contains(context)) contexts.Add(context);
        }

        var reportedIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (context, binding, rebindId) in BindingsOf(contexts))
        {
            if (binding.Action == null) continue;
            bool rebindable = !string.IsNullOrEmpty(rebindId);
            if (rebindable && (rebindId == id || reportedIds.Contains(rebindId))) continue;
            var current = GetEffectiveSource(binding, context, out bool fromProfile);
            if (!InputSource.Conflicts(current, source)) continue;
            if (rebindable) reportedIds.Add(rebindId);
            // A conflict leaves the runtime (FindConflicts, RebindResult.Conflicts): a profile's override as a copy.
            conflicts.Add(new RebindConflict(context, binding, HandOut(current, fromProfile), rebindId));
        }
        return conflicts;
    }

    /// <summary>
    /// Gives slot <paramref name="id"/> a new source (null or a <see cref="SourceKind.None"/> source clears it),
    /// handling conflicts by <paramref name="policy"/>. Assigning the slot's default source removes the
    /// override. All changes (including a swap or clearing other slots) reach listeners as one change.
    /// If a source cannot be stored, returns a failed result before changing any slot. Takes effect from the next tick.
    /// </summary>
    public RebindResult Rebind(string id, InputSource source, RebindConflictPolicy policy = RebindConflictPolicy.Allow, ConflictScope scope = ConflictScope.SameContext)
        => Rebind(id, source, policy, scope, partBefore: null, partAfter: null);

    // A whole rebind (no part), or one part's (partBefore and partAfter: the part the slot had and gets). A part rebind
    // is judged by the part it changes: its conflicts are the new part's, not those the slot's other parts already
    // had, and a swap gives the other slot the old part, not the whole old source.
    private RebindResult Rebind(string id, InputSource source, RebindConflictPolicy policy, ConflictScope scope, InputSource partBefore, InputSource partAfter)
    {
        var result = new RebindResult(id) { Source = source };
        var slot = GetRebindSlot(id);
        if (slot == null)
            return FailRebind(result, $"no rebindable binding with id '{id}' in the player's contexts");

        result.PreviousSource = slot.CurrentSource;
        if (InputSource.WhyUnsaveable(source) is { } reason)
            return FailRebind(result, $"cannot rebind '{id}': {reason}");

        bool isPart = partAfter != null;
        var taken = isPart ? partAfter : source;
        result.Conflicts.AddRange(FindConflicts(id, taken, scope));

        if (policy == RebindConflictPolicy.Reject && result.Conflicts.Count > 0)
            return FailRebind(result, "the input is already used");

        RebindSlot swapTarget = null;
        InputSource swapped = null;
        if (policy == RebindConflictPolicy.Swap)
        {
            var conflict = result.Conflicts.Find(candidate => candidate.RebindId != null);
            if (conflict.RebindId != null) swapTarget = GetRebindSlot(conflict.RebindId);
            if (swapTarget != null)
            {
                swapped = SwappedInto(swapTarget.CurrentSource, taken, isPart ? partBefore : result.PreviousSource);
                if (InputSource.WhyUnsaveable(swapped) is { } swapReason)
                    return FailRebind(result, $"cannot move the old input to '{swapTarget.Id}': {swapReason}");
            }
        }

        Profile.Batch(() =>
        {
            SetSlotSource(slot, source);
            if (swapTarget != null)
            {
                SetSlotSource(swapTarget, swapped);
                result.ChangedSlots.Add(swapTarget.Id);
            }
            if (policy == RebindConflictPolicy.ClearOthers)
                foreach (var conflict in result.Conflicts)
                {
                    if (conflict.RebindId == null) continue;
                    Profile.SetOverride(conflict.RebindId, null);
                    result.ChangedSlots.Add(conflict.RebindId);
                }
        });

        result.Applied = true;
        RaiseRebindCompleted(result);
        return result;
    }

    // What a swap leaves the other slot: the input given back in place of the part of its source that the new input
    // takes (a four-key composite keeps its other keys), or in place of its whole source when that has no parts, no
    // part conflicts with it, or what is given back has parts of its own.
    [IgnoreMember]
    private static InputSource SwappedInto(InputSource target, InputSource taken, InputSource givenBack)
    {
        if (target == null || target.Kind is not (SourceKind.KeyAxis1D or SourceKind.KeyAxis2D or SourceKind.Composite)
            || givenBack == null || givenBack.GetParts().Count != 1 || !ReferenceEquals(givenBack.GetParts()[0], givenBack))
            return givenBack;
        var parts = target.GetParts();
        for (int i = 0; i < parts.Count; i++)
            if (InputSource.Conflicts(parts[i], taken)) return target.WithPart(i, givenBack);
        return givenBack;
    }

    private RebindResult FailRebind(RebindResult result, string reason)
    {
        result.FailureReason = reason;
        RaiseRebindCompleted(result);
        return result;
    }

    // The capture whose rebind is running: reported as captured once the rebind is made (or refused), before it
    // completes, so a RebindCaptured handler reads the slot as it is now, the handle its result, and an open session
    // already has the step.
    private (string Id, InputSource Source, RebindCapture Handle)? _capturedPending;

    private void RaiseRebindCompleted(RebindResult result)
    {
        RaiseCapturedPending(result);
        RebindCompleted?.Invoke(result);
    }

    private void RaiseCapturedPending(RebindResult result)
    {
        if (_capturedPending is not { } captured) return;
        _capturedPending = null;
        captured.Handle?.SetResult(result);
        EmitSignal(SignalName.RebindCaptured, captured.Id, captured.Source);
    }

    /// <summary>
    /// Rebinds one part of a slot whose source is made of parts — one key of a four-key composite, one
    /// part of a composite source — keeping the other parts (see <see cref="InputSource.GetParts"/>).
    /// </summary>
    public RebindResult RebindPart(string id, int part, InputSource source, RebindConflictPolicy policy = RebindConflictPolicy.Allow, ConflictScope scope = ConflictScope.SameContext)
    {
        var slot = GetRebindSlot(id);
        var current = slot?.CurrentSource ?? slot?.DefaultSource;
        if (current == null || part < 0 || part >= current.GetParts().Count)
        {
            var failed = new RebindResult(id) { Source = source, FailureReason = $"slot '{id}' has no part {part}" };
            RaiseRebindCompleted(failed);
            return failed;
        }
        return Rebind(id, current.WithPart(part, source), policy, scope, current.GetParts()[part], source ?? InputSource.Nothing());
    }

    /// <summary>Leaves a slot with no source.</summary>
    public RebindResult ClearRebind(string id) => Rebind(id, null);

    /// <summary>Returns a slot to its default source.</summary>
    [IgnoreMember]
    public bool ResetRebind(string id)
    {
        if (string.IsNullOrEmpty(id)) return false;
        var profile = Profile;
        bool removed = false;
        profile.Batch(() =>
        {
            removed = profile.RemoveOverride(id);
            foreach (var context in GetKnownContexts())
            {
                foreach (var binding in context.BindingList.Items) RemoveFormerIds(binding, context);
                if (_layout != null)
                    foreach (var binding in _layout.AddedBindings(context)) RemoveFormerIds(binding, context);
            }
        });
        return removed;

        void RemoveFormerIds(ActionBinding binding, EnhancedInputMappingContext context)
        {
            if (binding?.RebindId != id || binding.RebindFormerIds is not { Length: > 0 } former
                || ResolveBinding(binding, context).RebindId != id) return;
            foreach (var old in former) removed |= profile.RemoveOverride(old);
        }
    }

    /// <summary>Returns every slot to its default source.</summary>
    [IgnoreMember]
    public void ResetAllRebinds() => Profile.Clear();

    private void SetSlotSource(RebindSlot slot, InputSource source)
    {
        bool isDefault = source == null
            ? slot.DefaultSource == null || slot.DefaultSource.Kind == SourceKind.None
            : slot.DefaultSource != null && InputSourceJson.SameInput(source, slot.DefaultSource);
        if (isDefault) ResetRebind(slot.Id);
        else Profile.SetOverride(slot.Id, source);
    }

    // ------------------------------------------------------------------
    //  Named profiles, presets
    // ------------------------------------------------------------------

    /// <summary>The folder for this player's named profiles: <c>user://input/&lt;ProfileId&gt;</c>.</summary>
    [IgnoreMember]
    public string ProfileFolder => $"user://input/{ProfileId}";

    /// <summary>The names of this player's saved named profiles.</summary>
    public List<string> ListProfiles()
    {
        var names = new List<string>();
        var absolute = ProjectSettings.GlobalizePath(ProfileFolder);
        if (!DirAccess.DirExistsAbsolute(absolute)) return names;
        foreach (var file in DirAccess.GetFilesAt(absolute))
            if (file.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) names.Add(file[..^5]);
        names.Sort(StringComparer.Ordinal);
        return names;
    }

    private static readonly char[] NotInProfileNames = { '/', '\\', ':' };

    /// <summary>
    /// Whether a name can name a profile in <see cref="ProfileFolder"/>: not blank, and no folder separator or drive colon,
    /// so it cannot reach outside the folder ("../other-user/x"; ".." alone is the file "...json" in it). Dots are allowed,
    /// so every name <see cref="ListProfiles"/> gives ("my.backup") loads and deletes. Saving, loading and deleting by
    /// name all check it.
    /// </summary>
    [IgnoreMember]
    internal static bool IsValidProfileName(string name)
        => !string.IsNullOrWhiteSpace(name) && name.IndexOfAny(NotInProfileNames) < 0;

    /// <summary>
    /// Saves the current profile under a name (e.g. "default", "left-handed", "couch"). The profile takes the name only
    /// when the save succeeds. <see cref="Error.InvalidParameter"/> for a name <see cref="IsValidProfileName"/> refuses.
    /// </summary>
    [IgnoreMember]
    public Error SaveProfileAs(string name)
    {
        if (!IsValidProfileName(name)) return Error.InvalidParameter;
        WarnIfProfileIdGenerated();
        var previous = Profile.Name;
        Profile.Name = name;   // written into the file
        var saved = Profile.Save($"{ProfileFolder}/{name}.json");
        if (saved != Error.Ok) Profile.Name = previous;
        return saved;
    }

    /// <summary>
    /// Loads a named profile. Anything but <see cref="ProfileLoadStatus.Loaded"/> keeps the current one; a name no profile
    /// can have is <see cref="ProfileLoadStatus.InvalidName"/>.
    /// </summary>
    [IgnoreMember]
    public ProfileLoadStatus LoadProfileNamed(string name)
    {
        if (IsValidProfileName(name)) return LoadProfile($"{ProfileFolder}/{name}.json");
        LastProfileLoadStatus = ProfileLoadStatus.InvalidName;   // the last load's report is not this one's
        LastProfileLoadWarnings = System.Array.Empty<string>();
        return ProfileLoadStatus.InvalidName;
    }

    /// <summary>
    /// Deletes a named profile file: <see cref="Error.Ok"/>, <see cref="Error.FileNotFound"/> when there is none,
    /// <see cref="Error.InvalidParameter"/> for a name no profile can have, or the file system's error.
    /// </summary>
    [IgnoreMember]
    public Error DeleteProfile(string name)
    {
        if (!IsValidProfileName(name)) return Error.InvalidParameter;
        var absolute = ProjectSettings.GlobalizePath($"{ProfileFolder}/{name}.json");
        return FileAccess.FileExists(absolute) ? DirAccess.RemoveAbsolute(absolute) : Error.FileNotFound;
    }

    /// <summary>
    /// Applies a preset file (overrides and settings) on top of the current profile, or replacing it. Anything but Loaded
    /// changes nothing; a blank path (empty or only white space) is <see cref="ProfileLoadStatus.InvalidName"/>, as for
    /// <see cref="ApplyPreset"/> and a named profile.
    /// </summary>
    [IgnoreMember]
    public ProfileLoadStatus ImportPreset(string path, bool replace = false)
    {
        if (string.IsNullOrWhiteSpace(path)) return ProfileLoadStatus.InvalidName;   // no file can have it: nothing to look for
        var preset = InputProfile.Load(path, null, out var status);
        if (preset != null) Profile.Apply(preset, replace);
        return status;
    }

    /// <summary>
    /// The presets the loaded configuration offers (<see cref="EnhancedInputConfig.ProfilePresets"/>), by name: each file's
    /// name without its folder and extension ("left-handed"). Empty without a configuration.
    /// </summary>
    public List<string> GetPresets()
    {
        var names = new List<string>();
        if (Configuration?.ProfilePresets == null) return names;
        foreach (var path in Configuration.ProfilePresets)
            if (!string.IsNullOrEmpty(path)) names.Add(path.GetFile().GetBaseName());
        return names;
    }

    /// <summary>
    /// Applies one of the configuration's presets by name (see <see cref="GetPresets"/>), or a preset file by path, on top
    /// of the current profile or replacing it. <see cref="ProfileLoadStatus.Missing"/> when there is no such preset,
    /// <see cref="ProfileLoadStatus.InvalidName"/> for a blank one (empty or only white space); anything but Loaded changes nothing.
    /// </summary>
    [IgnoreMember]
    public ProfileLoadStatus ApplyPreset(string nameOrPath, bool replace = false)
    {
        if (string.IsNullOrWhiteSpace(nameOrPath)) return ProfileLoadStatus.InvalidName;
        if (Configuration?.ProfilePresets != null)
            foreach (var path in Configuration.ProfilePresets)
                if (!string.IsNullOrEmpty(path) && (path == nameOrPath || path.GetFile().GetBaseName() == nameOrPath))
                    return ImportPreset(path, replace);
        return ImportPreset(nameOrPath, replace);
    }

    /// <summary>Writes the current profile to any path, to share as a preset.</summary>
    [IgnoreMember]
    public Error ExportProfile(string path) => Profile.Save(path);

    // ------------------------------------------------------------------
    //  Capture
    // ------------------------------------------------------------------

    /// <summary>Whether a capture is waiting for a press.</summary>
    [IgnoreMember]
    public bool IsCapturing => _captureId != null;

    /// <summary>The slot being captured, or null.</summary>
    [IgnoreMember]
    public string CaptureId => _captureId;

    /// <summary>The part being captured (see <see cref="RebindPart"/>), or −1 for the whole slot.</summary>
    [IgnoreMember]
    public int CapturePart => _capturePart;

    /// <summary>Whether the last capture ended because its time ran out.</summary>
    [IgnoreMember]
    public bool LastCaptureTimedOut { get; private set; }

    [IgnoreMember]
    private int _capturePart = -1;
    [IgnoreMember]
    private double _captureElapsed;
    [IgnoreMember]
    private RebindCapture _captureHandle;

    /// <summary>The handle of the running capture (null when none is running).</summary>
    [IgnoreMember]
    internal RebindCapture RunningCapture => _captureId != null ? _captureHandle : null;

    /// <summary>Seconds of input time the running capture has waited.</summary>
    [IgnoreMember]
    internal double CaptureElapsed => _captureElapsed;
    private readonly HashSet<SourceKey> _captureHeld = new();
    private readonly List<Key> _captureModifiers = new();
    private readonly List<SourceKey> _captureScratch = new();

    /// <summary>
    /// Waits for the next press this player receives and binds it to slot <paramref name="id"/> (or to one
    /// <paramref name="part"/> of it). The captured press does not reach any action. A cancel key or button
    /// ends the capture without a change; so does <see cref="CaptureOptions.TimeoutSeconds"/>. Inputs already
    /// held, and sticks not at rest, are ignored until released (with <see cref="CaptureOptions.WaitForRelease"/>).
    /// </summary>
    public bool StartCapture(string id, CaptureOptions options = null, int part = -1) => BeginCapture(id, options, part) != null;

    /// <summary>Like <see cref="StartCapture"/>, returning the capture's handle, or null when the slot or part is unknown.</summary>
    public RebindCapture BeginCapture(string id, CaptureOptions options = null, int part = -1)
    {
        var slot = GetRebindSlot(id);
        if (slot == null) return null;
        // A slot with no source has no parts (a lifted comparison with null would let any part through).
        if (part < -1 || part >= 0 && part >= ((slot.CurrentSource ?? slot.DefaultSource)?.GetParts().Count ?? 0)) return null;
        if (_captureId != null) CancelCapture(RebindCaptureStatus.Replaced);
        _captureId = id;
        _capturePart = part;
        _captureOptions = options ?? new CaptureOptions();
        _captureControllers = ControllersOf(slot);
        _captureElapsed = 0;
        _captureModifiers.Clear();
        _captureHeld.Clear();
        LastCaptureTimedOut = false;
        if (_captureOptions.WaitForRelease)
        {
            _captureScratch.Clear();
            Raw.CollectActiveChannels(_captureScratch, _captureOptions.AxisThreshold * 0.5f);
            foreach (var key in _captureScratch) _captureHeld.Add(key);
        }
        _captureHandle = new RebindCapture(this, id, part, _captureOptions.TimeoutSeconds);
        return _captureHandle;
    }

    /// <summary>The controllers a slot's mappings are limited to together (none when one of them takes any controller).</summary>
    private ControllerFamilies ControllersOf(RebindSlot slot)
    {
        var set = ControllerFamilies.None;
        foreach (var (context, binding) in slot.Bindings)
        {
            if (binding == null) continue;
            var controllers = GetEffectiveControllers(binding, context);
            if (controllers == ControllerFamilies.None) return ControllerFamilies.None;
            set |= controllers;
        }
        return set;
    }

    /// <summary>
    /// Ends a capture without changing anything. Everything a listener reads is final before the signals: the capture
    /// is over (<see cref="IsCapturing"/> false), its handle's status says how it ended; then
    /// <see cref="RebindCaptureCanceled"/>, then the handle's <see cref="RebindCapture.Canceled"/>, both with the status
    /// it ended with (<see cref="RebindCaptureStatus.Canceled"/>, <see cref="RebindCaptureStatus.TimedOut"/> or
    /// <see cref="RebindCaptureStatus.Replaced"/>).
    /// </summary>
    [IgnoreMember]
    public void CancelCapture(RebindCaptureStatus reason = RebindCaptureStatus.Canceled)
    {
        if (_captureId == null) return;
        var id = _captureId;
        var handle = _captureHandle;
        double elapsed = _captureElapsed;
        LastCaptureTimedOut = reason == RebindCaptureStatus.TimedOut;
        EndCapture();
        bool ended = handle?.End(reason, elapsed) ?? false;
        EmitSignal(SignalName.RebindCaptureCanceled, id, (int)reason);
        if (ended) handle.RaiseCanceled(reason);
    }

    [IgnoreMember]
    private void EndCapture()
    {
        _captureId = null;
        _captureOptions = null;
        _capturePart = -1;
        _captureModifiers.Clear();
        _captureHeld.Clear();
        _captureHandle = null;
    }

    /// <summary>Called at the start of every tick: ends a capture whose time ran out.</summary>
    [IgnoreMember]
    private void UpdateCapture(double delta)
    {
        // Not "<= 0": a NaN timeout would otherwise end the capture on the first tick. NaN means no limit, like 0.
        if (_captureId == null || _captureOptions == null || !(_captureOptions.TimeoutSeconds > 0)) return;
        _captureElapsed += delta;
        if (_captureElapsed < _captureOptions.TimeoutSeconds) return;
        CancelCapture(RebindCaptureStatus.TimedOut);
    }

    [IgnoreMember]
    private static bool IsModifierKey(Key key) => key is Key.Shift or Key.Ctrl or Key.Alt or Key.Meta;

    /// <summary>The raw channel an event belongs to (for "held when the capture started").</summary>
    private static SourceKey? ChannelOf(InputEvent @event) => @event switch
    {
        InputEventKey key when key.PhysicalKeycode != Key.None => SourceKey.ForKey(key.PhysicalKeycode),
        InputEventKey key => SourceKey.ForKey(key.Keycode, KeyMatch.Logical),
        InputEventMouseButton mouse => SourceKey.ForMouseButton(mouse.ButtonIndex),
        InputEventJoypadButton button => SourceKey.ForJoyButton(button.ButtonIndex, button.Device),
        InputEventJoypadMotion motion => SourceKey.ForJoyAxis(motion.Axis, motion.Device),
        _ => null,
    };

    /// <summary>Offers an event to a running capture. Returns true when the capture took it.</summary>
    [IgnoreMember]
    private bool TryCapture(InputEvent @event, IntakeStage stage)
    {
        if (_captureId == null || stage == IntakeStage.Unhandled) return false;
        var options = _captureOptions;

        bool allowedDevice = @event switch
        {
            InputEventKey => options.Keyboard,
            InputEventMouseButton => options.Mouse,
            InputEventJoypadButton or InputEventJoypadMotion => options.Joypad,
            _ => false,
        };
        if (!allowedDevice) return false;
        // A slot for some controllers only: another kind of pad's input is not for it.
        if (_captureControllers != ControllerFamilies.None && @event is InputEventJoypadButton or InputEventJoypadMotion
            && !ControllerSets.Allows(_captureControllers, PadFamily(@event.Device)))
            return false;

        // Inputs held when the capture started (the key that opened the menu, a stick resting off-centre)
        // are ignored until they are released; the release still reaches the game.
        var channel = ChannelOf(@event);
        if (channel is SourceKey held && _captureHeld.Contains(held))
        {
            bool released = @event switch
            {
                InputEventKey k => !k.Pressed,
                InputEventMouseButton m => !m.Pressed,
                InputEventJoypadButton b => !b.Pressed,
                InputEventJoypadMotion j => Mathf.Abs(j.AxisValue) < options.AxisThreshold * 0.5f,
                _ => true,
            };
            if (released) _captureHeld.Remove(held);
            return false;
        }

        if (@event is InputEventKey { Pressed: true, Echo: false } key
            && (Array.IndexOf(options.CancelKeys ?? Array.Empty<Key>(), key.PhysicalKeycode) >= 0
                || Array.IndexOf(options.CancelKeys ?? Array.Empty<Key>(), key.Keycode) >= 0)
            || @event is InputEventJoypadButton { Pressed: true } button
            && Array.IndexOf(options.CancelJoyButtons ?? Array.Empty<JoyButton>(), button.ButtonIndex) >= 0)
        {
            CancelCapture(RebindCaptureStatus.Canceled);
            return true;
        }

        // Chords. Modifier keys (Ctrl, Shift, Alt, Meta) wait for the input they go with. The first key or mouse button
        // pressed with modifiers held binds the chord: the modifiers held then, in the order pressed, and the press.
        // The first modifier released before any such press binds every modifier held then, the released one included:
        // one alone binds itself, several bind a modifiers-only chord in the order pressed (Ctrl, Shift held, either
        // released: "Ctrl + Shift"). Excluded modifiers are left out of it; a chord the filter refuses lets the released
        // modifier go and the capture goes on.
        if (options.AllowChords && @event is InputEventKey { Echo: false } chordKey
            && (chordKey.PhysicalKeycode != Key.None ? chordKey.PhysicalKeycode : chordKey.Keycode) is var code && IsModifierKey(code))
        {
            if (chordKey.Pressed)
            {
                if (!_captureModifiers.Contains(code)) _captureModifiers.Add(code);
                return true;
            }
            if (!_captureModifiers.Contains(code)) return false;
            var stillHeld = new List<InputSource>();
            foreach (var modifier in _captureModifiers)
            {
                var alone = InputSource.ForKey(modifier, options.KeyMatch);
                if (!IsExcluded(alone, options)) stillHeld.Add(alone);
            }
            var modifiers = stillHeld.Count switch
            {
                0 => null,
                1 => stillHeld[0],
                _ => InputSource.Composite(CompositeMode.WithModifiers, stillHeld.ToArray()),
            };
            if (modifiers == null || options.Filter != null && !options.Filter(modifiers))
            {
                _captureModifiers.Remove(code);
                return true;
            }
            return Finish(modifiers);
        }
        if (options.AllowChords && _captureModifiers.Count > 0
            && @event is InputEventKey { Pressed: true, Echo: false } or InputEventMouseButton { Pressed: true })
        {
            var chord = InputSource.FromEvent(@event, options.KeyMatch);
            if (chord == null) return false;
            // An excluded key is not captured with modifiers held either.
            if (IsExcluded(chord, options)) return true;
            var parts = new InputSource[_captureModifiers.Count + 1];
            for (int i = 0; i < _captureModifiers.Count; i++) parts[i] = InputSource.ForKey(_captureModifiers[i], options.KeyMatch);
            parts[^1] = chord;
            var combined = InputSource.Composite(CompositeMode.WithModifiers, parts);
            if (options.Filter != null && !options.Filter(combined)) return true;
            return Finish(combined);
        }

        var source = InputSource.FromEvent(@event, options.KeyMatch, options.AxisThreshold, options.AnyJoypad);
        if (source == null) return false;
        if (!Accepted(source, options)) return true;
        return Finish(source);
    }

    private static bool Accepted(InputSource source, CaptureOptions options)
        => !IsExcluded(source, options) && (options.Filter == null || options.Filter(source));

    private static bool IsExcluded(InputSource source, CaptureOptions options)
    {
        if (source.Kind == SourceKind.Key && options.ExcludedKeys != null && Array.IndexOf(options.ExcludedKeys, source.Key) >= 0) return true;
        if (source.Kind == SourceKind.JoyButton && options.ExcludedJoyButtons != null && Array.IndexOf(options.ExcludedJoyButtons, source.JoyButton) >= 0) return true;
        return false;
    }

    [IgnoreMember]
    private bool Finish(InputSource source)
    {
        var id = _captureId;
        var options = _captureOptions;
        int part = _capturePart;
        var handle = _captureHandle;
        handle?.Capture(source, _captureElapsed);
        EndCapture();
        _capturedPending = (id, source, handle);   // raised by the rebind, between its change and RebindCompleted
        RebindResult result = null;
        try
        {
            result = part >= 0
                ? RebindPart(id, part, source, options.ConflictPolicy, options.ConflictScope)
                : Rebind(id, source, options.ConflictPolicy, options.ConflictScope);
        }
        finally { RaiseCapturedPending(result); }
        handle?.RaiseCompleted();
        return true;
    }
}
