using System.Collections.Generic;

namespace GodotEnhancedInput;

/// <summary>How serious a problem found by <see cref="BindingValidator"/> is.</summary>
public enum IssueSeverity
{
    /// <summary>Worth a look; often intentional.</summary>
    Info,
    /// <summary>Probably a mistake.</summary>
    Warning,
    /// <summary>Cannot work as set up.</summary>
    Error,
}

/// <summary>One problem in a set of binding contexts.</summary>
public sealed class BindingIssue
{
    /// <summary>How serious it is.</summary>
    public IssueSeverity Severity { get; init; }
    /// <summary>What is wrong, for people.</summary>
    public string Message { get; init; } = string.Empty;
    /// <summary>The context it is in.</summary>
    public EnhancedInputMappingContext Context { get; init; }
    /// <summary>The binding concerned, if any.</summary>
    public ActionBinding Binding { get; init; }
    /// <summary>The binding's index in its context (−1 when not about one binding).</summary>
    public int BindingIndex { get; init; } = -1;
    /// <summary>The action concerned, if any.</summary>
    public EnhancedInputAction Action { get; init; }
    /// <summary>Which check found it: a stable code (see <see cref="IssueRules"/>), the same across versions.</summary>
    public string Rule { get; init; } = string.Empty;
    /// <summary>The check's name, for people ("Shared rebind id").</summary>
    public string RuleTitle => IssueRules.TitleOf(Rule);

    /// <summary>
    /// What within the binding or action the issue is about, when one rule can find several there ("modifier 2",
    /// "trigger 1 step 3", the other action an input also drives); empty otherwise.
    /// </summary>
    public string Subject { get; init; } = string.Empty;

    /// <summary>
    /// Identifies this issue across edits and reloads: its rule, its action and its binding's input (not the
    /// binding's index, so reordering keeps it), then its <see cref="Subject"/> when it has one, so marking one
    /// issue never hides another. What <see cref="EnhancedInputMappingContext.IntentionalIssues"/> and
    /// <see cref="EnhancedInputAction.IntentionalIssues"/> store.
    /// </summary>
    public string Key
    {
        get
        {
            string key = $"{Rule}|{Action?.Name ?? string.Empty}|{(Binding?.Source == null ? string.Empty : InputSourcePath.Format(Binding.Source))}";
            return string.IsNullOrEmpty(Subject) ? key : $"{key}|{Subject}";
        }
    }

    /// <summary>Marked as intentional (by its context, or for action issues by its action): kept, but out of the way.</summary>
    public bool IsIntentional { get; internal set; }

    /// <inheritdoc/>
    public override string ToString()
    {
        var where = Context == null ? string.Empty : BindingIndex >= 0 ? $"{Context.Name} #{BindingIndex}: " : $"{Context.Name}: ";
        return $"[{Severity}] {where}{Message}";
    }
}

/// <summary>
/// Looks for mistakes in binding contexts before the game runs: bindings without an action or input,
/// empty modifier and trigger slots, chords and combos that point nowhere, inputs that drive two
/// unrelated actions in one context, ambiguous rebind ids, unnamed or same-named actions, and actions
/// whose value kind cannot be filled by the input bound to them. Used by the editor dock; also handy
/// in a test that keeps a project's contexts clean.
/// </summary>
public static class BindingValidator
{
    // Adds an issue: its severity, rule and message, and what it is about when a rule can find several (see BindingIssue.Subject).
    private delegate void AddIssue(IssueSeverity severity, string rule, string message, string subject = "");

    /// <summary>Checks the given contexts together (chord actions may live in another context).</summary>
    public static List<BindingIssue> Validate(IEnumerable<EnhancedInputMappingContext> contexts)
    {
        var issues = new List<BindingIssue>();
        var list = new List<EnhancedInputMappingContext>();
        foreach (var context in contexts)
            if (context != null) list.Add(context);

        var bound = new HashSet<EnhancedInputAction>();
        var actions = new List<EnhancedInputAction>();
        foreach (var context in list)
            foreach (var binding in context.Bindings)
                if (binding?.Action != null && bound.Add(binding.Action)) actions.Add(binding.Action);

        foreach (var context in list) CheckContext(context, bound, issues);
        CheckActions(actions, bound, issues);
        foreach (var issue in issues)
        {
            var marks = issue.Context != null ? issue.Context.IntentionalIssues : issue.Action?.IntentionalIssues;
            if (marks != null && System.Array.IndexOf(marks, issue.Key) >= 0) issue.IsIntentional = true;
        }
        return issues;
    }

    private static void CheckContext(EnhancedInputMappingContext context, HashSet<EnhancedInputAction> bound, List<BindingIssue> issues)
    {
        var bindings = context.Bindings;
        if (bindings.Count == 0)
            issues.Add(new BindingIssue { Severity = IssueSeverity.Info, Context = context, Rule = IssueRules.EmptyContext, Message = "The context has no bindings." });

        var rebindIds = new Dictionary<string, int>();
        for (int i = 0; i < bindings.Count; i++)
        {
            var binding = bindings[i];
            void Add(IssueSeverity severity, string rule, string message, string subject = "")
                => issues.Add(new BindingIssue { Severity = severity, Context = context, Binding = binding, BindingIndex = i, Action = binding?.Action, Rule = rule, Message = message, Subject = subject });

            if (binding == null) { Add(IssueSeverity.Warning, IssueRules.EmptySlot, "Empty binding slot.", $"slot {i}"); continue; }
            if (binding.Action == null) Add(IssueSeverity.Error, IssueRules.NoAction, "The binding has no action.");
            if (binding.Source == null || binding.Source.Kind == SourceKind.None)
                Add(binding.IsRebindable ? IssueSeverity.Info : IssueSeverity.Warning, IssueRules.NoInput,
                    binding.IsRebindable ? "No default input (left for the player to choose)." : "The binding has no input.");

            CheckLists(binding.Modifiers, binding.Triggers, bound, Add);
            if (binding.Action != null) CheckStructuredBinding(binding, Add);

            if (binding.Action != null && binding.Source != null && binding.Source.Kind != SourceKind.None)
            {
                int needed = Dimensions(binding.Action.ValueKind);
                int given = Dimensions(binding.Source);
                if (given < needed && !HasSwizzle(binding.Modifiers))
                    Add(IssueSeverity.Info, IssueRules.FewerAxes, $"{Describe(binding.Source)} gives {given} axis value(s) but {binding.Action.Name} is {binding.Action.ValueKind}; only the first axis moves (add a swizzle to use another).");
            }

            // A limit to some controllers only acts on pad input.
            if (binding.Controllers != ControllerTypes.None && binding.Source != null && binding.Source.Kind != SourceKind.None && !ReadsPad(binding.Source))
                Add(IssueSeverity.Info, IssueRules.ControllersWithoutPad, $"{Describe(binding.Source)} reads no pad or XR controller: limiting it to {ControllerTypeSets.Describe(binding.Controllers)} changes nothing.");

            if (binding.IsRebindable)
            {
                if (rebindIds.TryGetValue(binding.RebindId, out var first) && bindings[first]?.Action != binding.Action)
                    Add(IssueSeverity.Warning, IssueRules.SharedRebindId, $"Rebind id \"{binding.RebindId}\" is also used by binding #{first} for another action.");
                else rebindIds.TryAdd(binding.RebindId, i);
            }

            // Two plain bindings of one input to different actions in the same context both fire.
            for (int j = 0; j < i; j++)
            {
                var other = bindings[j];
                if (other?.Action == null || binding.Action == null || other.Source == null || binding.Source == null) continue;
                // An Xbox mapping and a PlayStation mapping of one button never fire together.
                if (!ControllerTypeSets.Overlap(binding.Controllers, other.Controllers)) continue;
                if (!binding.Source.Overlaps(other.Source)) continue;
                if (other.Action == binding.Action)
                {
                    if (InputSourceJson.SameInput(other.Source, binding.Source))
                        Add(IssueSeverity.Info, IssueRules.DuplicateInput, $"{Describe(binding.Source)} is bound to {binding.Action.Name} twice (also #{j}).");
                    continue;
                }
                if (IsPlain(binding) && IsPlain(other))
                    Add(IssueSeverity.Warning, IssueRules.InputDrivesTwoActions, $"{Describe(binding.Source)} drives both {binding.Action.Name} and {other.Action.Name} (#{j}) in this context.", other.Action.Name);
            }
        }
    }

    private static void CheckActions(List<EnhancedInputAction> actions, HashSet<EnhancedInputAction> bound, List<BindingIssue> issues)
    {
        var names = new Dictionary<string, EnhancedInputAction>();
        foreach (var action in actions)
        {
            void Add(IssueSeverity severity, string rule, string message, string subject = "")
                => issues.Add(new BindingIssue { Severity = severity, Action = action, Rule = rule, Message = message, Subject = subject });

            if (string.IsNullOrEmpty(action.Name)) Add(IssueSeverity.Warning, IssueRules.UnnamedAction, "An action has no name (lookups by name, recordings and saved settings need one).");
            else if (names.TryGetValue(action.Name, out var other) && other != action) Add(IssueSeverity.Warning, IssueRules.DuplicateActionName, $"Two different actions are named \"{action.Name}\".");
            else names[action.Name] = action;

            CheckLists(action.Modifiers, action.Triggers, bound, (severity, rule, message, subject) => Add(severity, rule, $"{action.Name}: {message}", subject));
            CheckStructuredAction(action, (severity, rule, message, subject) => Add(severity, rule, $"{action.Name}: {message}", subject));
        }
    }

    // ------------------------------------------------------------------
    //  Structured values (poses, rays, contacts, pens, options, integers)
    // ------------------------------------------------------------------

    private static void CheckStructuredBinding(ActionBinding binding, AddIssue add)
    {
        var action = binding.Action;
        var kind = action.ValueKind;
        CheckFields(kind, binding.Modifiers, binding.Triggers, add);
        var source = binding.Source;
        if (source == null || source.Kind == SourceKind.None) return;

        bool button = source.Kind is SourceKind.Key or SourceKind.MouseButton or SourceKind.JoyButton or SourceKind.KeyAxis1D or SourceKind.KeyAxis2D;
        switch (kind)
        {
            case ActionValueKind.Skeleton when button:
                add(IssueSeverity.Error, IssueRules.WrongSource, $"{Describe(source)} cannot give a skeleton: bind a backend's skeleton (@xr:hand, @xr:body).");
                break;
            case ActionValueKind.Skeleton or ActionValueKind.Custom when source.Kind != SourceKind.DeviceControl:
                add(IssueSeverity.Warning, IssueRules.NoRecord, $"{Describe(source)} carries no record: a {kind} action gets its {(kind == ActionValueKind.Skeleton ? "skeleton" : "record")} from a backend control (SetSkeleton / SetCustom).");
                break;
            case ActionValueKind.Pose3D or ActionValueKind.Pose2D or ActionValueKind.Ray3D when button:
                add(IssueSeverity.Error, IssueRules.WrongSource, $"{Describe(source)} cannot give a {kind}: bind a tracked pose (pose(@xr:aim)), a ray (ray(@xr:aim), ray(mouse:position)) or virtual controls.");
                break;
            case ActionValueKind.TouchContact when !(source.Kind == SourceKind.Touch && source.TouchChannel == TouchChannel.Contact):
                add(IssueSeverity.Warning, IssueRules.PositionOnly, $"{Describe(source)} only gives a position: contact phases, pressure and the finger come from touch:contact.");
                break;
            case ActionValueKind.PenSample when !(source.Kind == SourceKind.Pen && source.PenChannel == PenChannel.Sample):
                add(IssueSeverity.Warning, IssueRules.PositionOnly, $"{Describe(source)} only gives a position: pressure, tilt and the eraser come from pen:sample.");
                break;
            case ActionValueKind.Enum when action.Selection != EnumSelection.Direct:
                if (string.IsNullOrEmpty(binding.OptionId))
                    add(IssueSeverity.Error, IssueRules.NoOption, $"The binding selects no option of {action.Name} (set its option id).");
                else if (action.IndexOfOption(binding.OptionId) < 0)
                    add(IssueSeverity.Error, IssueRules.UnknownOption, $"Option \"{binding.OptionId}\" is not one of {action.Name}'s options.");
                break;
        }

        if (source.IsSampleComposite && !source.AllowMixedDevices && NamesSeveralDevices(source))
            add(IssueSeverity.Error, IssueRules.MixedDevices, $"{Describe(source)} reads its parts from different devices: one sample must come from one device (turn on Allow Mixed Devices if this rig is intended).");
    }

    private static void CheckStructuredAction(EnhancedInputAction action, AddIssue add)
    {
        var kind = action.ValueKind;
        CheckFields(kind, action.Modifiers, action.Triggers, add);
        if (ValueFields.IsStructured(kind) && action.Accumulation != ValueAccumulation.Strongest)
            add(IssueSeverity.Info, IssueRules.AccumulationIgnored, $"Accumulation does not apply to {kind} actions: one binding's whole sample is the value.");
        if (kind == ActionValueKind.Enum)
        {
            if (action.Options == null || action.Options.Count == 0) add(IssueSeverity.Error, IssueRules.NoOptions, "An enum action has no options.");
            else
            {
                var ids = new HashSet<string>();
                foreach (var option in action.Options)
                {
                    if (option == null || string.IsNullOrEmpty(option.Id)) add(IssueSeverity.Error, IssueRules.OptionWithoutId, "An option has no id.");
                    else if (!ids.Add(option.Id)) add(IssueSeverity.Error, IssueRules.DuplicateOptionId, $"Option id \"{option.Id}\" is used twice.");
                }
                if (!string.IsNullOrEmpty(action.DefaultOptionId) && action.IndexOfOption(action.DefaultOptionId) < 0)
                    add(IssueSeverity.Warning, IssueRules.UnknownDefaultOption, $"Default option \"{action.DefaultOptionId}\" is not one of the options (the first is used).");
            }
        }
        if (kind == ActionValueKind.Integer && action.ClampInteger && action.IntegerMinimum > action.IntegerMaximum)
            add(IssueSeverity.Warning, IssueRules.IntegerRangeSwapped, "The integer minimum is larger than its maximum (they are swapped).");
    }

    /// <summary>Modifiers and triggers pointed at fields the kind does not have, or that cannot change them.</summary>
    private static void CheckFields(ActionValueKind kind, Godot.Collections.Array<InputModifier> modifiers, Godot.Collections.Array<InputTrigger> triggers, AddIssue add)
    {
        if (!ValueFields.IsStructured(kind)) return;
        if (modifiers != null)
            for (int m = 0; m < modifiers.Count; m++)
            {
                var modifier = modifiers[m];
                if (modifier == null) continue;
                var field = ValueFields.Resolve(kind, modifier.Field);
                if (!modifier.SupportsValueKind(kind))
                    add(IssueSeverity.Error, IssueRules.UnsupportedModifier, $"{InputProfiler.NameOf(modifier)} does not work on {kind} values (it is skipped).", $"modifier {m + 1}");
                else if (!modifier.Supports(kind, field))
                    add(IssueSeverity.Error, IssueRules.UnsupportedModifier, $"{InputProfiler.NameOf(modifier)} cannot change the {field} of a {kind} value (it is skipped; it can change: {modifier.SupportedFieldsFor(kind)}).", $"modifier {m + 1}");
            }
        if (triggers != null)
            for (int t = 0; t < triggers.Count; t++)
            {
                var trigger = triggers[t];
                if (trigger != null && trigger.SupportsFieldTargeting && !ValueFields.Has(kind, ValueFields.Resolve(kind, trigger.Field)))
                    add(IssueSeverity.Warning, IssueRules.MissingTriggerField, $"{InputProfiler.NameOf(trigger)} looks at {trigger.Field}, which a {kind} value does not have (it reads zero).", $"trigger {t + 1}");
            }
    }

    private static bool NamesSeveralDevices(InputSource source)
    {
        int device = int.MinValue;
        foreach (var part in source.Parts)
        {
            if (part == null) continue;
            var keys = new List<SourceKey>();
            part.CollectKeys(keys);
            foreach (var key in keys)
            {
                if (!key.IsPerDevice || key.Device == SourceKey.AnyDevice) continue;
                if (device == int.MinValue) device = key.Device;
                else if (device != key.Device) return true;
            }
        }
        return false;
    }

    private static void CheckLists(
        Godot.Collections.Array<InputModifier> modifiers,
        Godot.Collections.Array<InputTrigger> triggers,
        HashSet<EnhancedInputAction> bound,
        AddIssue add)
    {
        if (modifiers != null)
            for (int m = 0; m < modifiers.Count; m++)
                if (modifiers[m] == null) add(IssueSeverity.Warning, IssueRules.EmptySlot, "Empty modifier slot.", $"modifier {m + 1}");
        if (triggers == null) return;
        for (int t = 0; t < triggers.Count; t++)
        {
            string at = $"trigger {t + 1}";
            switch (triggers[t])
            {
                case null:
                    add(IssueSeverity.Warning, IssueRules.EmptySlot, "Empty trigger slot.", at);
                    break;
                case ChordTrigger chord when chord.ChordAction == null:
                    add(IssueSeverity.Error, IssueRules.MissingTriggerAction, "A chord trigger has no action to wait for.", at);
                    break;
                case ChordTrigger chord when !bound.Contains(chord.ChordAction):
                    add(IssueSeverity.Warning, IssueRules.UnboundTriggerAction, $"Chord action {chord.ChordAction.Name} is not bound in any of these contexts.", at);
                    break;
                case ChordBlockerTrigger blocker when blocker.BlockingAction == null:
                    add(IssueSeverity.Error, IssueRules.MissingTriggerAction, "A chord blocker has no action.", at);
                    break;
                case ComboTrigger combo:
                    if (combo.Steps.Count == 0) add(IssueSeverity.Error, IssueRules.EmptyCombo, "A combo trigger has no steps.", at);
                    for (int s = 0; s < combo.Steps.Count; s++)
                    {
                        var step = combo.Steps[s];
                        if (step?.Action == null) add(IssueSeverity.Error, IssueRules.MissingTriggerAction, "A combo step has no action.", $"{at} step {s + 1}");
                        else if (!bound.Contains(step.Action)) add(IssueSeverity.Warning, IssueRules.UnboundTriggerAction, $"Combo step {step.Action.Name} is not bound in any of these contexts.", $"{at} step {s + 1}");
                    }
                    break;
            }
        }
    }

    private static bool IsPlain(ActionBinding binding)
        => !HasAny(binding.Triggers) && !HasAny(binding.Action.Triggers);

    private static bool HasAny(Godot.Collections.Array<InputTrigger> triggers)
    {
        if (triggers == null) return false;
        foreach (var t in triggers)
            if (t != null) return true;
        return false;
    }

    private static bool HasSwizzle(Godot.Collections.Array<InputModifier> modifiers)
    {
        if (modifiers == null) return false;
        foreach (var m in modifiers)
            if (m is SwizzleModifier) return true;
        return false;
    }

    private static int Dimensions(ActionValueKind kind) => kind switch
    {
        ActionValueKind.Axis2D => 2,
        ActionValueKind.Axis3D => 3,
        ActionValueKind.Axis4D => 4,
        _ => 1,
    };

    /// <summary>How many axes a source fills (1 for buttons and single axes).</summary>
    public static int Dimensions(InputSource source)
    {
        if (source == null) return 0;
        switch (source.Kind)
        {
            case SourceKind.KeyAxis2D:
            case SourceKind.MouseMotion:
            case SourceKind.MousePosition:
            case SourceKind.MouseWheel:
            case SourceKind.JoyStick:
                return 2;
            case SourceKind.Motion:
                return 3;
            case SourceKind.JoyTouchpad:
                return source.TouchpadChannel is TouchpadChannel.Position or TouchpadChannel.SecondPosition ? 2 : 1;
            case SourceKind.Composite when source.IsAxisComposite:
                return source.CompositeMode switch
                {
                    CompositeMode.Axis1D => 1,
                    CompositeMode.Axis2D => 2,
                    CompositeMode.Axis3D => 3,
                    _ => 4,
                };
            case SourceKind.Composite:
            case SourceKind.Touch:
            case SourceKind.Gesture:
            case SourceKind.Virtual:
            case SourceKind.DeviceControl:
            case SourceKind.InputMapAction:
            case SourceKind.Pen:
                return 4;   // can carry any shape; not checked
            default:
                return 1;
        }
    }

    private static string Describe(InputSource source) => InputSourcePath.Format(source);

    private static bool ReadsPad(InputSource source)
    {
        var keys = new List<SourceKey>();
        source.CollectKeys(keys);
        foreach (var key in keys)
            if (key.IsJoypad || (key.Kind == RawKind.DeviceControl && key.Name != null && key.Name.StartsWith(XRInputBackend.DeviceType + "/", System.StringComparison.Ordinal)))
                return true;
        return false;
    }
}

/// <summary>
/// The stable codes of <see cref="BindingValidator"/>'s checks (<see cref="BindingIssue.Rule"/>) and their names.
/// Codes never change; marks of intentional issues refer to them.
/// </summary>
public static class IssueRules
{
#pragma warning disable CS1591   // each is named by its title below
    public const string EmptyContext = "empty-context";
    public const string EmptySlot = "empty-slot";
    public const string NoAction = "no-action";
    public const string NoInput = "no-input";
    public const string FewerAxes = "fewer-axes";
    public const string SharedRebindId = "shared-rebind-id";
    public const string DuplicateInput = "duplicate-input";
    public const string InputDrivesTwoActions = "input-drives-two-actions";
    public const string UnnamedAction = "unnamed-action";
    public const string DuplicateActionName = "duplicate-action-name";
    public const string WrongSource = "wrong-source";
    public const string NoRecord = "no-record";
    public const string PositionOnly = "position-only";
    public const string NoOption = "no-option";
    public const string UnknownOption = "unknown-option";
    public const string MixedDevices = "mixed-devices";
    public const string AccumulationIgnored = "accumulation-ignored";
    public const string NoOptions = "no-options";
    public const string OptionWithoutId = "option-without-id";
    public const string DuplicateOptionId = "duplicate-option-id";
    public const string UnknownDefaultOption = "unknown-default-option";
    public const string IntegerRangeSwapped = "integer-range-swapped";
    public const string UnsupportedModifier = "unsupported-modifier";
    public const string MissingTriggerField = "missing-trigger-field";
    public const string MissingTriggerAction = "missing-trigger-action";
    public const string UnboundTriggerAction = "unbound-trigger-action";
    public const string EmptyCombo = "empty-combo";
    public const string ControllersWithoutPad = "controllers-without-pad";
#pragma warning restore CS1591

    private static readonly Dictionary<string, string> Titles = new()
    {
        [EmptyContext] = "Empty mapping context",
        [EmptySlot] = "Empty slot",
        [NoAction] = "Mapping without an action",
        [NoInput] = "Missing physical input",
        [FewerAxes] = "Fewer axes than the action",
        [SharedRebindId] = "Shared rebind id",
        [DuplicateInput] = "Input mapped twice",
        [InputDrivesTwoActions] = "Input drives two actions",
        [UnnamedAction] = "Unnamed action",
        [DuplicateActionName] = "Duplicate action name",
        [WrongSource] = "Input cannot give this value",
        [NoRecord] = "Input carries no record",
        [PositionOnly] = "Position only",
        [NoOption] = "No option selected",
        [UnknownOption] = "Unknown option",
        [MixedDevices] = "Parts on different devices",
        [AccumulationIgnored] = "Accumulation ignored",
        [NoOptions] = "Enum without options",
        [OptionWithoutId] = "Option without an id",
        [DuplicateOptionId] = "Duplicate option id",
        [UnknownDefaultOption] = "Unknown default option",
        [IntegerRangeSwapped] = "Integer range swapped",
        [UnsupportedModifier] = "Modifier cannot apply",
        [MissingTriggerField] = "Trigger field missing",
        [MissingTriggerAction] = "Trigger without its action",
        [UnboundTriggerAction] = "Trigger action not mapped",
        [EmptyCombo] = "Combo without steps",
        [ControllersWithoutPad] = "Controller limit on non-pad input",
    };

    /// <summary>A rule's name for people; the code itself for a rule this version does not know.</summary>
    public static string TitleOf(string rule) => rule != null && Titles.TryGetValue(rule, out var title) ? title : rule ?? string.Empty;

    /// <summary>Every rule code.</summary>
    public static IEnumerable<string> All => Titles.Keys;
}

