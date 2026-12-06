using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Editing helpers shared by the editor dock and tools: the modifier and trigger types available,
/// creating them by name, reading and writing a binding's groups, and short descriptions for lists.
/// </summary>
public static class BindingEditing
{
    private static List<Type> _modifiers, _allModifiers;
    private static List<Type> _triggers, _allTriggers;

    /// <summary>
    /// Every concrete modifier type to offer (built-in and the project's own), without those another one now covers
    /// (<see cref="SupersededAttribute"/>: they still load and work).
    /// </summary>
    public static IReadOnlyList<Type> ModifierTypes => _modifiers ??= Offered(AllModifierTypes);

    /// <summary>Every concrete trigger type to offer (built-in and the project's own).</summary>
    public static IReadOnlyList<Type> TriggerTypes => _triggers ??= Offered(AllTriggerTypes);

    private static List<Type> AllModifierTypes => _allModifiers ??= Find(typeof(InputModifier));
    private static List<Type> AllTriggerTypes => _allTriggers ??= Find(typeof(InputTrigger));

    private static List<Type> Offered(List<Type> types)
        => types.Where(t => !Attribute.IsDefined(t, typeof(SupersededAttribute), inherit: false)).ToList();

    /// <summary>The type that now covers a superseded modifier or trigger type, or null.</summary>
    public static Type SupersededBy(Type type)
        => type != null && Attribute.GetCustomAttribute(type, typeof(SupersededAttribute), inherit: false) is SupersededAttribute s ? s.By : null;

    private static readonly Dictionary<Type, InputModifier> _modifierSamples = new();

    /// <summary>Whether a modifier type can be used on actions of a kind (see <see cref="InputModifier.SupportsValueKind"/>).</summary>
    public static bool ModifierSupports(Type modifierType, ActionValueKind kind)
    {
        if (!_modifierSamples.TryGetValue(modifierType, out var sample))
            _modifierSamples[modifierType] = sample = Activator.CreateInstance(modifierType) as InputModifier;
        return sample == null || sample.SupportsValueKind(kind);
    }

    /// <summary>The modifier types that can be used on actions of a kind (all of them for numeric kinds).</summary>
    public static List<Type> ModifierTypesFor(ActionValueKind kind)
    {
        var types = new List<Type>();
        foreach (var type in ModifierTypes)
            if (ModifierSupports(type, kind)) types.Add(type);
        return types;
    }

    /// <summary>Forgets the cached type lists (after the project's code was rebuilt).</summary>
    public static void Rescan()
    {
        _modifiers = _allModifiers = null;
        _triggers = _allTriggers = null;
    }

    private static List<Type> Find(Type baseType)
    {
        var list = new List<Type>();
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type[] types;
            try { types = assembly.GetTypes(); }
            catch (System.Reflection.ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); }
            catch { continue; }
            foreach (var t in types)
                if (!t.IsAbstract && baseType.IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) != null && list.All(x => x.FullName != t.FullName))
                    list.Add(t);
        }
        list.Sort((a, b) => string.Compare(ShortName(a), ShortName(b), StringComparison.Ordinal));
        return list;
    }

    /// <summary>"HoldTrigger" → "Hold", "DeadzoneModifier" → "Deadzone", "ActionHeldCondition" → "ActionHeld".</summary>
    public static string ShortName(Type type)
    {
        var name = type.Name;
        foreach (var suffix in new[] { "Modifier", "Trigger", "Condition", "Node" })
            if (name.Length > suffix.Length && name.EndsWith(suffix, StringComparison.Ordinal)) return name[..^suffix.Length];
        return name;
    }

    /// <summary>A short name for a modifier or trigger resource.</summary>
    public static string ShortName(Resource resource) => resource == null ? "(empty)" : ShortName(resource.GetType());

    /// <summary>
    /// Creates a modifier or trigger by its short or full type name, or null. A short name both have ("Hysteresis") gives
    /// the modifier: use <see cref="CreateModifier"/> or <see cref="CreateTrigger"/> to choose.
    /// </summary>
    public static Resource Create(string name) => (Resource)CreateModifier(name) ?? CreateTrigger(name);

    /// <summary>Creates a modifier by its short or full type name ("Deadzone", "DeadzoneModifier"), or null.</summary>
    public static InputModifier CreateModifier(string name) => (InputModifier)CreateFrom(AllModifierTypes, name);

    /// <summary>Creates a trigger by its short or full type name ("Hold", "HoldTrigger"), or null.</summary>
    public static InputTrigger CreateTrigger(string name) => (InputTrigger)CreateFrom(AllTriggerTypes, name);

    private static object CreateFrom(List<Type> types, string name)
    {
        foreach (var t in types)
            if (ShortName(t) == name || t.Name == name) return Activator.CreateInstance(t);
        return null;
    }

    /// <summary>Whether a binding is a macro: no input of its own, and a Sequence trigger whose steps fire it.</summary>
    public static bool IsMacro(ActionBinding binding)
        => binding != null && (binding.Source == null || binding.Source.Kind == SourceKind.None)
           && binding.Triggers != null && binding.Triggers.Any(t => t is SequenceTrigger);

    /// <summary>What kind of macro a binding is, from its steps: "Chord macro", "Motion macro", "Charge macro", "Sequence macro".</summary>
    public static string MacroType(ActionBinding binding)
    {
        var sequence = binding?.Triggers?.OfType<SequenceTrigger>().FirstOrDefault()?.Sequence;
        var steps = sequence?.Nodes.Where(n => n is { IsStep: true } and not StartNode and not EndNode).ToList() ?? new List<SequenceNode>();
        var inputs = steps.Where(n => n.TakesValue || n is ChordNode).ToList();
        if (inputs.Count == 1 && inputs[0] is ChordNode) return "Chord macro";
        if (steps.OfType<MotionNode>().Any(m => m.Kind == MotionKind.Charge)) return "Charge macro";
        if (steps.OfType<MotionNode>().Any()) return "Motion macro";
        return steps.Count == 0 ? "Macro" : "Sequence macro";
    }

    /// <summary>Groups as "a, b".</summary>
    public static string GroupsText(ActionBinding binding) => binding?.Groups == null ? string.Empty : string.Join(", ", binding.Groups);

    /// <summary>Parses "a, b" into groups (empty entries dropped).</summary>
    public static string[] ParseGroups(string text)
        => (text ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>The binding's input as a text path ("none" when empty).</summary>
    public static string PathOf(InputSource source) => source == null ? "none" : InputSourcePath.Format(source);

    /// <summary>
    /// Settings a source path does not spell out (the opposing-input rules), carried from the source a
    /// typed path replaces, so retyping a path keeps them.
    /// </summary>
    public static InputSource KeepSettings(InputSource parsed, InputSource previous)
    {
        if (parsed == null || previous == null) return parsed;
        parsed.Opposing = previous.Opposing;
        parsed.OpposingVertical = previous.OpposingVertical;
        return parsed;
    }

    /// <summary>Parses a text path; null with an error message when it is not one.</summary>
    public static InputSource TryParsePath(string text, out string error)
    {
        error = null;
        try { return InputSourcePath.Parse(text); }
        catch (FormatException e) { error = e.Message; return null; }
    }

    /// <summary>Which device family a source belongs to, for icons and filters.</summary>
    public static InputDeviceKind DeviceKindOf(InputSource source) => source?.Kind switch
    {
        SourceKind.JoyButton or SourceKind.JoyAxis or SourceKind.JoyStick or SourceKind.JoyTouchpad => InputDeviceKind.Joypad,
        SourceKind.Motion when !source.MotionOfHandheld => InputDeviceKind.Joypad,
        SourceKind.Touch or SourceKind.Gesture or SourceKind.Virtual => InputDeviceKind.Touch,
        SourceKind.Motion => InputDeviceKind.Touch,
        SourceKind.Pen => InputDeviceKind.Pen,
        SourceKind.DeviceControl => InputDeviceKind.Custom,
        SourceKind.Composite => LastPartKind(source),
        SourceKind.None or null => InputDeviceKind.Other,
        _ => InputDeviceKind.KeyboardMouse,
    };

    // A composite's family: its last part's (the input that does the work); none for a composite holding itself.
    private static InputDeviceKind LastPartKind(InputSource source)
    {
        if (source.Parts.Count == 0 || !InputSource.EnterParts()) return InputDeviceKind.Other;
        try { return DeviceKindOf(source.Parts[^1]); }
        finally { InputSource.LeaveParts(); }
    }

    /// <summary>"Hold · Deadzone · groups: pad · rebind: jump".</summary>
    public static string Summary(ActionBinding binding)
    {
        if (binding == null) return string.Empty;
        var parts = new List<string>();
        foreach (var m in binding.Modifiers) parts.Add(ShortName(m));
        foreach (var t in binding.Triggers) parts.Add(ShortName(t));
        if (binding.Groups is { Length: > 0 }) parts.Add($"groups: {string.Join(",", binding.Groups)}");
        if (binding.IsRebindable) parts.Add($"rebind: {binding.RebindId}");
        return string.Join("  ·  ", parts);
    }

    /// <summary>Every action bound in these contexts, by name.</summary>
    public static List<EnhancedInputAction> ActionsIn(IEnumerable<EnhancedInputMappingContext> contexts)
    {
        var list = new List<EnhancedInputAction>();
        foreach (var context in contexts)
            foreach (var binding in context.Bindings)
                if (binding?.Action != null && !list.Contains(binding.Action)) list.Add(binding.Action);
        list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return list;
    }

    /// <summary>Whether a binding matches a search text (action, input path, groups, rebind id, modifiers, triggers).</summary>
    public static bool Matches(ActionBinding binding, string search)
    {
        if (string.IsNullOrWhiteSpace(search)) return true;
        if (binding == null) return false;
        var s = search.Trim();
        bool Has(string text) => text != null && text.Contains(s, StringComparison.OrdinalIgnoreCase);
        return Has(binding.Action?.Name) || Has(PathOf(binding.Source)) || Has(GroupsText(binding)) || Has(binding.RebindId) || Has(Summary(binding))
            || (binding.Source != null && Has(InputPrompts.GetName(binding.Source)));
    }
}
