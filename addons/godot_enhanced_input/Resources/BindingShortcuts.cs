using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Building bindings in code from text paths, with the common triggers and modifiers by name.
/// <code>
/// var gameplay = EnhancedInputMappingContext.Create("gameplay")
///     .Bind(move, "wasd", "pad:left_stick")
///     .Bind(jump, "key:space", "pad:a");
/// gameplay.Add(fire, "mouse:left").Pressed();
/// gameplay.Add(charge, "key:f").Hold(0.8f);
/// gameplay.Add(look, "pad:right_stick").Deadzone(0.15f).Scale(3f);
/// gameplay.Add(fire, "key:space").When(ActionHeldCondition.Of(aim));
/// </code>
/// A binding's shortcuts change it in place and tell the context it was added to, so users using that context pick
/// the change up at their next tick. Conditions go on with <see cref="ActionBinding.When"/> and
/// <see cref="ActionBinding.Unless"/>; anything that is not a modifier or trigger among the extras is refused before
/// anything is added.
/// </summary>
public partial class EnhancedInputMappingContext
{
    /// <summary>
    /// Adds a binding read from a source path (see <see cref="InputSourcePath"/>) and returns it. A path that is not
    /// one (<see cref="FormatException"/>) or an extra that is not a modifier or trigger (<see cref="ArgumentException"/>)
    /// adds nothing.
    /// </summary>
    [IgnoreMember]
    public ActionBinding Add(EnhancedInputAction action, string path, params Resource[] modifiersAndTriggers)
        => Add(action, InputSourcePath.Parse(path), modifiersAndTriggers);

    /// <summary>
    /// Binds an action to one or more source paths ("key:space", "pad:a", "wasd") and returns the context. Every path is
    /// read first: when one is not a path (<see cref="FormatException"/>), none is added, so a corrected retry adds
    /// each once.
    /// </summary>
    [IgnoreMember]
    public EnhancedInputMappingContext Bind(EnhancedInputAction action, params string[] paths)
    {
        if (paths == null || paths.Length == 0) return this;
        var sources = new InputSource[paths.Length];
        for (int i = 0; i < paths.Length; i++) sources[i] = InputSourcePath.Parse(paths[i]);
        foreach (var source in sources) Adopt(ActionBinding.Create(action, source));
        NotifyBindingsChanged();
        return this;
    }
}

public partial class ActionBinding
{
    /// <summary>
    /// Adds modifiers and triggers (in order) and returns the binding. Every extra is checked first: a condition
    /// (use <see cref="When"/> or <see cref="Unless"/>), a null or any other resource throws
    /// <see cref="ArgumentException"/> naming it, and nothing is added.
    /// </summary>
    [IgnoreMember]
    public ActionBinding With(params Resource[] modifiersAndTriggers)
    {
        AddExtras(modifiersAndTriggers, nameof(modifiersAndTriggers));
        Edited();
        return this;
    }

    // Puts modifiers and triggers on the binding in order, once every one is known to be one.
    [IgnoreMember]
    internal void AddExtras(Resource[] extras, string parameter)
    {
        if (extras == null || extras.Length == 0) return;
        for (int i = 0; i < extras.Length; i++)
        {
            var extra = extras[i];
            switch (extra)
            {
                case InputModifier or InputTrigger: break;
                case null: throw new ArgumentException($"Extra {i} is null: a binding takes modifiers and triggers.", parameter);
                case InputCondition: throw new ArgumentException($"Extra {i} is a condition ({extra.GetType().Name}): put it on the binding with .When(condition) or .Unless(condition).", parameter);
                default: throw new ArgumentException($"Extra {i} is a {extra.GetType().Name}, not a modifier or trigger.", parameter);
            }
        }
        foreach (var extra in extras)
        {
            if (extra is InputModifier modifier) ModifierList.Add(modifier);
            else TriggerList.Add((InputTrigger)extra);
        }
    }

    // Instance ids avoid retaining owners that already hold a reference to this binding.
    private System.Collections.Generic.List<ulong> _ownerIds;

    /// <summary>Notes a context that holds this binding (a binding resource may be shared by several).</summary>
    [IgnoreMember]
    internal void BelongsTo(Resource owner)
    {
        if (owner == null) return;
        ulong id = owner.GetInstanceId();
        _ownerIds ??= new System.Collections.Generic.List<ulong>(1);
        if (!_ownerIds.Contains(id)) _ownerIds.Add(id);
    }

    /// <summary>Invalidates the plans of users using a context or layout that still holds the binding.</summary>
    [IgnoreMember]
    internal void Edited()
    {
        if (_ownerIds == null) return;
        for (int i = _ownerIds.Count - 1; i >= 0; i--)
        {
            switch (GodotObject.InstanceFromId(_ownerIds[i]))
            {
                case EnhancedInputMappingContext context when context.BindingList.Items.Contains(this):
                    context.NotifyBindingsChanged();
                    break;
                case InputBindingLayout layout when layout.ContainsAddedBinding(this):
                    layout.NotifyChanged();
                    break;
                default:
                    _ownerIds.RemoveAt(i);
                    break;
            }
        }
    }

    /// <summary>Fires once when the input goes down (<see cref="PressedTrigger"/>).</summary>
    [IgnoreMember]
    public ActionBinding Pressed() => With(new PressedTrigger());

    /// <summary>Fires once when the input is let go (<see cref="ReleasedTrigger"/>).</summary>
    [IgnoreMember]
    public ActionBinding Released() => With(new ReleasedTrigger());

    /// <summary>Fires after the input is held for <paramref name="seconds"/> (<see cref="HoldTrigger"/>).</summary>
    [IgnoreMember]
    public ActionBinding Hold(float seconds = 0.5f, bool oneShot = false) => With(new HoldTrigger { HoldSeconds = seconds, OneShot = oneShot });

    /// <summary>
    /// Fires on a release within <paramref name="seconds"/> of the press (<see cref="TapTrigger"/>); with
    /// <paramref name="taps"/> above 1, on the release that completes that many taps (2: a double tap).
    /// </summary>
    [IgnoreMember]
    public ActionBinding Tap(float seconds = 0.2f, int taps = 1) => With(new TapTrigger { TapSeconds = seconds, Taps = taps });

    /// <summary>
    /// Fires only while <paramref name="condition"/> holds (<see cref="ConditionTrigger"/>, Require); with
    /// <paramref name="atPress"/>, only if it already held when the input went down (modifier-first chords).
    /// </summary>
    [IgnoreMember]
    public ActionBinding When(InputCondition condition, bool atPress = false)
        => With(new ConditionTrigger { Condition = condition, CheckAt = atPress ? ConditionCheck.AtPress : ConditionCheck.Always });

    /// <summary>Stays quiet while <paramref name="condition"/> holds (<see cref="ConditionTrigger"/>, Block).</summary>
    [IgnoreMember]
    public ActionBinding Unless(InputCondition condition)
        => With(new ConditionTrigger { Condition = condition, Mode = ConditionTriggerMode.Block });

    /// <summary>Ignores small movement (<see cref="DeadzoneModifier"/>, radial).</summary>
    [IgnoreMember]
    public ActionBinding Deadzone(float lower = 0.2f, float upper = 1f) => With(new DeadzoneModifier { Lower = lower, Upper = upper });

    /// <summary>Multiplies the value, every component of it (<see cref="ScaleModifier"/>, W of 4D values too).</summary>
    [IgnoreMember]
    public ActionBinding Scale(float factor) => With(new ScaleModifier { Scale = new Vector3(factor, factor, factor), ScaleW = factor });

    /// <summary>Flips the value (<see cref="NegateModifier"/>).</summary>
    [IgnoreMember]
    public ActionBinding Negate() => With(new NegateModifier());
}
