using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>Loop frame views and the InputMap output bridge.</summary>
internal partial class InputPlayer
{
    private FrameData _physicsData, _processData;
    private InputFrame _physicsFrame, _processFrame;

    /// <summary>
    /// What <c>_PhysicsProcess</c> code should read edges from: the events since the previous physics step,
    /// each seen by exactly one step (see <see cref="InputFrame"/>). <c>player.PhysicsFrame.WasPressed(jump)</c>.
    /// </summary>
    public InputFrame PhysicsFrame => FrameOf(InputLoop.Physics);

    /// <summary>What <c>_Process</c> code should read edges from: the events since the previous rendered frame.</summary>
    public InputFrame ProcessFrame => FrameOf(InputLoop.Process);

    /// <summary>
    /// Makes both loop views now, so they collect from the next tick on — call it at start-up when the
    /// first read may come after input already happened. (A view made later starts with the latest tick's events.)
    /// </summary>
    public void EnableFrameViews()
    {
        FrameOf(InputLoop.Physics);
        FrameOf(InputLoop.Process);
    }

    /// <summary>The view of one loop.</summary>
    public InputFrame GetFrame(InputLoop loop) => FrameOf(loop);

    // A loop's view: its data made on first use (a new view starts with the latest tick's events, so a first read right
    // after it is not empty), its wrapper made again if one was disposed.
    internal InputFrame FrameOf(InputLoop loop)
    {
        bool physics = loop == InputLoop.Physics;
        var data = physics ? _physicsData : _processData;
        if (data == null)
        {
            data = new FrameData(loop) { InputTime = InputTime, Tick = _tick, Delta = _delta };   // the time of the facts it starts with, not "never"
            if (_tick > 0)
                foreach (var pair in _states)
                    if (pair.Value.LastTick == _tick) data.Seed(pair.Key, pair.Value, _tick, this);
            for (int i = 0; i < _dormantOrder.Count; i++)   // once, when the view is made
                if (_dormantOrder[i].TryGetTarget(out var dormant)) data.Retire(dormant, FactsOf(dormant));
            data.RecordMembers(this);   // what it starts with, until its first publication
            if (physics) _physicsData = data;
            else _processData = data;
        }
        var frame = physics ? _physicsFrame : _processFrame;
        if (frame == null || !IsInstanceValid(frame))
        {
            frame = new InputFrame(data, this, OwningUser);
            if (physics) _physicsFrame = frame;
            else _processFrame = frame;
        }
        return frame;
    }

    /// <summary>An action's state as one value (for snapshots and frames).</summary>
    internal ActionFacts FactsOf(ActionState state)
    {
        var source = SourceOf(state);
        return new ActionFacts(state, source, DeviceOf(source));   // the device as it is now: never resolved again later
    }

    internal FrameData FrameDataOf(InputLoop loop) => loop == InputLoop.Physics ? _physicsData : _processData;

    /// <summary>A state the runtime retires: the loop views keep its facts (its history) from now on.</summary>
    private void RetireIntoFrames(EnhancedInputAction action, ActionState state)
    {
        if (_physicsData == null && _processData == null) return;
        var facts = FactsOf(state);
        _physicsData?.Retire(state, facts);
        _processData?.Retire(state, facts);
    }

    /// <summary>The live state of an action as facts (none when the action has no state).</summary>
    internal ActionFacts FactsOf(EnhancedInputAction action)
        => action != null && TryPeekState(action, out var state) ? FactsOf(state) : ActionFacts.None(action);

    // Views are made on first use, so players nobody reads this way do no extra work per tick.
    internal void PublishFrameIfUsed(InputLoop loop)
    {
        var data = loop == InputLoop.Physics ? _physicsData : _processData;
        if (data == null) return;
        data.Publish(_states.Values, Raw, IsInstanceValid(_host) ? _host : null, InputTime, _tick, _delta);
        data.RecordMembers(this);
    }

    /// <summary>
    /// Split screen: the part of the screen that is this player's — usually the <see cref="SubViewportContainer"/>
    /// showing its view. Mouse and touch events reach this player only inside it, with their positions
    /// converted to it (to the SubViewport's pixels for a stretched container), so pointer sources and
    /// <see cref="PointerSpaceModifier"/> work per player. Null (default): every pointer event, as is.
    /// Keys and joypads are not affected (see <see cref="AcceptKeyboardMouse"/> and joypad assignment).
    /// </summary>
    [Export] public Control PointerRegion { get; set; }

    /// <summary>Whether this player has a pointer region in the tree (split screen).</summary>
    public bool HasPointerRegion => PointerRegion != null && IsInstanceValid(PointerRegion) && PointerRegion.IsInsideTree();

    private static bool PointerPosition(InputEvent @event, out Vector2 position)
    {
        switch (@event)
        {
            case InputEventMouse mouse: position = mouse.Position; return true;
            case InputEventScreenTouch touch: position = touch.Position; return true;
            case InputEventScreenDrag drag: position = drag.Position; return true;
            case InputEventGesture gesture: position = gesture.Position; return true;
            default: position = default; return false;
        }
    }

    /// <summary>
    /// Whether a pointer event belongs to this player's <see cref="PointerRegion"/>, and the event in the
    /// region's coordinates. Non-pointer events, and players without a usable region, take every event as is.
    /// (The autoload also keeps a pressed pointer with the player it was pressed for until it is released,
    /// see <see cref="EnhancedInput.FeedEvent(InputEvent, IntakeStage)"/>.)
    /// </summary>
    public bool TryLocalizePointer(InputEvent @event, out InputEvent local)
    {
        local = @event;
        if (!HasPointerRegion || !PointerPosition(@event, out var position)) return true;
        if (!PointerRegion.IsVisibleInTree() || !PointerRegion.GetGlobalRect().HasPoint(position)) return false;
        local = ToRegion(@event);
        return true;
    }

    /// <summary>A pointer event in this player's region's coordinates, wherever it is (for a captured pointer).</summary>
    public InputEvent ToRegion(InputEvent @event)
    {
        if (!HasPointerRegion || !PointerPosition(@event, out _)) return @event;
        var region = PointerRegion;
        var toLocal = region.GetGlobalTransformWithCanvas().AffineInverse();
        if (region is SubViewportContainer { Stretch: true } container && container.StretchShrink > 1)
            toLocal = Transform2D.Identity.Scaled(Vector2.One / container.StretchShrink) * toLocal;
        return @event.XformedBy(toLocal);
    }

    /// <summary>
    /// When on (default), actions with <see cref="EnhancedInputAction.MirrorToInputMap"/> press that Godot
    /// action while this player has them triggered (see <see cref="InputMapBridge"/>).
    /// </summary>
    [Export] public bool MirrorsToInputMap { get; set; } = true;

    private readonly HashSet<EnhancedInputAction> _mirrored = new();
    private readonly List<(EnhancedInputAction Action, string Target, float Strength)> _contributions = new();
    private int _mirrorPlan = -1;
    private readonly List<ActionBinding> _mirrorBindingScratch = new();
    private readonly List<SourceKey> _mirrorKeyScratch = new();
    private static readonly List<(EnhancedInputAction Action, string From, string To)> NoMirrorLinks = new();   // never kept: SetLinks only removes on empty
    private bool _bridgeActive;

    private readonly List<ActionState> _frameChanges = new();
    private bool _captureFrameChanges;

    private void MarkFrameChange(ActionState state)
    {
        if (state.FrameCollectTick == _tick) return;
        state.FrameCollectTick = _tick;
        _frameChanges.Add(state);
    }

    /// <summary>After a tick: hands this tick's events to the loop views and the mirrored actions to the bridge.</summary>
    private void AfterTickOutputs()
    {
        if (_captureFrameChanges)
        {
            foreach (var state in _frameChanges)
            {
                _physicsData?.Collect(state.Action, state, _tick);
                _processData?.Collect(state.Action, state, _tick);
            }
            _frameChanges.Clear();
        }
        else if (_physicsData != null || _processData != null)
        {
            // A standalone runtime can create its first loop view in a callback during its tick.
            foreach (var pair in _states)
            {
                _physicsData?.Collect(pair.Key, pair.Value, _tick);
                _processData?.Collect(pair.Key, pair.Value, _tick);
            }
        }
        UpdateMirrors();
    }

    /// <summary>
    /// Sends this player's mirrored actions to the bridge, replacing what it sent before — so turning
    /// mirroring off, or renaming or removing a target, releases what was pressed.
    /// </summary>
    private void UpdateMirrors()
    {
        if (!MirrorsToInputMap || !InputMapBridge.Enabled)
        {
            ReleaseInputMapOutput();
            return;
        }
        if (_mirrorPlan != PlanCompileCount) FindMirroredActions();
        if (_mirrored.Count == 0 && !_bridgeActive) return;

        _contributions.Clear();
        foreach (var action in _mirrored)
        {
            if (string.IsNullOrEmpty(action.MirrorToInputMap) || InputMapBridge.IsBlocked(this, action)) continue;
            float strength = 0f;
            if (_states.TryGetValue(action, out var state) && state.IsTriggered)
            {
                float magnitude = state.Value.Magnitude;
                strength = magnitude > 0f ? Mathf.Min(1f, magnitude) : 1f;
            }
            _contributions.Add((action, action.MirrorToInputMap, strength));
        }
        InputMapBridge.SetContributions(this, _contributions);
        _bridgeActive = _contributions.Count > 0;
    }

    internal void ReleaseInputMapOutput()
    {
        if (_mirrorPlan < 0 && !_bridgeActive) return;
        InputMapBridge.Forget(this);
        _bridgeActive = false;
        _mirrorPlan = -1;
        _mirrored.Clear();
        _contributions.Clear();
    }

    // Rebuild the active mirrors and their feedback links. SetContributions releases any previous
    // contribution omitted from the next update.
    private void FindMirroredActions()
    {
        _mirrorPlan = PlanCompileCount;
        _mirrored.Clear();
        // Runs after every plan compile (every context switch): scratch lists, and a links list only when one is kept.
        List<(EnhancedInputAction Action, string From, string To)> links = null;
        var keys = _mirrorKeyScratch;
        var bindings = _mirrorBindingScratch;
        foreach (var entry in _entries)
        {
            CollectContextBindings(entry.Context, bindings);
            foreach (var binding in bindings)
            {
                var action = binding?.Action;
                if (action == null || string.IsNullOrEmpty(action.MirrorToInputMap)) continue;
                _mirrored.Add(action);
                var source = GetEffectiveSource(binding, entry.Context);
                if (source == null) continue;
                keys.Clear();
                source.CollectKeys(keys);
                foreach (var key in keys)
                    if (key.Kind == RawKind.InputMapAction && !string.IsNullOrEmpty(key.Name)) (links ??= new()).Add((action, key.Name, action.MirrorToInputMap));
            }
        }
        bindings.Clear();
        keys.Clear();
        InputMapBridge.SetLinks(this, links ?? NoMirrorLinks);
    }
}
