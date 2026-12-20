using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Per-binding, per-player memory a modifier may keep between ticks. Modifier resources are shared,
/// so anything that changes over time belongs here, never in the resource.
/// </summary>
/// <remarks>
/// The extension contract: a modifier of your own keeps its state in one class of its own, read with
/// <see cref="GetCustom{T}"/> (or <see cref="TryGetCustom{T}"/>). The scratch storage the built-in modifiers use is
/// internal: it can change between versions without breaking a custom modifier.
/// <para>
/// The memory is reset (<see cref="Reset"/>: everything forgotten, its custom state dropped) when its binding's
/// input is cut off rather than released (a device lost, for one), while the binding is hidden (a blocking context, a
/// pause, a disabled action, a binding the layout disables or the control scheme leaves out), while the modifier itself
/// is disabled (<see cref="InputModifier.Enabled"/>), for a <see cref="BranchModifier"/> chain when it is chosen again
/// after another chain ran, and, for an action's own modifiers, when the action is cut off with no input left or all
/// its bindings are hidden. A context removed and added again, and a binding whose source or stages change, get a new
/// memory. A modifier never needs to clear it itself on those occasions; it starts again from a fresh memory. State
/// seeded into a memory (<see cref="CalibrationSession"/>) is dropped by these resets too. An ordinary release does not reset it:
/// smoothing, for one, follows the value back to zero.
/// </para>
/// </remarks>
public sealed class ModifierMemory
{
    /// <summary>The value this modifier produced last tick.</summary>
    internal Vector3 Previous;

    /// <summary>Whether <see cref="Previous"/> has been set.</summary>
    internal bool HasPrevious;

    /// <summary>The four-component value produced last tick (modifiers that work on all four components).</summary>
    internal Vector4 Previous4;

    /// <summary>A ring of recent samples (allocated by the modifier when needed).</summary>
    internal Vector3[] Samples;

    /// <summary>A ring of recent four-component samples (allocated by the modifier when needed).</summary>
    internal Vector4[] Samples4;

    /// <summary>How many samples are stored.</summary>
    internal int SampleCount;

    /// <summary>Where the next sample goes.</summary>
    internal int SampleIndex;

    /// <summary>The custom state (<see cref="GetCustom{T}"/>).</summary>
    internal object Custom;

    /// <summary>
    /// This memory's custom state as a <typeparamref name="T"/>, created the first time (and again after a
    /// <see cref="Reset"/>, which drops it). Keep a modifier's own state in one class and read it with this.
    /// </summary>
    /// <remarks>
    /// Custom state of another type is replaced: one modifier owns its memory. A dropped or replaced state is
    /// not disposed; hold nothing in it that needs releasing.
    /// </remarks>
    public T GetCustom<T>() where T : class, new() => CustomSlot.Get<T>(ref Custom);

    /// <summary>This memory's custom state if it is a <typeparamref name="T"/> (false before the first <see cref="GetCustom{T}"/> and after a reset).</summary>
    public bool TryGetCustom<T>(out T state) where T : class => CustomSlot.TryGet(Custom, out state);

    /// <summary>
    /// A copy: its arrays are copied too. Its custom state is cloned when it implements <see cref="ICloneable"/>,
    /// otherwise the copy holds the same object, and a change through either one shows in both.
    /// </summary>
    /// <remarks>
    /// <see cref="ICloneable.Clone"/> copies only as deeply as the state's own implementation does: a state holding a
    /// list, an array or another object it changes should clone those too. The plugin copies memory only to hand it to
    /// diagnostics (<see cref="InputUserDiagnostics.GetModifierMemory"/>); it never evaluates a modifier on a copy.
    /// </remarks>
    internal ModifierMemory Copy()
    {
        var copy = (ModifierMemory)MemberwiseClone();
        copy.Samples = (Vector3[])Samples?.Clone();
        copy.Samples4 = (Vector4[])Samples4?.Clone();
        if (Custom is ICloneable cloneable) copy.Custom = cloneable.Clone();
        return copy;
    }

    /// <summary>Forgets everything.</summary>
    public void Reset()
    {
        Previous = Vector3.Zero;
        Previous4 = Vector4.Zero;
        HasPrevious = false;
        SampleCount = 0;
        SampleIndex = 0;
        Custom = null;
    }
}

/// <summary>What a modifier is given besides the value.</summary>
public readonly struct ModifierContext
{
    /// <summary>Creates a context for no user (tests and tools: every read of another action is neutral).</summary>
    public ModifierContext(ActionValueKind kind, double delta, ModifierMemory memory, ValueNature nature = ValueNature.State)
        : this(kind, delta, null, memory, nature, delta, true) { }

    internal ModifierContext(ActionValueKind kind, double delta, InputPlayer player, ModifierMemory memory, ValueNature nature = ValueNature.State)
        : this(kind, delta, player, memory, nature, delta, true) { }

    internal ModifierContext(ActionValueKind kind, double delta, InputPlayer player, ModifierMemory memory,
        ValueNature nature, double frameDelta, bool isFrameSample)
    {
        Kind = kind;
        Delta = delta;
        Player = player;
        Memory = memory ?? new ModifierMemory();
        Nature = nature;
        FrameDelta = frameDelta;
        IsFrameSample = isFrameSample;
    }

    internal ModifierContext WithMemory(ModifierMemory memory)
        => new(Kind, Delta, Player, memory, Nature, FrameDelta, IsFrameSample);

    /// <summary>What the value is: a held state, a per-tick delta, or an absolute position.</summary>
    public ValueNature Nature { get; }

    /// <summary>The kind of the action being evaluated.</summary>
    public ActionValueKind Kind { get; }

    /// <summary>Seconds since the previous evaluation. Several evaluations may occur during a single tick.</summary>
    public double Delta { get; }

    /// <summary>Seconds covered by this tick's final sample and accumulated per-tick input.</summary>
    public double FrameDelta { get; }

    /// <summary>True during the tick's final sample, or when the context is constructed directly.</summary>
    public bool IsFrameSample { get; }

    /// <summary>The runtime being ticked (null in isolated tests and tools). Extensions read through the methods below.</summary>
    internal InputPlayer Player { get; }

    /// <summary>This modifier's memory for this binding and user.</summary>
    public ModifierMemory Memory { get; }

    // ------------------------------------------------------------------
    //  Reads for extensions: other actions as of the step being evaluated
    // ------------------------------------------------------------------

    /// <summary>The user being evaluated, or null (a context made in an isolated test or a tool).</summary>
    public InputUser User => StepReads.User(Player);

    /// <summary>
    /// Another action's value as of the step being evaluated: an action not evaluated yet in this step is evaluated
    /// first, so the order bindings are listed in never matters; in a dependency cycle the action being evaluated gives
    /// its state from its last evaluation. Outside a tick, the last tick's value. The zero value without a user.
    /// </summary>
    /// <exception cref="ArgumentNullException">No action.</exception>
    public ActionValue Read(EnhancedInputAction action) => StepReads.Read(Player, action);

    /// <summary>
    /// <see cref="Read(EnhancedInputAction)"/> converted strictly to <typeparamref name="T"/>, with the conversion of
    /// <see cref="InputUser.Read{T}"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException">No action.</exception>
    /// <exception cref="NotSupportedException"><typeparamref name="T"/> is not a type actions read as.</exception>
    /// <exception cref="InvalidCastException">The action's kind does not read as <typeparamref name="T"/>.</exception>
    public T Read<T>(EnhancedInputAction action) => StepReads.Read<T>(Player, action);

    /// <summary>Like <see cref="Read{T}"/>, but never throws for a conversion: false when there is no usable value.</summary>
    /// <exception cref="ArgumentNullException">No action.</exception>
    public bool TryRead<T>(EnhancedInputAction action, out T value) => StepReads.TryRead(Player, action, out value);

    /// <summary>Another action's phase as of the step being evaluated (see <see cref="Read(EnhancedInputAction)"/>).</summary>
    /// <exception cref="ArgumentNullException">No action.</exception>
    public TriggerPhase GetPhase(EnhancedInputAction action) => StepReads.Phase(Player, action);

    /// <summary>The events another action raises in the step being evaluated (outside a tick: the last tick's).</summary>
    /// <exception cref="ArgumentNullException">No action.</exception>
    public ActionEvents GetEvents(EnhancedInputAction action) => StepReads.Events(Player, action);

    /// <summary>Whether another action's input is down as of the step being evaluated, whatever its triggers say.</summary>
    /// <exception cref="ArgumentNullException">No action.</exception>
    public bool IsInputDown(EnhancedInputAction action) => StepReads.InputDown(Player, action);

    /// <summary>One of the user's settings (<see cref="InputUserSettings.SetValue"/>), or <paramref name="fallback"/>.</summary>
    public double GetSetting(string name, double fallback = 0) => StepReads.Setting(Player, name, fallback);

}

/// <summary>
/// Changes a value on its way from a source to an action. Binding modifiers run per binding before
/// its triggers; action modifiers run on the combined value before the action's triggers.
/// </summary>
[Tool]
[Icon("res://addons/godot_enhanced_input/Icons/InputModifier.svg")]
public abstract partial class InputModifier : Resource
{
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

    /// <summary>Initializes a new instance of the <see cref="InputModifier"/> class.</summary>
    // A game's subclass holds its own script from its first object (godotengine/godot#109711 workaround).
    protected InputModifier() => ScriptRetention.EnsureOwnScript(this);

    /// <summary>
    /// A disabled modifier passes values through unchanged. Its memory is cleared while it is disabled, so it starts
    /// afresh when enabled again: a smoothing switched back on follows the value from where it is now, not from where it
    /// was when it was switched off. It is a setting of the modifier resource, so it applies to every binding and user
    /// that share the resource.
    /// </summary>
    [Export] public bool Enabled { get; set; } = true;

    /// <summary>
    /// For structured actions (poses, rays, contacts, pens): the field this modifier changes —
    /// <see cref="ValueField.Primary"/> is the kind's first field (a pose's position, a ray's direction).
    /// Only fields in <see cref="SupportedFieldsFor"/> are changed; numeric actions ignore it.
    /// </summary>
    [Export] public ValueField Field { get; set; } = ValueField.Primary;

    /// <summary>
    /// The fields of a value kind this modifier can change. Numeric kinds: <see cref="ValueField.Primary"/>
    /// (the whole value); structured kinds: none unless the modifier says so (flags and samples are never
    /// numbers, so most modifiers have no meaning there), except <see cref="ActionValueKind.Custom"/>, whose four
    /// lanes every modifier can change. Override to support structured kinds.
    /// </summary>
    public virtual ValueField SupportedFieldsFor(ActionValueKind kind)
        => kind == ActionValueKind.Custom ? ValueField.Primary | ValueField.Lane1 | ValueField.Lane2 | ValueField.Lane3   // a device's own numbers
            : ValueFields.IsStructured(kind) ? ValueField.None : ValueField.Primary;

    /// <summary>
    /// Whether this modifier can be used on actions of a kind at all: for a numeric kind, whether
    /// <see cref="SupportedFieldsFor"/> includes <see cref="ValueField.Primary"/> (the whole value); for a structured
    /// kind, whether it names at least one field the kind has. The runtime skips a modifier on a kind it does not
    /// support, and <see cref="BindingValidator"/> reports it.
    /// </summary>
    [IgnoreMember]
    public bool SupportsValueKind(ActionValueKind kind)
        => ValueFields.IsStructured(kind) ? (ValueFields.ResolveSet(kind, SupportedFieldsFor(kind)) & ValueFields.Of(kind)) != ValueField.None
            : (SupportedFieldsFor(kind) & ValueField.Primary) != ValueField.None;

    /// <summary>
    /// Whether this modifier changes a field of a kind (<see cref="ValueField.Primary"/> resolved to the kind's first field).
    /// A numeric kind has only the whole value: <see cref="ValueField.Primary"/> or <see cref="ValueField.None"/>, as
    /// <see cref="SupportsValueKind"/> says.
    /// </summary>
    [IgnoreMember]
    public bool Supports(ActionValueKind kind, ValueField field)
    {
        if (!ValueFields.IsStructured(kind))
            return (field == ValueField.Primary || field == ValueField.None) && SupportsValueKind(kind);
        var resolved = ValueFields.Resolve(kind, field);
        return ValueFields.Has(kind, resolved) && (ValueFields.ResolveSet(kind, SupportedFieldsFor(kind)) & resolved) == resolved;
    }

    /// <summary>
    /// True for modifiers that work on rotations (offsets, smoothing): a structured field that is a direction
    /// or a heading is handed to them as a rotation and turned back afterwards.
    /// </summary>
    public virtual bool WorksOnRotations => false;

    /// <summary>
    /// Whether a structured field is handed to this modifier as a rotation (a quaternion) — by default every field when
    /// <see cref="WorksOnRotations"/>, none otherwise. Override for modifiers that smooth or snap rotations and vectors alike.
    /// </summary>
    public virtual bool TreatsAsRotation(ValueField field) => WorksOnRotations;

    /// <summary>
    /// The kind this modifier's <c>Apply</c> sees for <paramref name="field"/> of a <paramref name="kind"/> value
    /// (<see cref="ModifierContext.Kind"/>): the action's kind when numeric; for a structured one, a rotation when the
    /// field is handed over as one (<see cref="TreatsAsRotation"/>), else the axis kind of the field's size. The runtime
    /// and <see cref="BindingValidator"/> both read it, so they agree on what a Branch's chains receive.
    /// </summary>
    [IgnoreMember]
    internal ActionValueKind ContextKindFor(ActionValueKind kind, ValueField field)
    {
        if (!ValueFields.IsStructured(kind)) return kind;
        field = ValueFields.Resolve(kind, field);
        if (RotationIn(field)) return ActionValueKind.Quaternion;
        int count = ValueFields.Slot(kind, field).Count;
        return count == 0 ? ActionValueKind.Axis3D : ValueKinds.AxisKind(count);   // a field the kind lacks: three axes
    }

    /// <summary>
    /// True for modifiers that read other actions (<see cref="CombineModifier"/>, <see cref="BranchModifier"/>…): their
    /// action is evaluated at the steps where what they read changes (at every step when that cannot be known), so it
    /// sees the other actions' changes in order. A project's own
    /// modifier that does not override this counts as reading other actions, since what it reads cannot be known;
    /// override it to return false when the modifier reads only its own value.
    /// </summary>
    public virtual bool ReadsOtherActions => BuiltInTypes.MayReadOtherActions(this);

    // The plugin reads this modifier's overridable members through these: a project's that throws there is put down to
    // it (StageGuard.Read), refusing the evaluation, or the binding while the plan is compiled or validated.
    [IgnoreMember]
    internal bool ReadsActions() => StageGuard.Read(this, ref _origin, nameof(ReadsOtherActions), static s => ((InputModifier)s).ReadsOtherActions, true);

    [IgnoreMember]
    internal bool SupportsKind(ActionValueKind kind) => StageGuard.Read(this, ref _origin, nameof(SupportedFieldsFor), kind, static (s, k) => ((InputModifier)s).SupportsValueKind(k), false);

    [IgnoreMember]
    internal bool SupportsField(ActionValueKind kind, ValueField field)
        => StageGuard.Read(this, ref _origin, nameof(SupportedFieldsFor), (kind, field), static (s, a) => ((InputModifier)s).Supports(a.kind, a.field), false);

    [IgnoreMember]
    internal ValueField FieldsFor(ActionValueKind kind) => StageGuard.Read(this, ref _origin, nameof(SupportedFieldsFor), kind, static (s, k) => ((InputModifier)s).SupportedFieldsFor(k), ValueField.None);

    [IgnoreMember]
    internal bool RotationIn(ValueField field) => StageGuard.Read(this, ref _origin, nameof(TreatsAsRotation), field, static (s, f) => ((InputModifier)s).TreatsAsRotation(f), false);

    /// <summary>The structured fields this modifier type can ever change (used to show <see cref="Field"/> in the Inspector).</summary>
    protected virtual ValueField StructuredFields => ValueField.None;

    /// <inheritdoc/>
    public override void _ValidateProperty(Godot.Collections.Dictionary property)
    {
        if (property["name"].AsString() == nameof(Field) && StructuredFields == ValueField.None)
            property["usage"] = (int)PropertyUsageFlags.NoEditor;
    }

    // The built-in modifiers' three-component form: X, Y and Z changed, W (of a 4D value or a quaternion) passed through.
    // Internal: the one extension signature is Apply(Vector4, in ModifierContext).
    internal virtual Vector3 ApplyXyz(Vector3 value, in ModifierContext context) => value;

    /// <summary>
    /// What the modifier does: returns the changed value for all four components. This is the one the pipeline calls
    /// (through <see cref="Run(Vector4, in ModifierContext)"/>) and the only one a modifier of your own overrides (a
    /// value of fewer components has the rest zero; return them unchanged). The default returns the value unchanged.
    /// </summary>
    /// <remarks>
    /// A new modifier needs only this one. Apply is never called for a disabled modifier. On a numeric action it is
    /// called only when the action's kind is supported (<see cref="SupportsValueKind"/>); on a structured action, only
    /// for a field it supports (<see cref="Supports"/>), and then <see cref="ModifierContext.Kind"/> is the field's own
    /// kind (<see cref="ActionValueKind.Axis1D"/> to <see cref="ActionValueKind.Axis4D"/>, or
    /// <see cref="ActionValueKind.Quaternion"/> for a field handed over as a rotation). A
    /// <see cref="ActionValueKind.Quaternion"/> action's value is made a unit rotation again once all its modifiers ran.
    /// </remarks>
    public virtual Vector4 Apply(Vector4 value, in ModifierContext context)
    {
        var xyz = ApplyXyz(new Vector3(value.X, value.Y, value.Z), context);
        return new Vector4(xyz.X, xyz.Y, xyz.Z, value.W);
    }

    /// <summary>
    /// Applies this modifier if it is <see cref="Enabled"/>; otherwise returns the value as it is and clears the
    /// context's memory (<see cref="ModifierMemory.Reset"/>), so the modifier starts afresh when enabled again. Call this,
    /// not Apply, to run a modifier from code — another modifier's chain, a tool, a test; override Apply, not this, to
    /// write one.
    /// </summary>
    /// <remarks>
    /// While an action is evaluated, a modifier of your own that throws, or returns a value that is not a finite number
    /// in every component, refuses the evaluation of the binding (or action) it belongs to: the binding gives no input
    /// that step, the modifiers after it do not run, its stage memories start over (custom state from
    /// <see cref="ModifierMemory.GetCustom{T}"/> too), and an action it was holding ends canceled
    /// (<see cref="InputEndReason.BindingChanged"/>), never released. Called from code outside an evaluation, it returns
    /// what <see cref="Apply"/> returns and an exception reaches the caller.
    /// </remarks>
    public Vector4 Run(Vector4 value, in ModifierContext context)
    {
        if (!Enabled)
        {
            context.Memory.Reset();
            return value;
        }
        return StageGuard.Evaluating ? RunEvaluating(value, context) : Apply(value, context);
    }

    /// <summary>Applies this modifier to a three-component value if it is enabled (W is zero going in and dropped coming out); as <see cref="Run(Vector4, in ModifierContext)"/> otherwise.</summary>
    public Vector3 Run(Vector3 value, in ModifierContext context)
    {
        if (!Enabled)
        {
            context.Memory.Reset();
            return value;
        }
        var input = new Vector4(value.X, value.Y, value.Z, 0f);
        var result = StageGuard.Evaluating ? RunEvaluating(input, context) : Apply(input, context);
        return new Vector3(result.X, result.Y, result.Z);
    }

    // Whether this modifier's type is the plugin's or a project's (null until first asked).
    private StageGuard.Origin _origin;

    // Inside an evaluation: a refused evaluation runs no further modifier; a project's modifier is guarded; every
    // result is checked: one that is not finite where the value given was refuses the evaluation before anything after
    // it sees it (a value not finite already, which the intake does not let through, is passed on as before).
    private Vector4 RunEvaluating(Vector4 value, in ModifierContext context)
    {
        if (StageGuard.Refused) return value;
        Vector4 result;
        if (StageGuard.IsProjects(this, ref _origin))
        {
            StageGuard.Enter();
            try { result = Apply(value, context); }
            catch (Exception e) when (StageGuard.Refusable(e))
            {
                StageGuard.Refuse(this, nameof(Apply), e);
                return value;
            }
            finally { StageGuard.Leave(); }
        }
        else if (StageGuard.InProjectCode)
        {
            try { result = Apply(value, context); }
            catch (Exception e) when (StageGuard.MarkInternal(e)) { throw; }
        }
        else result = Apply(value, context);
        if (!StageGuard.IsFinite(result) && StageGuard.IsFinite(value))
        {
            StageGuard.RefuseResult(this, nameof(Apply), StageGuard.NotFinite(result));
            return value;
        }
        return result;
    }
}

/// <summary>Number helpers shared by the built-in modifiers.</summary>
internal static class ModifierMath
{
    /// <summary>
    /// The value with every component that is not a finite number (NaN, an infinity) made zero: a modifier that keeps
    /// memory takes a broken sample as no input, so one bad reading cannot stay in its memory for good.
    /// </summary>
    public static Vector4 Finite(Vector4 v)
        => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z) && float.IsFinite(v.W) ? v
            : new Vector4(F(v.X), F(v.Y), F(v.Z), F(v.W));

    /// <inheritdoc cref="Finite(Vector4)"/>
    public static Vector3 Finite(Vector3 v)
        => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z) ? v : new Vector3(F(v.X), F(v.Y), F(v.Z));

    private static float F(float x) => float.IsFinite(x) ? x : 0f;
}
