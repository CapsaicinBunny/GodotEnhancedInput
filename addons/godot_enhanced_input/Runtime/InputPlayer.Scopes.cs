using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>Shorter reads, contexts held for a scope, input scopes tied to a node, and turning single actions off.</summary>
internal partial class InputPlayer
{
    /// <summary>
    /// True on the tick the action's input went down, whatever its triggers do (see <see cref="InputEdges"/>). For the
    /// triggers' lifecycle read <see cref="WasStarted"/>.
    /// </summary>
    [IgnoreMember]
    public bool WasPressed(EnhancedInputAction action) => (GetInputEdges(action) & InputEdges.Pressed) != 0;

    /// <summary>
    /// True on the tick the action's input was let go: all of its held bindings, not one of two; input taken away (a
    /// context removed, a device lost) is not a release. A Pressed trigger completes while the key is still held: read
    /// <see cref="WasCompleted"/> for the triggers' lifecycle.
    /// </summary>
    [IgnoreMember]
    public bool WasReleased(EnhancedInputAction action) => (GetInputEdges(action) & InputEdges.Released) != 0;

    /// <summary>The value as on/off.</summary>
    [IgnoreMember]
    public bool ReadBool(EnhancedInputAction action) => GetValue(action).AsBool();

    /// <summary>The value's first axis.</summary>
    [IgnoreMember]
    public float ReadFloat(EnhancedInputAction action) => GetValue(action).AsFloat();

    /// <summary>The value's first two axes.</summary>
    [IgnoreMember]
    public Vector2 ReadVector2(EnhancedInputAction action) => GetValue(action).AsVector2();

    /// <summary>The value's first three axes.</summary>
    [IgnoreMember]
    public Vector3 ReadVector3(EnhancedInputAction action) => GetValue(action).AsVector3();

    /// <summary>
    /// The value as a rotation (identity for no action). An action of a kind that holds no rotation throws
    /// <see cref="InvalidOperationException"/> (see <see cref="ActionValue.AsQuaternion"/>).
    /// </summary>
    [IgnoreMember]
    public Quaternion ReadRotation(EnhancedInputAction action) => ValueAs(action, ActionValueKind.Quaternion).AsQuaternion();

    /// <summary>The action's value as a whole number.</summary>
    [IgnoreMember]
    public int ReadInt(EnhancedInputAction action) => GetValue(action).AsInt();

    /// <summary>An Enum action's option index: the selected or kept option, else its default (−1 without options).</summary>
    [IgnoreMember]
    public int ReadOption(EnhancedInputAction action)
    {
        if (action == null) return -1;
        var value = GetValue(action);
        return value.Kind == ActionValueKind.Enum && value.IsPresent ? value.AsOptionIndex() : action.DefaultOptionIndex;
    }

    /// <summary>An Enum action's option id (empty without options).</summary>
    [IgnoreMember]
    public string ReadOptionId(EnhancedInputAction action) => action?.GetOption(ReadOption(action))?.Id ?? string.Empty;

    // The typed readers below: no action reads as nothing of the kind asked for; an action of a kind that does not hold
    // that kind of value throws (see ActionValue.AsPose and the others).

    /// <summary>The action's value as a 3D pose (see <see cref="ActionValue.AsPose"/>).</summary>
    public InputPose ReadPose(EnhancedInputAction action) => ValueAs(action, ActionValueKind.Pose3D).AsPose();

    /// <summary>The action's value as a 2D pose (see <see cref="ActionValue.AsPose2D"/>).</summary>
    public InputPose2D ReadPose2D(EnhancedInputAction action) => ValueAs(action, ActionValueKind.Pose2D).AsPose2D();

    /// <summary>The action's value as a ray (see <see cref="ActionValue.AsRay"/>).</summary>
    public InputRay ReadRay(EnhancedInputAction action) => ValueAs(action, ActionValueKind.Ray3D).AsRay();

    /// <summary>The action's value as a touch contact (see <see cref="ActionValue.AsTouch"/>).</summary>
    public TouchContact ReadTouch(EnhancedInputAction action) => ValueAs(action, ActionValueKind.TouchContact).AsTouch();

    /// <summary>The action's value as a pen sample (see <see cref="ActionValue.AsPen"/>).</summary>
    public PenSample ReadPen(EnhancedInputAction action) => ValueAs(action, ActionValueKind.PenSample).AsPen();

    private ActionValue ValueAs(EnhancedInputAction action, ActionValueKind kindWhenNone)
        => action == null ? ActionValue.Zero(kindWhenNone) : GetValue(action);

    /// <summary>The action's tracked hand or body (null when there is none).</summary>
    public InputSkeleton ReadSkeleton(EnhancedInputAction action) => GetValue(action).AsSkeleton();

    /// <summary>The action's custom record as <typeparamref name="T"/> (null when there is none).</summary>
    public T ReadCustom<T>(EnhancedInputAction action) where T : class => GetValue(action).AsCustom<T>();

    // ------------------------------------------------------------------
    //  Input buffering
    // ------------------------------------------------------------------

    /// <summary>
    /// Input buffering: true once for each time the action became triggered, if that was within the last
    /// <paramref name="withinSeconds"/> of input time (or it is triggered now) and it has not been consumed
    /// yet. A press of Jump just before landing is kept until the character can jump:
    /// <code>
    /// if (IsOnFloor() &amp;&amp; player.TryConsumeBufferedTrigger(jump, 0.15)) Jump();
    /// </code>
    /// Phases and events are not changed (a release still completes the action), so other code reading the
    /// action is unaffected. With a <see cref="BufferTrigger"/> on the binding, the action itself stays
    /// triggered for the buffer window and the window can be left at 0.
    /// <para>The buffer holds the <b>latest</b> activation only (several presses before it is consumed count
    /// once), which suits jump and attack buffering; it is not a queue. A cut-off (the last active context binding it removed, the
    /// action disabled, focus lost…) forgets it unless <see cref="EnhancedInputAction.KeepBufferedWhenCanceled"/>.</para>
    /// </summary>
    [IgnoreMember]
    public bool TryConsumeBufferedTrigger(EnhancedInputAction action, double withinSeconds = 0.0)
    {
        if (!HasBufferedTrigger(action, withinSeconds)) return false;
        var state = GetState(action);
        state.ConsumedActivation = state.TriggerCount;
        return true;
    }

    /// <summary>A cut-off: a buffered activation of the action is not used later (unless the action keeps it).</summary>
    [IgnoreMember]
    private void ForgetBuffered(EnhancedInputAction action)
    {
        if (action == null || action.KeepBufferedWhenCanceled || !TryPeekState(action, out var state)) return;
        state.ConsumedActivation = state.TriggerCount;
    }

    /// <summary>
    /// Whether the action became triggered within the last <paramref name="withinSeconds"/> of input time,
    /// or is triggered now, and that activation was not consumed by <see cref="TryConsumeBufferedTrigger"/>.
    /// </summary>
    [IgnoreMember]
    public bool HasBufferedTrigger(EnhancedInputAction action, double withinSeconds)
    {
        if (action == null) return false;
        var state = GetState(action);
        if (state == null || state.TriggerCount == 0 || state.ConsumedActivation == state.TriggerCount) return false;
        return state.IsTriggered || InputTime - state.LastTriggeredTime <= Math.Max(0.0, withinSeconds) + 1e-9;
    }

    // ------------------------------------------------------------------
    //  Contexts held for a scope
    // ------------------------------------------------------------------

    /// <summary>
    /// Activates a context and returns a handle that releases it when disposed — for a vehicle, a menu, a
    /// cutscene. Context changes take effect together at the next tick (or the next step, when made from a
    /// callback), so swapping several contexts never leaves a frame with a half-switched set.
    /// <code>
    /// _driving = player.PushContext(vehicle, priority: 100);
    /// …
    /// _driving.Dispose();   // back on foot
    /// </code>
    /// Handles are counted: when several scopes push the same context, it stays active until the last
    /// handle is disposed (and while <see cref="AddContext(EnhancedInputMappingContext, int?, ContextOptions?)"/> also holds it). Pushing a context that is
    /// already active shares it and keeps its priority and options (the handle's <see cref="ContextHandle.Conflict"/>
    /// reports a priority or options asked for and not applied; options left out, null, ask for nothing, and options given
    /// ask for exactly those, defaults included). <see cref="ForceRemoveContext"/>,
    /// <see cref="ForceSwitchContext(EnhancedInputMappingContext, EnhancedInputMappingContext, int?, ContextOptions?)"/> and
    /// <see cref="ClearAllContexts"/> still remove it at once, for every holder. Without a priority the context's
    /// <see cref="EnhancedInputMappingContext.DefaultPriority"/> is used, as by name (an explicit 0 stays 0).
    /// </summary>
    public ContextHandle PushContext(EnhancedInputMappingContext context, int? priority = null, ContextOptions? options = null)
    {
        // Joining an activation keeps its priority and options: what the caller asked for explicitly and did not get
        // is reported on the handle. A priority or options left out (null) ask for nothing; options given, even the
        // defaults, ask for exactly those.
        var conflict = ContextConflict.None;
        if (FindEntry(context) is { } existing)
        {
            if (priority is { } asked && asked != existing.Priority) conflict |= ContextConflict.Priority;
            if (options is { } wanted && !wanted.Equals(existing.Options)) conflict |= ContextConflict.Options;
        }
        var entry = FindEntry(context) ?? AddContextCore(context, PriorityOf(context, priority), options ?? default, direct: false);
        if (entry == null) return new ContextHandle(this, context, null);
        entry.Handles++;
        return new ContextHandle(this, context, entry, conflict);
    }

    /// <summary>Changes an active context's priority (every holder's); false when it is not active.</summary>
    [IgnoreMember]
    internal bool SetContextPriority(EnhancedInputMappingContext context, int priority)
    {
        var entry = FindEntry(context);
        if (entry == null) return false;
        if (entry.Priority == priority) return true;
        entry.Priority = priority;
        _planDirty = true;
        InvalidatePrompts();
        return true;
    }

    /// <summary>Whether a handle's activation is still in place (its context was not removed another way).</summary>
    internal static bool IsHeld(object activation) => activation is ContextEntry { Removed: false };

    /// <summary>Releases one handle's hold; the context is removed when nothing holds it any more.</summary>
    internal void ReleaseHandle(object activation)
    {
        if (activation is not ContextEntry entry || entry.Removed) return;
        if (--entry.Handles > 0 || entry.Direct) return;
        ForceRemoveContext(entry.Context);
    }

    /// <summary>
    /// Replaces one active context by another in a single change (no frame with both or neither).
    /// <paramref name="from"/> is removed whoever holds it, like <see cref="ForceRemoveContext"/>. Without a priority,
    /// <paramref name="to"/> gets its <see cref="EnhancedInputMappingContext.DefaultPriority"/>. With <paramref name="from"/>
    /// and <paramref name="to"/> the same context, the activation is ended for every holder and a new one is added.
    /// </summary>
    public void ForceSwitchContext(EnhancedInputMappingContext from, EnhancedInputMappingContext to, int? priority = null, ContextOptions? options = null)
    {
        if (from != null) ForceRemoveContext(from);
        if (to != null) AddContext(to, priority, options);
    }

    /// <summary>
    /// A set of subscriptions and contexts released together. With an owner node, it is released when the
    /// node leaves the tree — so a character or a screen never leaves callbacks or contexts behind.
    /// <code>
    /// var input = player.CreateScope(this);
    /// input.OnTriggered(jump, Jump);
    /// input.PushContext(onFoot);
    /// </code>
    /// </summary>
    [IgnoreMember]
    public InputScope CreateScope(Node owner = null) => new(this, owner);

    // ------------------------------------------------------------------
    //  Turning actions off
    // ------------------------------------------------------------------

    private readonly HashSet<EnhancedInputAction> _disabled = new();

    /// <summary>
    /// Turns one action off or on without touching contexts. A disabled action receives no input: held
    /// input ends canceled (reason <see cref="InputEndReason.Blocked"/>), and it stays idle until enabled.
    /// </summary>
    [IgnoreMember]
    public void SetActionEnabled(EnhancedInputAction action, bool enabled)
    {
        if (action == null) return;
        if (enabled)
        {
            if (_disabled.Remove(action)) _actionEnableVersion++;
        }
        else
        {
            if (_disabled.Add(action)) _actionEnableVersion++;
            ForgetBuffered(action);
        }
    }

    /// <summary>Whether an action is enabled (see <see cref="SetActionEnabled"/>).</summary>
    [IgnoreMember]
    public bool IsActionEnabled(EnhancedInputAction action) => action != null && !_disabled.Contains(action);

    [IgnoreMember]
    private bool IsDisabled(EnhancedInputAction action) => _disabled.Count > 0 && _disabled.Contains(action);
}
