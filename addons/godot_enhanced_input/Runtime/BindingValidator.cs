using System.Collections.Generic;
using System.Linq;
using System.Globalization;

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
    /// <summary>Which check found it: a stable code, the same across versions.</summary>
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
/// empty modifier and trigger slots, chords and macros that point nowhere, inputs that drive two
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
            foreach (var binding in context.BindingList.Items)
                if (binding?.Action != null && bound.Add(binding.Action)) actions.Add(binding.Action);

        // Each action's first per-tick input (mouse motion) and first other input, across the contexts.
        var inputs = new Dictionary<EnhancedInputAction, (InputSource Delta, InputSource Other)>();
        foreach (var context in list)
            foreach (var binding in context.BindingList.Items)
            {
                var source = binding?.Source;
                if (binding?.Action == null || source == null || source.Kind == SourceKind.None) continue;
                inputs.TryGetValue(binding.Action, out var seen);
                if (source.Nature == ValueNature.Delta) seen.Delta ??= source;
                else seen.Other ??= source;
                inputs[binding.Action] = seen;
            }

        foreach (var context in list) CheckContext(context, bound, issues);
        CheckActions(actions, bound, inputs, issues);
        CheckReadCycles(list, actions, issues);
        foreach (var issue in issues)
        {
            var marks = issue.Context != null ? issue.Context.IntentionalIssues : issue.Action?.IntentionalIssues;
            if (marks != null && System.Array.IndexOf(marks, issue.Key) >= 0) issue.IsIntentional = true;
        }
        return issues;
    }

    private static void CheckContext(EnhancedInputMappingContext context, HashSet<EnhancedInputAction> bound, List<BindingIssue> issues)
    {
        var bindings = context.BindingList.Items;
        if (bindings.Count == 0)
            issues.Add(new BindingIssue { Severity = IssueSeverity.Info, Context = context, Rule = IssueRules.EmptyContext, Message = "The context has no bindings." });

        var rebindIds = new Dictionary<string, int>();
        // Each binding's channels, read once; a binding is compared only with the earlier ones that read one of its
        // channels (on any device), not with every earlier one.
        var keysOf = new List<SourceKey>[bindings.Count];
        var byChannel = new Dictionary<SourceKey, List<int>>();
        var candidates = new SortedSet<int>();
        for (int i = 0; i < bindings.Count; i++)
        {
            var binding = bindings[i];
            void Add(IssueSeverity severity, string rule, string message, string subject = "")
                => issues.Add(new BindingIssue { Severity = severity, Context = context, Binding = binding, BindingIndex = i, Action = binding?.Action, Rule = rule, Message = message, Subject = subject });

            if (binding == null) { Add(IssueSeverity.Warning, IssueRules.EmptySlot, "Empty binding slot.", $"slot {i}"); continue; }
            if (binding.Action == null) Add(IssueSeverity.Error, IssueRules.NoAction, "The binding has no action.");
            if (binding.Source?.FindPartCycle() is { } sourceCycle)
                Add(IssueSeverity.Error, IssueRules.SourceCycle, $"The input contains itself through its parts ({DescribeCycle(sourceCycle)}): it reads nothing.");
            else if (binding.Source?.CompositeDepth is int depth && depth > InputSource.MaxCompositeDepth)
                Add(IssueSeverity.Error, IssueRules.SourceTooDeep, $"The input nests composites {depth} deep: players read {InputSource.MaxCompositeDepth}, so its deepest parts are never read (and it cannot be saved in a profile).");
            else if (InputSource.WhyInvalid(binding.Source) is { } invalid)
                Add(IssueSeverity.Error, IssueRules.InvalidSource, $"The input is not one: {invalid}.");
            if ((binding.Source == null || binding.Source.Kind == SourceKind.None) && !FiresWithoutInput(binding.TriggerList))
                Add(binding.IsRebindable ? IssueSeverity.Info : IssueSeverity.Warning, IssueRules.NoInput,
                    binding.IsRebindable ? "No default input (left for the player to choose)." : "The binding has no input.");

            int walkIssues = issues.Count;
            var outer = StageGuard.BeginScope();
            StageFault threw;
            try
            {
                BeginWalk();
                bool bindingTooDeep = false;
                CheckLists(binding.ModifierList, binding.TriggerList, binding.Action, bound, (severity, rule, message, subject) =>
                {
                    bindingTooDeep |= rule == IssueRules.NestingTooDeep;
                    Add(severity, rule, message, subject);
                });
                CheckNestedWork(binding.ModifierList, binding.TriggerList, bindingTooDeep, Add);
                if (binding.Action != null) CheckStructuredBinding(binding, Add);
            }
            finally { threw = StageGuard.EndScope(outer); }
            if (threw != null)
            {
                // What the walk said may follow from the failure (a fallback answer): only the failure is reported.
                issues.RemoveRange(walkIssues, issues.Count - walkIssues);
                Add(IssueSeverity.Error, IssueRules.StageThrew, StageThrewMessage(threw, "binding"), threw.Where);
            }

            if (binding.Action != null && binding.Source != null && binding.Source.Kind != SourceKind.None)
            {
                int needed = Dimensions(binding.Action.ValueKind);
                if (binding.Source.Axes is int given && given < needed && !HasSwizzle(binding.ModifierList))
                    Add(IssueSeverity.Info, IssueRules.FewerAxes, $"{Describe(binding.Source)} gives {given} axis value(s) but {binding.Action.Name} is {binding.Action.ValueKind}; only the first axis moves (add a swizzle to use another).");
            }

            // A limit to some controllers only acts on pad input.
            if (binding.Controllers != ControllerFamilies.None && binding.Source != null && binding.Source.Kind != SourceKind.None && !ReadsPad(binding.Source))
                Add(IssueSeverity.Info, IssueRules.ControllersWithoutPad, $"{Describe(binding.Source)} reads no pad or XR controller: limiting it to {ControllerSets.Describe(binding.Controllers)} changes nothing.");

            if (binding.IsRebindable)
            {
                if (rebindIds.TryGetValue(binding.RebindId, out var first) && bindings[first]?.Action != binding.Action)
                    Add(IssueSeverity.Warning, IssueRules.SharedRebindId, $"Rebind id \"{binding.RebindId}\" is also used by binding #{first} for another action.");
                else rebindIds.TryAdd(binding.RebindId, i);
            }

            // Two plain bindings of one input to different actions in the same context both fire (one press fires both:
            // see InputSource.Conflicts).
            if (binding.Source == null) continue;
            var keys = keysOf[i] = new List<SourceKey>();
            binding.Source.CollectKeys(keys);
            candidates.Clear();
            foreach (var key in keys)
            {
                if (key.IsKey && key.KeyCode == Godot.Key.None) continue;   // an unset key of a key axis is no input
                var channel = key.WithoutDevice();
                if (byChannel.TryGetValue(channel, out var earlier)) candidates.UnionWith(earlier);
                else byChannel[channel] = earlier = new List<int>();
                if (earlier.Count == 0 || earlier[^1] != i) earlier.Add(i);
            }
            // Two keys of one source on the same channel (both halves of a stick axis, two unset keys) must not
            // compare the binding with itself.
            candidates.Remove(i);
            foreach (int j in candidates)
            {
                var other = bindings[j];
                if (other?.Action == null || binding.Action == null || other.Source == null) continue;
                // An Xbox mapping and a PlayStation mapping of one button never fire together.
                if (!ControllerSets.Overlap(binding.Controllers, other.Controllers)) continue;
                if (!InputSource.Overlaps(binding.Source, keys, other.Source, keysOf[j])) continue;
                if (other.Action == binding.Action)
                {
                    if (InputSourceJson.SameInput(other.Source, binding.Source))
                        Add(IssueSeverity.Info, IssueRules.DuplicateInput, $"{Describe(binding.Source)} is bound to {binding.Action.Name} twice (also #{j}).");
                    continue;
                }
                // As rebinding judges conflicts: Ctrl alone and Ctrl + S share a channel, but no press fires both.
                if (IsPlain(binding) && IsPlain(other) && InputSource.Conflicts(binding.Source, other.Source))
                    Add(IssueSeverity.Warning, IssueRules.InputDrivesTwoActions, $"{Describe(binding.Source)} drives both {binding.Action.Name} and {other.Action.Name} (#{j}) in this context.", other.Action.Name);
            }
        }
    }

    private static void CheckActions(
        List<EnhancedInputAction> actions,
        HashSet<EnhancedInputAction> bound,
        Dictionary<EnhancedInputAction, (InputSource Delta, InputSource Other)> inputs,
        List<BindingIssue> issues)
    {
        var names = new Dictionary<string, EnhancedInputAction>();
        foreach (var action in actions)
        {
            void Add(IssueSeverity severity, string rule, string message, string subject = "")
                => issues.Add(new BindingIssue { Severity = severity, Action = action, Rule = rule, Message = message, Subject = subject });

            if (string.IsNullOrEmpty(action.Name)) Add(IssueSeverity.Warning, IssueRules.UnnamedAction, "An action has no name (lookups by name, recordings and saved settings need one).");
            else if (names.TryGetValue(action.Name, out var other) && other != action) Add(IssueSeverity.Warning, IssueRules.DuplicateActionName, $"Two different actions are named \"{action.Name}\".");
            else names[action.Name] = action;

            bool actionTooDeep = false;
            void AddForAction(IssueSeverity severity, string rule, string message, string subject = "")
            {
                actionTooDeep |= rule == IssueRules.NestingTooDeep;
                Add(severity, rule, $"{action.Name}: {message}", subject);
            }
            int walkIssues = issues.Count;
            var outer = StageGuard.BeginScope();
            StageFault threw;
            try
            {
                BeginWalk();
                CheckLists(action.Stages.Modifiers, action.Stages.Triggers, action, bound, AddForAction);
                CheckNestedWork(action.Stages.Modifiers, action.Stages.Triggers, actionTooDeep, AddForAction);
                CheckStructuredAction(action, (severity, rule, message, subject) => Add(severity, rule, $"{action.Name}: {message}", subject));
            }
            finally { threw = StageGuard.EndScope(outer); }
            if (threw != null)
            {
                issues.RemoveRange(walkIssues, issues.Count - walkIssues);
                Add(IssueSeverity.Error, IssueRules.StageThrew, $"{action.Name}: {StageThrewMessage(threw, "action's own stages")}", threw.Where);
            }
            if (action.Events != null)
                for (int e = 0; e < action.Events.Count; e++)
                    if (action.Events[e] is { Kind: SequenceEventKind.SetVariable } set && !float.IsFinite(set.Value))
                        Add(IssueSeverity.Error, IssueRules.SettingOutOfRange, string.Create(CultureInfo.InvariantCulture, $"{action.Name}: event {e + 1} sets {set.Variable} to {set.Value}, which a setting cannot hold: it is never set."), string.Create(CultureInfo.InvariantCulture, $"event {e + 1}"));
            if (EventLoopsOf(action, a => a.Events) is { Count: > 0 } loops)
                Add(IssueSeverity.Error, IssueRules.ActionEventLoop, $"{action.Name}: its events fire it again ({loops[0].Path}) when it starts, triggers, completes or is canceled: it would fire on every frame without end (players skip the event that closes the loop).");
            if (inputs.TryGetValue(action, out var mixed) && mixed.Delta != null && mixed.Other != null)
                CheckDeltaTime(action, mixed.Delta, mixed.Other, (severity, rule, message, subject) => Add(severity, rule, $"{action.Name}: {message}", subject));
        }
    }

    // What a stage-threw issue says: the stage and member that threw, and what players do about it.
    private static string StageThrewMessage(StageFault fault, string what)
        => $"{fault.Where} {fault.What}. Players cannot read what they need of this {what} while it throws: one the plan needs "
           + "to compile it is left out of the plan until a plan compiles it again (after an edit of its stages or contexts, or "
           + "RefreshBindings()), and one read while it is evaluated refuses that evaluation (it gives no input).";

    // An action that mixes per-tick inputs (mouse motion, drags) with held ones (a stick, keys) cannot tell them apart
    // in its own modifiers and treats the sum as held: a delta-time step there multiplies the mouse's movement by delta
    // time too, which leaves it almost still. The held inputs' bindings are where it belongs.
    private static void CheckDeltaTime(EnhancedInputAction action, InputSource delta, InputSource other, AddIssue add)
    {
        var modifiers = action.Stages.Modifiers;
        if (modifiers == null) return;
        for (int m = 0; m < modifiers.Count; m++)
        {
            string fix = modifiers[m] switch
            {
                ScaleModifier { Enabled: true, ByDeltaTime: true, ScaleDeltaValues: false }
                    => "Scale by delta time on the action also multiplies {0} by delta time, because the action mixes it with {1}: put the scale on the held inputs' bindings instead.",
                IntegrateModifier { Enabled: true, PerSecond: true }
                    => "Integrate per second on the action also multiplies {0} by delta time, because the action mixes it with {1}: turn Per Second off and scale the held inputs' bindings by delta time instead.",
                _ => null,
            };
            if (fix != null)
                add(IssueSeverity.Warning, IssueRules.DeltaTimeOnMixedInputs, string.Format(fix, Describe(delta), Describe(other)), $"modifier {m + 1}");
        }
    }

    // ------------------------------------------------------------------
    //  Structured values (poses, rays, contacts, pens, options, integers)
    // ------------------------------------------------------------------

    private static void CheckStructuredBinding(ActionBinding binding, AddIssue add)
    {
        var action = binding.Action;
        var kind = action.ValueKind;
        CheckFields(kind, binding.ModifierList, binding.TriggerList, add);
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
                add(IssueSeverity.Error, IssueRules.WrongSource, $"{Describe(source)} cannot give a {kind}: bind a tracked pose (pose(@xr:aim/*)), a ray (ray(@xr:aim/*), ray(mouse:position)) or virtual controls.");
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
        CheckFields(kind, action.Stages.Modifiers, action.Stages.Triggers, add);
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

    /// <summary>
    /// Enabled modifiers and triggers pointed at fields the kind does not have, or that cannot change them (a disabled
    /// modifier is not reported: it never runs).
    /// </summary>
    private static void CheckFields(ActionValueKind kind, Godot.Collections.Array<InputModifier> modifiers, Godot.Collections.Array<InputTrigger> triggers, AddIssue add)
    {
        if (!ValueFields.IsStructured(kind))
        {
            // A numeric kind has only the whole value: a modifier either takes it or is skipped.
            if (modifiers != null)
                for (int m = 0; m < modifiers.Count; m++)
                    if (modifiers[m] is { Enabled: true } modifier && !modifier.SupportsKind(kind))
                        add(IssueSeverity.Error, IssueRules.UnsupportedModifier, $"{InputProfiler.NameOf(modifier)} does not work on {kind} values (it is skipped).", $"modifier {m + 1}");
            return;
        }
        if (modifiers != null)
            for (int m = 0; m < modifiers.Count; m++)
            {
                var modifier = modifiers[m];
                if (modifier is not { Enabled: true }) continue;   // a disabled modifier never runs: nothing to skip
                var field = ValueFields.Resolve(kind, modifier.Field);
                if (!modifier.SupportsKind(kind))
                    add(IssueSeverity.Error, IssueRules.UnsupportedModifier, $"{InputProfiler.NameOf(modifier)} does not work on {kind} values (it is skipped).", $"modifier {m + 1}");
                else if (modifier is not FieldMaskModifier && !modifier.SupportsField(kind, field))   // a mask takes the whole value: its Field is not read
                    add(IssueSeverity.Error, IssueRules.UnsupportedModifier, $"{InputProfiler.NameOf(modifier)} cannot change the {field} of a {kind} value (it is skipped; it can change: {modifier.FieldsFor(kind)}).", $"modifier {m + 1}");
            }
        if (triggers != null)
            for (int t = 0; t < triggers.Count; t++)
                foreach (var trigger in TriggerGroup.Leaves(new[] { triggers[t] }, enabledOnly: true))   // a group's triggers are at its slot
                    if (trigger.TargetsFields() && !ValueFields.Has(kind, ValueFields.Resolve(kind, trigger.Field)))
                        add(IssueSeverity.Warning, IssueRules.MissingTriggerField, $"{InputProfiler.NameOf(trigger)} looks at {trigger.Field}, which a {kind} value does not have (it reads zero).", $"trigger {t + 1}");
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

    // The branches (with the kind they receive) and groups already checked in the walk of one binding's or action's
    // lists. A branch or group that several chains share is checked once, where it is first met: walking it again for
    // every way down to it took time exponential in how deep shared branches nest.
    [System.ThreadStatic] private static HashSet<(object Stage, ActionValueKind? Kind)> _walked;

    private static void BeginWalk() => (_walked ??= new()).Clear();

    // False when the walk of these lists already checked this branch or group for this kind.
    private static bool FirstVisit(object stage, ActionValueKind? kind) => _walked?.Add((stage, kind)) ?? true;

    private static void CheckLists(
        Godot.Collections.Array<InputModifier> modifiers,
        Godot.Collections.Array<InputTrigger> triggers,
        EnhancedInputAction self,
        HashSet<EnhancedInputAction> bound,
        AddIssue add)
    {
        if (modifiers != null)
            for (int m = 0; m < modifiers.Count; m++)
                CheckModifier(modifiers[m], $"modifier {m + 1}", self, bound, add, KindSeenBy(modifiers[m], self));
        if (triggers == null) return;
        for (int t = 0; t < triggers.Count; t++)
        {
            string at = $"trigger {t + 1}";
            if (triggers[t] is { Enabled: true } enabled) CheckSettings(enabled, at, add);
            switch (triggers[t])
            {
                case null:
                    add(IssueSeverity.Warning, IssueRules.EmptySlot, "Empty trigger slot.", at);
                    break;
                // A disabled trigger is not part of the configuration now: what it holds is checked by validations run while it is enabled.
                // A group that holds itself is still a broken resource, enabled or not.
                case TriggerGroup { Enabled: false } group:
                    if (GroupNestsTooDeep(group)) ReportNestingTooDeep("Trigger groups", at, add);
                    else if (FindGroupCycle(group) is { } disabledCycle) ReportGroupCycle(disabledCycle, at, add);
                    break;
                case { Enabled: false }:
                    break;
                case ConditionTrigger condition:
                    CheckCondition(condition.Condition, at, "A Condition trigger", self, bound, add);
                    break;
                case HoldTrigger { FireOnRelease: true } hold when hold.MaxSeconds > 0f && hold.MaxSeconds < hold.HoldSeconds:
                    add(IssueSeverity.Warning, IssueRules.ReleaseWindowTooShort, string.Create(CultureInfo.InvariantCulture, $"A Hold trigger fires on release after {hold.HoldSeconds:0.###} s but only up to {hold.MaxSeconds:0.###} s (it never fires)."), at);
                    break;
                case TapTrigger { Taps: <= 1, TapSeconds: <= 0f }:
                    add(IssueSeverity.Info, IssueRules.TapOfAnyLength, "A single Tap of any length fires on every release (a Released trigger says so more plainly).", at);
                    break;
                case SequenceTrigger sequence:
                    CheckSequence(sequence.Sequence, at, self, bound, add);
                    break;
                case TriggerGroup group:
                    CheckGroup(group, at, self, bound, add);
                    break;
            }
        }
    }

    private static List<InputTrigger> FindGroupCycle(TriggerGroup group)
        => ResourceGraph.FindCycle<InputTrigger>(group, t => t is TriggerGroup g ? g.Triggers : System.Array.Empty<InputTrigger>());

    // Groups nested inside groups, deeper than players evaluate them (they stay idle there). Checked before the cycle
    // walk, which would otherwise recurse as deep as the groups go.
    private static bool GroupNestsTooDeep(TriggerGroup group)
        => ResourceGraph.ExceedsDepth<InputTrigger>(group, t => t is TriggerGroup g ? g.Triggers.Where(static c => c is TriggerGroup) : System.Array.Empty<InputTrigger>(), ReentryGuard.MaxDepth);

    // What a player enters while evaluating one list's stages (ReentryGuard): trigger groups, macros reached through
    // Sequence triggers, and branch modifiers, in any mix. The per-kind checks above count each kind on its own; the
    // player counts them together, so a mix can be cut although each kind is within the limit.
    private static IEnumerable<object> NestedStages(object stage)
    {
        switch (stage)
        {
            case TriggerGroup group:
                foreach (var inner in StagesIn(group.Triggers)) yield return inner;
                break;
            case InputSequence sequence:
                foreach (var node in sequence.Nodes)
                {
                    if (node is TriggerNode step)
                        foreach (var inner in StagesIn(step.Triggers)) yield return inner;
                    else if (node is ModifierNode { Modifier: BranchModifier branch }) yield return branch;
                }
                break;
            case BranchModifier branch:
                foreach (var chain in branch.Chains())
                    foreach (var inner in StagesIn(chain)) yield return inner;
                break;
        }
    }

    private static IEnumerable<object> StagesIn(Godot.Collections.Array<InputTrigger> triggers)
    {
        if (triggers == null) yield break;
        foreach (var trigger in triggers)
        {
            if (trigger is TriggerGroup group) yield return group;
            else if (trigger is SequenceTrigger { Sequence: { } sequence }) yield return sequence;
        }
    }

    private static IEnumerable<object> StagesIn(Godot.Collections.Array<InputModifier> modifiers)
    {
        if (modifiers == null) yield break;
        foreach (var modifier in modifiers)
            if (modifier is BranchModifier branch) yield return branch;
    }

    /// <summary>
    /// The nesting checks a player applies to one evaluation of a list's stages, counted as it counts them: the depth
    /// of all kinds together (<see cref="ReentryGuard.MaxDepth"/>; nothing more is reported when the per-kind checks
    /// found a list too deep), and how many stages one evaluation enters in all (<see cref="ReentryGuard.MaxEntries"/>), where a
    /// stage reached many ways (shared by both halves of a group or branch) counts once per way. Counted with a table
    /// per stage and depth, so the walk is linear in the graph, not in the ways through it.
    /// </summary>
    private static void CheckNestedWork(Godot.Collections.Array<InputModifier> modifiers, Godot.Collections.Array<InputTrigger> triggers,
        bool tooDeepReported, AddIssue add)
    {
        var roots = new List<(object Stage, string At)>();
        if (modifiers != null)
            for (int m = 0; m < modifiers.Count; m++)
                if (modifiers[m] is BranchModifier branch) roots.Add((branch, $"modifier {m + 1}"));
        if (triggers != null)
            for (int t = 0; t < triggers.Count; t++)
                if (triggers[t] is TriggerGroup group) roots.Add((group, $"trigger {t + 1}"));
                else if (triggers[t] is SequenceTrigger { Sequence: { } sequence }) roots.Add((sequence, $"trigger {t + 1}"));
        if (roots.Count == 0 || tooDeepReported) return;   // too deep already gives nothing: one error says so
        foreach (var (stage, at) in roots)
            if (ResourceGraph.ExceedsDepth(stage, NestedStages, ReentryGuard.MaxDepth))
            {
                add(IssueSeverity.Error, IssueRules.NestingTooDeep, $"Trigger groups, macros and branch modifiers nest more than {ReentryGuard.MaxDepth} deep together: players stop there and the binding gives nothing.", at);
                return;
            }
        long work = 0;
        var known = new Dictionary<(object, int), long>();
        var onPath = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (var (stage, _) in roots)
            work = System.Math.Min(work + Entries(stage, 0), ReentryGuard.MaxEntries + 1L);
        if (work > ReentryGuard.MaxEntries)
            add(IssueSeverity.Error, IssueRules.NestingTooManyPaths, string.Create(CultureInfo.InvariantCulture,
                $"One evaluation would enter more than {ReentryGuard.MaxEntries:N0} trigger groups, macros and branch modifiers (a stage held twice by the stage above it, at many levels, is entered once per way): players stop there and the binding gives nothing."));

        // Entries for a stage entered at a depth: itself and, within the depth limit, what it runs. A Switch branch runs
        // one chain, the costliest counted; a Blend branch, a group and a macro (each of its steps) run all of them.
        // Counts are capped just past the budget, so a product of capped counts stays far inside a long.
        long Entries(object stage, int depth)
        {
            if (depth >= ReentryGuard.MaxDepth) return 1;   // refused there
            if (known.TryGetValue((stage, depth), out long counted)) return counted;
            if (!onPath.Add(stage)) return 0;   // a cycle, reported on its own
            long total;
            if (stage is BranchModifier { Mix: BranchMix.Switch } branch)
            {
                long costliest = 0;
                foreach (var chain in branch.Chains())
                {
                    long sum = 0;
                    foreach (var inner in StagesIn(chain)) sum = System.Math.Min(sum + Entries(inner, depth + 1), ReentryGuard.MaxEntries + 1L);
                    costliest = System.Math.Max(costliest, sum);
                }
                total = costliest;
            }
            else
            {
                // A macro enters what its steps hold up to three times an evaluation: a step's triggers run in its update
                // and again when the run restarts after completing (Enter), so a macro nested in a macro is stepped about
                // 2.6 times per level (issue #128, a Beta 1 fix). Counted as three, an upper bound: the validator may
                // report a chain that still runs, never miss one that is cut.
                int times = stage is InputSequence ? 3 : 1;
                total = 0;
                foreach (var inner in NestedStages(stage)) total = System.Math.Min(total + times * Entries(inner, depth + 1), ReentryGuard.MaxEntries + 1L);
            }
            onPath.Remove(stage);
            total = System.Math.Min(total + 1, ReentryGuard.MaxEntries + 1L);
            known[(stage, depth)] = total;
            return total;
        }
    }

    private static void ReportNestingTooDeep(string what, string at, AddIssue add)
        => add(IssueSeverity.Error, IssueRules.NestingTooDeep, $"{what} nest more than {ReentryGuard.MaxDepth} deep: players stop there and the binding gives nothing.", at);

    private static void ReportGroupCycle(List<InputTrigger> cycle, string at, AddIssue add)
        => add(IssueSeverity.Error, IssueRules.TriggerGroupCycle, $"A trigger group holds itself ({string.Join(" → ", cycle.ConvertAll(InputProfiler.NameOf))}): it stays idle.", at);

    // A group must not hold itself, should combine something, and its triggers are checked as a set's are.
    private static void CheckGroup(TriggerGroup group, string at, EnhancedInputAction self, HashSet<EnhancedInputAction> bound, AddIssue add)
    {
        if (GroupNestsTooDeep(group))
        {
            ReportNestingTooDeep("Trigger groups", at, add);
            return;
        }
        if (!FirstVisit(group, null)) return;
        if (FindGroupCycle(group) is { } cycle)
        {
            ReportGroupCycle(cycle, at, add);
            return;
        }
        bool anyEnabled = false;
        foreach (var trigger in group.Triggers)
            if (trigger is { Enabled: true }) anyEnabled = true;
        if (!anyEnabled)
            add(IssueSeverity.Warning, IssueRules.EmptyTriggerGroup, group.GroupRole == TriggerRole.Blocker
                ? "A blocker trigger group with no enabled trigger never blocks."
                : "A trigger group with no enabled trigger acts as an empty set: it is triggered whenever its value is non-zero (beside other explicit triggers, the binding then fires on any press).", at);
        CheckLists(null, group.Triggers, self, bound, (severity, rule, message, where) => add(severity, rule, message, $"{at}, {where}"));
    }

    // A sequence must start and end, reach every node, and have its steps filled in.
    private static void CheckSequence(InputSequence sequence, string at, EnhancedInputAction self, HashSet<EnhancedInputAction> bound, AddIssue add)
    {
        if (sequence == null)
        {
            add(IssueSeverity.Error, IssueRules.MissingSequence, "A Sequence trigger has no sequence.", at);
            return;
        }
        if (sequence.FindNestedCycle() is { } nested)
            add(IssueSeverity.Error, IssueRules.SequenceNestedCycle, $"The macro contains itself through a Trigger step's Sequence trigger ({DescribeCycle(nested)}): that step never fires.", at);
        else if (sequence.NestsTooDeep()) ReportNestingTooDeep("Macros (Sequence triggers on Trigger steps)", at, add);
        var start = sequence.Start;
        if (start == null)
        {
            add(IssueSeverity.Error, IssueRules.SequenceNoEnd, "The sequence has no start node.", at);
            return;
        }
        // What the start reaches.
        var reached = new HashSet<int> { start.Id };
        var queue = new Queue<int>();
        queue.Enqueue(start.Id);
        while (queue.Count > 0)
            foreach (int next in sequence.NextIds(queue.Dequeue()))
                if (sequence.Find(next) != null && reached.Add(next)) queue.Enqueue(next);
        bool ends = false;
        foreach (var node in sequence.Nodes)
        {
            if (node == null) { add(IssueSeverity.Warning, IssueRules.EmptySlot, "Empty node slot in the sequence.", at); continue; }
            string where = $"{at} node {node.Id} ({node.DescribeSafely()})";
            if (node is EndNode && reached.Contains(node.Id)) ends = true;
            if (node is ModifierNode wired)
            {
                bool used = false;
                foreach (var link in sequence.ValueLinks)
                    if (link != null && link.From == wired.Id) used = true;
                if (!used) add(IssueSeverity.Warning, IssueRules.SequenceUnreachableNode, "This modifier is not wired into a step's value: it does nothing.", where);
                if (wired.Modifier == null) add(IssueSeverity.Error, IssueRules.SequenceMissingInput, "This modifier node has no modifier.", where);
                continue;
            }
            if (!reached.Contains(node.Id) && node is not StartNode)
                add(IssueSeverity.Warning, IssueRules.SequenceUnreachableNode, "Nothing leads to this node: it is never reached.", where);
            if (node.Windowed() && node.MaxSeconds > 0f && node.MinSeconds > node.MaxSeconds)
                add(IssueSeverity.Warning, IssueRules.SequenceWindowSwapped, string.Create(CultureInfo.InvariantCulture, $"Its window opens at {node.MinSeconds:0.##} s but closes at {node.MaxSeconds:0.##} s: it never counts."), where);
            switch (node)
            {
                case PressNode press when press.Source == StepSource.Input ? press.Input == null || press.Input.Kind == SourceKind.None : press.Action == null:
                case MotionNode motion when motion.Source == StepSource.Input ? motion.Input == null || motion.Input.Kind == SourceKind.None : motion.Action == null:
                    add(IssueSeverity.Error, IssueRules.SequenceMissingInput, "This step has no input or action to wait for.", where);
                    break;
                case TriggerNode step when !step.HasTrigger() || (step.Source == StepSource.Input ? step.Input == null || step.Input.Kind == SourceKind.None : step.Action == null):
                    add(IssueSeverity.Error, IssueRules.SequenceMissingInput, "This trigger step has no enabled trigger, or nothing to watch.", where);
                    break;
                case ChordNode chord when chord.Parts == 0:
                    add(IssueSeverity.Error, IssueRules.SequenceMissingInput, "This chord has nothing to press.", where);
                    break;
                case PressNode { Source: StepSource.Action, ActionMoment: ActionStepMoment.AnyOf, AnyOfEvents: ActionEvents.None }:
                    add(IssueSeverity.Warning, IssueRules.SequenceNoEvents, "This step waits for Any Of no event: it is never done. Pick the events in Any Of Events.", where);
                    break;
                case EventNode marker when marker.Kind switch
                {
                    SequenceEventKind.FireAction => marker.Action == null,
                    SequenceEventKind.Haptic => marker.Haptic == null,
                    SequenceEventKind.SetVariable => string.IsNullOrEmpty(marker.Variable),
                    _ => marker.EventName == null || marker.EventName.IsEmpty,
                }:
                    add(IssueSeverity.Error, IssueRules.SequenceEmptyEvent, "This marker has no event name, action or effect.", where);
                    break;
                case EventNode { Kind: SequenceEventKind.SetVariable } marker when !float.IsFinite(marker.Value):
                    add(IssueSeverity.Error, IssueRules.SettingOutOfRange, string.Create(CultureInfo.InvariantCulture, $"This marker sets {marker.Variable} to {marker.Value}, which a setting cannot hold: it is never set."), where);
                    break;
                case ConditionNode wait:
                    CheckCondition(wait.Condition, where, "A condition step", self, bound, add);
                    break;
            }
            if (node.Only != null) CheckCondition(node.Only, where, "A step's Only", self, bound, add);
            var actions = new List<EnhancedInputAction>();
            if (node is PressNode or MotionNode or ChordNode or TriggerNode) node.GatherActions(actions);
            foreach (var action in actions)
                if (action != null && action != self && !bound.Contains(action))
                    add(IssueSeverity.Warning, IssueRules.UnboundTriggerAction, $"This step waits for {action.Name}, which is not bound in any of these contexts.", where);
        }
        if (!ends) add(IssueSeverity.Error, IssueRules.SequenceNoEnd, "The sequence never reaches an end node: it never fires.", at);
        CheckSequenceShape(sequence, at, reached, add);
        if (sequence.CancelWhen != null) CheckCondition(sequence.CancelWhen, $"{at} cancel", "The sequence's Cancel When", self, bound, add);
    }

    // The graph's shape: ids and links, loops, dead ends, steps that cannot read their value, ambiguous alternatives.
    private static void CheckSequenceShape(InputSequence sequence, string at, HashSet<int> reached, AddIssue add)
    {
        var byId = new Dictionary<int, SequenceNode>();
        foreach (var node in sequence.Nodes)
        {
            if (node == null) continue;
            if (!byId.TryAdd(node.Id, node))
                add(IssueSeverity.Error, IssueRules.SequenceDuplicateId, $"Two nodes share id {node.Id} ({byId[node.Id].DescribeSafely()}, {node.DescribeSafely()}): links reach only the first.", $"{at} node {node.Id}");
        }
        string Where(SequenceNode node) => $"{at} node {node.Id} ({node.DescribeSafely()})";
        IEnumerable<int> Next(int id) => sequence.NextIds(id).Where(byId.ContainsKey);

        foreach (var link in sequence.Links)
            if (link != null && (!byId.ContainsKey(link.From) || !byId.ContainsKey(link.To)))
                add(IssueSeverity.Error, IssueRules.SequenceDanglingLink, $"A link from node {link.From} to node {link.To} names a node the sequence does not have.", at);
        foreach (var link in sequence.ValueLinks)
        {
            if (link == null) continue;
            bool fromOk = byId.TryGetValue(link.From, out var from) && from is ModifierNode;
            bool toOk = byId.TryGetValue(link.To, out var to) && (to is ModifierNode || to.Takes());
            if (!fromOk || !toOk)
                add(IssueSeverity.Error, IssueRules.SequenceDanglingLink, $"A value wire from node {link.From} to node {link.To} does not join a modifier node to a step or another modifier.", at);
        }

        // Instant nodes (markers) linked in a loop: the run would go round without waiting for anything.
        var instantState = new Dictionary<int, int>();   // 1: on the path, 2: done
        bool InstantLoop(int id)
        {
            instantState[id] = 1;
            foreach (int next in Next(id))
            {
                if (!byId[next].IsInstant || byId[next] is EndNode or StartNode) continue;
                if (instantState.TryGetValue(next, out int state) ? state == 1 || (state == 0 && InstantLoop(next)) : InstantLoop(next)) return true;
            }
            instantState[id] = 2;
            return false;
        }
        foreach (var node in byId.Values)
            if (node.IsInstant && node is not EndNode && !instantState.ContainsKey(node.Id) && InstantLoop(node.Id))
            {
                add(IssueSeverity.Error, IssueRules.SequenceInstantCycle, "Markers are linked in a loop with no step in it: the run would go round without waiting for anything.", Where(node));
                break;
            }

        // Modifier nodes wired in a loop (each feeding the next, round to the first): none of them runs.
        foreach (var node in byId.Values)
        {
            if (node is not ModifierNode) continue;
            var seen = new HashSet<int> { node.Id };
            int at2 = node.Id;
            while (true)
            {
                var into = sequence.ValueLinks.FirstOrDefault(l => l != null && l.From == at2);
                if (into == null || !byId.TryGetValue(into.To, out var target) || target is not ModifierNode) break;
                if (!seen.Add(target.Id))
                {
                    if (target.Id == node.Id) add(IssueSeverity.Error, IssueRules.SequenceValueCycle, "Modifier nodes are wired in a loop: no step's value goes through them.", Where(node));
                    break;
                }
                at2 = target.Id;
            }
        }

        // What can still reach an end: steps reached from the start that cannot are a branch that always breaks.
        var reachesEnd = new HashSet<int>();
        var queue = new Queue<int>();
        foreach (var node in byId.Values)
            if (node is EndNode) { reachesEnd.Add(node.Id); queue.Enqueue(node.Id); }
        while (queue.Count > 0)
        {
            int id = queue.Dequeue();
            foreach (var link in sequence.Links)
                if (link != null && link.To == id && byId.ContainsKey(link.From) && reachesEnd.Add(link.From)) queue.Enqueue(link.From);
        }
        bool anyEnd = byId.Values.Any(n => n is EndNode && reached.Contains(n.Id));
        foreach (var node in byId.Values)
            if (anyEnd && node.IsStep && node is not EndNode && reached.Contains(node.Id) && !reachesEnd.Contains(node.Id))
                add(IssueSeverity.Warning, IssueRules.SequenceDeadEnd, "From here the sequence never reaches its end: a run that comes this way always breaks.", Where(node));

        // A sequence that waits for nothing never starts, so it never fires.
        if (anyEnd && !byId.Values.Any(n => reached.Contains(n.Id) && n.IsStep && !n.IsInstant))
            add(IssueSeverity.Error, IssueRules.SequenceNoSteps, "The sequence has no step to wait for (only markers): a run never starts, so it never fires.", at);

        foreach (var node in byId.Values)
        {
            if (node.ReadsUnsupportedValue)
                add(IssueSeverity.Error, IssueRules.SequenceStructuredValue, "This step reads a structured value (a pose, a ray, a contact, a pen…) as numbers, which loses its fields and flags: it never counts. Wait for the action's input or events with a Press step, or use a numeric action.", Where(node));
            if (node.Takes())
            {
                var chain = sequence.ModifiersOf(node.Id);
                var kind = node.StepKind();
                foreach (var wired in chain)
                {
                    if (wired.Modifier is not { Enabled: true }) continue;   // a disabled modifier never runs: nothing to skip
                    if (kind == null)
                        add(IssueSeverity.Warning, IssueRules.SequenceModifierKind, $"{BindingEditing.ShortName(wired.Modifier)} is wired into a step that runs no modifiers (it waits for an action's input or events).", Where(node));
                    else if (!node.StepKindFromSamples && !wired.Modifier.SupportsKind(kind.Value))
                        add(IssueSeverity.Warning, IssueRules.SequenceModifierKind, $"{BindingEditing.ShortName(wired.Modifier)} cannot apply to this step's {kind.Value} value: it is skipped.", Where(node));
                }
            }
            if (node is ChordNode chord)
            {
                var inputs = new HashSet<string>();
                foreach (var input in chord.Inputs ?? new Godot.Collections.Array<InputSource>())
                    if (input != null && input.Kind != SourceKind.None && !inputs.Add(InputSourcePath.Format(input)))
                        add(IssueSeverity.Warning, IssueRules.SequenceChordDuplicate, $"The chord presses {InputSourcePath.Format(input)} twice: it is one press.", Where(node));
                var actions = new HashSet<EnhancedInputAction>();
                foreach (var action in chord.Actions ?? new Godot.Collections.Array<EnhancedInputAction>())
                    if (action != null && !actions.Add(action))
                        add(IssueSeverity.Warning, IssueRules.SequenceChordDuplicate, $"The chord lists {action.Name} twice: it is one press.", Where(node));
            }
        }

        // Alternatives: the steps waited for together after a node. Two that wait for the same thing are ambiguous (the
        // first listed always wins), and the other's way is never taken.
        foreach (var node in byId.Values)
        {
            if (!reached.Contains(node.Id) || (node.IsInstant && node is not StartNode)) continue;
            var waited = new List<SequenceNode>();
            var walked = new HashSet<int>();
            var pending = new Queue<int>(Next(node.Id));
            while (pending.Count > 0)
            {
                int id = pending.Dequeue();
                if (!walked.Add(id)) continue;
                var next = byId[id];
                if (next.IsInstant) { if (next is not EndNode) foreach (int after in Next(id)) pending.Enqueue(after); }
                else if (next.IsStep) waited.Add(next);
            }
            var signatures = new Dictionary<string, SequenceNode>();
            foreach (var step in waited)
            {
                string signature = $"{step.GetType().Name}|{step.DescribeSafely()}|{step.Only?.DescribeSafely()}|{step.MinSeconds}|{step.MaxSeconds}";
                if (!signatures.TryAdd(signature, step))
                    add(IssueSeverity.Warning, IssueRules.SequenceAmbiguousAlternatives, $"Two alternatives after this step both wait for {step.DescribeSafely()}: the first always wins, so the way after node {step.Id} is never taken.", Where(node));
            }
        }
    }

    /// <summary>
    /// The events of an action that fire an action leading back to it — fire-action events at its start, trigger,
    /// completion or cancellation, followed through the events of the actions they fire — each with its path ("jump → dash → jump").
    /// Each firing would raise the event again on the next frame, without end. <paramref name="eventsOf"/> gives an
    /// action's events as they apply: its own, or as a layout has them. Self-loops and loops through others alike.
    /// </summary>
    internal static List<(ActionEventEffect Event, string Path)> EventLoopsOf(EnhancedInputAction action, System.Func<EnhancedInputAction, IList<ActionEventEffect>> eventsOf)
    {
        var loops = new List<(ActionEventEffect, string)>();
        var own = action == null ? null : eventsOf(action);
        if (own == null) return loops;
        foreach (var e in own)
        {
            if (!FiresOnItsMoments(e)) continue;
            var seen = new HashSet<EnhancedInputAction>();
            var pending = new Stack<(EnhancedInputAction Action, string Path)>();
            pending.Push((e.Action, $"{action.Name} → {e.Action.Name}"));
            while (pending.Count > 0)
            {
                var (current, path) = pending.Pop();
                if (current == action) { loops.Add((e, path)); break; }
                if (!seen.Add(current) || eventsOf(current) is not { } next) continue;
                foreach (var n in next)
                    if (FiresOnItsMoments(n)) pending.Push((n.Action, $"{path} → {n.Action.Name}"));
            }
        }
        return loops;
    }

    // A fire-action event at a moment of its action's own phases (which a fired action goes through again).
    private static bool FiresOnItsMoments(ActionEventEffect e)
        => e != null && e.Kind == SequenceEventKind.FireAction && e.Action != null && IsPhaseMoment(e.When);

    /// <summary>
    /// A moment of an action's phases — started, triggered, completed or canceled. Injected input takes a fired action
    /// through them again (a hold it does not finish cancels), so an event at one of them that fires its own action loops.
    /// </summary>
    internal static bool IsPhaseMoment(ActionEventMoment moment)
        => moment is ActionEventMoment.Started or ActionEventMoment.Triggered or ActionEventMoment.Completed or ActionEventMoment.Canceled;

    // A condition must be filled in, and the actions it reads bound somewhere; combinations are checked through.
    private static void CheckCondition(InputCondition condition, string at, string owner, EnhancedInputAction self, HashSet<EnhancedInputAction> bound, AddIssue add)
    {
        // A condition inside itself is reported once, at the top; its parts are not walked (they would never end).
        if (ConditionGraph.FindCycle(condition) is { } cycle)
        {
            add(IssueSeverity.Error, IssueRules.ConditionCycle, $"{owner}'s condition holds itself ({ConditionGraph.Describe(cycle)}): it never holds.", at);
            return;
        }
        // Too deep to ask whole: reported once, at the top, and not walked (the walk would go as deep as the conditions).
        if (ConditionGraph.NestsTooDeep(condition))
        {
            add(IssueSeverity.Error, IssueRules.NestingTooDeep, $"{owner}'s conditions nest more than {ConditionGuard.MaxDepth} deep: players stop there and it never holds.", at);
            return;
        }
        CheckConditionParts(condition, at, owner, self, bound, add);
    }

    private static void CheckConditionParts(InputCondition condition, string at, string owner, EnhancedInputAction self, HashSet<EnhancedInputAction> bound, AddIssue add)
    {
        switch (condition)
        {
            case null:
                add(IssueSeverity.Error, IssueRules.MissingCondition, $"{owner} has no condition.", at);
                return;
            case AllOfCondition all:
                CheckConditions(all.Conditions, at, "An All of condition", self, bound, add);
                return;
            case AnyOfCondition any:
                CheckConditions(any.Conditions, at, "An Any of condition", self, bound, add);
                return;
            case NotCondition not:
                if (not.Condition == null) add(IssueSeverity.Error, IssueRules.MissingCondition, "A Not condition has nothing to invert.", at);
                else CheckConditionParts(not.Condition, $"{at} not", "A Not condition", self, bound, add);
                return;
            case RuleCondition rule:
                if (rule.Error != null) add(IssueSeverity.Error, IssueRules.InvalidRule, $"A Rule condition does not parse: {rule.Error}", at);
                if (rule.HasDynamicActionNames)
                    add(IssueSeverity.Warning, IssueRules.DynamicRuleAction, "A Rule condition names an action other than by a literal string (held(\"aim\")): that call reads nothing, since actions a rule reads must be known before it runs.", at);
                foreach (var actionName in rule.ActionNames)
                {
                    if (self != null && (self.Name == actionName || self.Id == actionName))
                        add(IssueSeverity.Info, IssueRules.SelfCondition, $"A Rule condition reads its own action \"{actionName}\" (it sees the previous step's state).", at);
                    else if (!bound.Any(action => action != null && (action.Name == actionName || action.Id == actionName)))
                        add(IssueSeverity.Warning, IssueRules.UnboundConditionAction, $"A Rule condition reads \"{actionName}\", which no action bound in these contexts is called.", at);
                }
                return;
            case ContextCondition context when context.Context == null && string.IsNullOrEmpty(context.ContextId):
                add(IssueSeverity.Error, IssueRules.IncompleteCondition, "A Context condition names no context.", at);
                return;
            case ControlSchemeCondition scheme when string.IsNullOrEmpty(scheme.Scheme):
                add(IssueSeverity.Error, IssueRules.IncompleteCondition, "A Control scheme condition names no scheme.", at);
                return;
            case SettingCondition setting when string.IsNullOrEmpty(setting.Setting):
                add(IssueSeverity.Error, IssueRules.IncompleteCondition, "A Setting condition names no setting.", at);
                return;
            case ActionStatusCondition { Action: { } statusAction } status:
                if (!ActionStatusCondition.AppliesTo(status.Status, statusAction.ValueKind))
                    add(IssueSeverity.Warning, IssueRules.StatusKindMismatch, $"A Status condition asks whether {statusAction.Name} is {status.StatusWords}, which a {statusAction.ValueKind} action never is.", at);
                else if (status.Status == ActionStatus.JointTracked && string.IsNullOrWhiteSpace(status.Joint))
                    add(IssueSeverity.Error, IssueRules.IncompleteCondition, "A Status condition asks about a joint but names none.", at);
                break;
            case ActionEventCondition { Events: ActionEvents.None }:
                add(IssueSeverity.Warning, IssueRules.ConditionNoEvents, "An Action Event condition has no event picked: it never holds.", at);
                break;
            case OptionCondition { Action: { } enumAction } option:
                if (enumAction.ValueKind != ActionValueKind.Enum)
                    add(IssueSeverity.Warning, IssueRules.UnknownOption, $"An Option condition asks for an option of {enumAction.Name}, which is not an Enum action (it has none).", at);
                else if (enumAction.IndexOfOption(option.Option) < 0)
                    add(IssueSeverity.Warning, IssueRules.UnknownOption, $"Option \"{option.Option}\" is not one of {enumAction.Name}'s options (the condition never holds).", at);
                break;
        }

        var actions = new List<EnhancedInputAction>();
        condition.GatherActions(actions);
        bool needsAction = condition is ActionHeldCondition or ActionTriggeredCondition or ActionEventCondition or ActionValueCondition or ActionStatusCondition or OptionCondition;
        string name = condition.GetType().Name;
        if (needsAction && actions.Count == 0)
            add(IssueSeverity.Error, IssueRules.IncompleteCondition, $"{name} has no action.", at);
        foreach (var action in actions)
        {
            if (action == self)
                add(IssueSeverity.Info, IssueRules.SelfCondition, $"{name} reads its own action (it sees the previous step's state).", at);
            else if (!bound.Contains(action))
                add(IssueSeverity.Warning, IssueRules.UnboundConditionAction, $"{name} reads {action.Name}, which is not bound in any of these contexts.", at);
        }
    }

    private static void CheckConditions(Godot.Collections.Array<InputCondition> conditions, string at, string owner, EnhancedInputAction self, HashSet<EnhancedInputAction> bound, AddIssue add)
    {
        bool any = false;
        for (int i = 0; i < (conditions?.Count ?? 0); i++)
        {
            if (conditions[i] == null) { add(IssueSeverity.Warning, IssueRules.EmptySlot, "Empty condition slot.", $"{at} condition {i + 1}"); continue; }
            any = true;
            CheckConditionParts(conditions[i], $"{at} condition {i + 1}", owner, self, bound, add);
        }
        if (!any) add(IssueSeverity.Error, IssueRules.MissingCondition, $"{owner} has no conditions (it never holds).", at);
    }

    // The kind a modifier in an action's list sees when it runs (null when it does not run, or the action is unknown):
    // the action's own for a numeric action; for a structured one, that of the field it changes.
    private static ActionValueKind? KindSeenBy(InputModifier modifier, EnhancedInputAction self)
    {
        if (modifier is not { Enabled: true } || self == null) return null;
        var kind = self.ValueKind;
        if (!ValueFields.IsStructured(kind)) return modifier.SupportsKind(kind) ? kind : null;
        var field = ValueFields.Resolve(kind, modifier.Field);
        return modifier is not FieldMaskModifier && modifier.SupportsField(kind, field) ? modifier.ContextKindFor(kind, field) : null;
    }

    // A modifier that reads another action needs one, bound somewhere; a branch's chains are checked too. seen: the
    // kind the modifier receives when it runs (null when unknown or never), which a branch hands on to its chains.
    private static void CheckModifier(InputModifier modifier, string at, EnhancedInputAction self, HashSet<EnhancedInputAction> bound, AddIssue add, ActionValueKind? seen = null)
    {
        EnhancedInputAction needed = null;
        bool needs = false;
        string what = null;
        if (modifier == null)
        {
            add(IssueSeverity.Warning, IssueRules.EmptySlot, "Empty modifier slot.", at);
            return;
        }
        if (modifier.Enabled) CheckSettings(modifier, at, add, seen);
        switch (modifier)
        {
            case CombineModifier combine:
                (needs, needed, what) = (true, combine.Action, "A Combine modifier");
                break;
            case LatchModifier { Mode: LatchMode.Sample } latch:
                (needs, needed, what) = (true, latch.Action, "A Latch modifier in Sample mode");
                break;
            case BranchModifier branch when BranchModifier.NestsTooDeep(branch):
                ReportNestingTooDeep("Branch modifiers", at, add);
                return;
            case BranchModifier branch when BranchModifier.FindCycle(branch) is { } cycle:
                // Not walked further: its chains would lead back to it without end.
                add(IssueSeverity.Error, IssueRules.ModifierCycle, $"A Branch modifier holds itself ({DescribeCycle(cycle)}): there it passes its value through.", at);
                return;
            case BranchModifier branch:
                CheckBranch(branch, at, self, bound, add, seen);
                if (branch.UsesAction) (needs, needed, what) = (true, branch.Action, "A Branch modifier");
                break;
        }
        if (!needs) return;
        if (needed == null) add(IssueSeverity.Error, IssueRules.MissingModifierAction, $"{what} has no action to read.", at);
        else if (!bound.Contains(needed)) add(IssueSeverity.Warning, IssueRules.UnboundModifierAction, $"{what} reads {needed.Name}, which is not bound in any of these contexts.", at);
    }

    // A stage's numbers that leave it doing something else than its settings say (a deadzone with nothing above it, a
    // quantize step of zero, a remap from an empty range, a pulse with no interval...). NaN counts as out of range.
    // seen: the kind a modifier receives (null when unknown), so a remap is checked only on the axes it gets.
    private static void CheckSettings(Godot.Resource stage, string at, AddIssue add, ActionValueKind? seen = null)
    {
        int axes = seen is { } kind ? System.Math.Clamp(ValueKinds.ComponentCount(kind), 1, 3) : 1;
        string problem = stage switch
        {
            DeadzoneModifier deadzone when !(deadzone.Upper > deadzone.Lower)
                => string.Create(CultureInfo.InvariantCulture, $"A Deadzone modifier's Upper ({deadzone.Upper:0.###}) is not above its Lower ({deadzone.Lower:0.###}): any value past Lower is at full strength."),
            SmoothingModifier { Mode: SmoothingMode.Average or SmoothingMode.Median, Samples: < 1 } smoothing
                => $"A Smoothing modifier keeps {smoothing.Samples} samples: it keeps one, and smooths nothing.",
            QuantizeModifier { Mode: QuantizeMode.Steps } quantize when !(quantize.Step > 0f)
                => string.Create(CultureInfo.InvariantCulture, $"A Quantize modifier's Step ({quantize.Step:0.###}) is not above zero: values pass unchanged."),
            QuantizeModifier { Mode: QuantizeMode.Directions, Directions: < 2 } quantize
                => $"A Quantize modifier snaps to {quantize.Directions} directions (two at least): directions pass unchanged.",
            RemapModifier remap when EmptyRange(remap.InputMin, remap.InputMax, axes)
                => "A Remap modifier's InputMin and InputMax are the same on an axis it maps (or not numbers): that axis is always OutputMin.",
            TapTrigger { Taps: < 1 } tap
                => $"A Tap trigger asks for {tap.Taps} taps: it is a single tap.",
            PulseTrigger pulse when !(pulse.IntervalSeconds > 0f)
                => string.Create(CultureInfo.InvariantCulture, $"A Pulse trigger's IntervalSeconds ({pulse.IntervalSeconds:0.###}) is not above zero: it pulses at every evaluation."),
            _ => null,
        };
        if (problem != null) add(IssueSeverity.Warning, IssueRules.SettingOutOfRange, problem, at);
    }

    private static bool EmptyRange(Godot.Vector3 min, Godot.Vector3 max, int axes)
    {
        for (int i = 0; i < axes; i++)
            if (!(min[i] != max[i])) return true;
        return false;
    }

    // A branch's options must be its Enum action's, and the chains it runs are checked like any list.
    private static void CheckBranch(BranchModifier branch, string at, EnhancedInputAction self, HashSet<EnhancedInputAction> bound, AddIssue add, ActionValueKind? seen)
    {
        if (!FirstVisit(branch, seen)) return;
        bool blend = branch.Mix == BranchMix.Blend;
        bool cases = !blend && branch.Condition == BranchCondition.OptionCases;
        if (!blend && branch.Condition == BranchCondition.Condition)
            CheckCondition(branch.When, at, "A Branch modifier", self, bound, add);
        if (!blend && branch.Action != null && branch.Condition is BranchCondition.ActionOption or BranchCondition.OptionCases)
        {
            var action = branch.Action;
            if (action.ValueKind != ActionValueKind.Enum)
                add(IssueSeverity.Warning, IssueRules.UnknownOption, $"A Branch modifier asks for an option of {action.Name}, which is not an Enum action (it has none).", at);
            else if (cases)
            {
                for (int i = 0; i < branch.Cases.Count; i++)
                {
                    var item = branch.Cases[i];
                    if (item == null) add(IssueSeverity.Warning, IssueRules.EmptySlot, "Empty case slot.", $"{at} case {i + 1}");
                    else if (action.IndexOfOption(item.Option) < 0)
                        add(IssueSeverity.Warning, IssueRules.UnknownOption, $"Case option \"{item.Option}\" is not one of {action.Name}'s options (the case never runs).", $"{at} case {i + 1}");
                }
            }
            else if (action.IndexOfOption(branch.Option) < 0)
                add(IssueSeverity.Warning, IssueRules.UnknownOption, $"Option \"{branch.Option}\" is not one of {action.Name}'s options (Then never runs).", at);
        }
        if (!cases)
            for (int i = 0; i < branch.Then.Count; i++) CheckNested(branch.Then[i], $"{at} then {i + 1}");
        else
            for (int c = 0; c < branch.Cases.Count; c++)
            {
                var modifiers = branch.Cases[c]?.Modifiers;
                if (modifiers == null) continue;
                for (int i = 0; i < modifiers.Count; i++) CheckNested(modifiers[i], $"{at} case {c + 1}.{i + 1}");
            }
        for (int i = 0; i < branch.Else.Count; i++) CheckNested(branch.Else[i], $"{at} else {i + 1}");

        // A branch hands its chains the value it receives, and skips a nested modifier that does not take its kind: the
        // action's on a numeric action, the field's on a structured one (a number, a vector or a rotation). A disabled
        // modifier, or any inside a branch that does not run, is not reported.
        void CheckNested(InputModifier modifier, string where)
        {
            var kind = seen;
            bool runs = kind != null && modifier is { Enabled: true };
            CheckModifier(modifier, where, self, bound, add, runs ? kind : null);
            if (runs && !modifier.SupportsKind(kind.Value))
                add(IssueSeverity.Error, IssueRules.UnsupportedModifier,
                    ValueFields.IsStructured(self.ValueKind)
                        ? $"{InputProfiler.NameOf(modifier)} inside a Branch modifier receives {kind.Value} values here (a field of the {self.ValueKind} value) and does not work on them (it is skipped)."
                        : $"{InputProfiler.NameOf(modifier)} inside a Branch modifier does not work on {kind.Value} values (it is skipped).", where);
        }
    }

    // Actions that read each other in a loop (a chord on one reads the other, whose Combine modifier reads it back…): a
    // player evaluates each when the other asks, so in the loop one of them sees the other as it was at its previous
    // evaluation. Not an error — just an order to know about. Unconditional fire-action feedback is action-event-loop.
    private static void CheckReadCycles(List<EnhancedInputMappingContext> contexts, List<EnhancedInputAction> actions, List<BindingIssue> issues)
    {
        var names = new Dictionary<string, EnhancedInputAction>();
        foreach (var action in actions)
            if (!string.IsNullOrEmpty(action.Name)) names.TryAdd(action.Name, action);
        var collector = new ReadCollector(name => names.TryGetValue(name, out var found) ? found : null);
        var reads = new Dictionary<EnhancedInputAction, HashSet<EnhancedInputAction>>();
        HashSet<EnhancedInputAction> ReadsOf(EnhancedInputAction action)
        {
            if (!reads.TryGetValue(action, out var set)) reads[action] = set = new HashSet<EnhancedInputAction>();
            return set;
        }
        void Note(EnhancedInputAction action)
        {
            foreach (var read in collector.Actions)
                if (read != null && read != action) ReadsOf(action).Add(read);   // reading itself is self-condition's
            collector.Clear();
        }
        foreach (var context in contexts)
            foreach (var binding in context.BindingList.Items)
            {
                if (binding?.Action == null) continue;
                if (ReadsSafely(collector, binding.TriggerList, binding.ModifierList) is not { } threw) Note(binding.Action);
                else
                {
                    collector.Clear();
                    if (!issues.Exists(i => i.Rule == IssueRules.StageThrew && ReferenceEquals(i.Binding, binding)))
                        issues.Add(new BindingIssue
                        {
                            Severity = IssueSeverity.Error, Context = context, Binding = binding, BindingIndex = context.BindingList.Items.IndexOf(binding),
                            Action = binding.Action, Rule = IssueRules.StageThrew, Message = StageThrewMessage(threw, "binding"), Subject = threw.Where,
                        });
                }
            }
        foreach (var action in actions)
        {
            if (ReadsSafely(collector, action.Stages.Triggers, action.Stages.Modifiers) is not { } threw) Note(action);
            else
            {
                collector.Clear();
                if (!issues.Exists(i => i.Rule == IssueRules.StageThrew && i.Action == action && i.Binding == null))
                    issues.Add(new BindingIssue
                    {
                        Severity = IssueSeverity.Error, Action = action, Rule = IssueRules.StageThrew,
                        Message = $"{action.Name}: {StageThrewMessage(threw, "action's own stages")}", Subject = threw.Where,
                    });
            }
        }

        foreach (var action in actions)
        {
            if (!reads.ContainsKey(action)) continue;
            // The shortest way back to it, if any.
            var from = new Dictionary<EnhancedInputAction, EnhancedInputAction>();
            var queue = new Queue<EnhancedInputAction>();
            queue.Enqueue(action);
            EnhancedInputAction last = null;
            while (queue.Count > 0 && last == null)
            {
                var current = queue.Dequeue();
                if (!reads.TryGetValue(current, out var next)) continue;
                foreach (var read in next)
                {
                    if (read == action) { last = current; break; }
                    if (from.TryAdd(read, current)) queue.Enqueue(read);
                }
            }
            if (last == null) continue;
            var path = new List<string> { action.Name };
            for (var step = last; step != action && step != null; step = from.GetValueOrDefault(step)) path.Insert(1, step.Name);
            path.Add(action.Name);
            issues.Add(new BindingIssue
            {
                Severity = IssueSeverity.Info, Action = action, Rule = IssueRules.ActionReadCycle,
                Message = $"{action.Name} reads actions that read it back ({string.Join(" → ", path)}): within that loop one of them sees the other as it was at its previous evaluation.",
            });
        }
    }

    // What stages read, into the collector; the failure when a stage of the project's throws on the way.
    private static StageFault ReadsSafely(ReadCollector collector, Godot.Collections.Array<InputTrigger> triggers, Godot.Collections.Array<InputModifier> modifiers)
    {
        var outer = StageGuard.BeginScope();
        StageFault threw;
        try
        {
            foreach (var trigger in TriggerGroup.Leaves(triggers, enabledOnly: true)) collector.Trigger(trigger);
            foreach (var modifier in modifiers) collector.Modifier(modifier);
        }
        finally { threw = StageGuard.EndScope(outer); }
        return threw;
    }

    /// <summary>
    /// Whether triggers fire their binding by themselves, without the binding's own input: a macro (it reads its steps'
    /// inputs and actions). Such a binding needs no input of its own.
    /// </summary>
    public static bool FiresWithoutInput(IEnumerable<InputTrigger> triggers)
    {
        if (triggers == null) return false;
        foreach (var trigger in TriggerGroup.Leaves(triggers, enabledOnly: true))
            if (trigger is SequenceTrigger) return true;
        return false;
    }

    /// <summary>A cycle of resources in words, by their names or types: "Composite → Composite", "Branch → Branch".</summary>
    internal static string DescribeCycle<T>(IEnumerable<T> cycle) where T : Godot.Resource
    {
        var names = new List<string>();
        foreach (var item in cycle)
        {
            string name = item switch
            {
                null => "none",
                _ when !string.IsNullOrEmpty(item.ResourceName) => item.ResourceName,
                InputSource source => source.Kind == SourceKind.Composite ? $"{source.CompositeMode} composite" : source.Describe(),
                InputModifier modifier => InputProfiler.NameOf(modifier),
                _ when !string.IsNullOrEmpty(item.ResourcePath) => System.IO.Path.GetFileNameWithoutExtension(item.ResourcePath),
                _ => item.GetType().Name,
            };
            names.Add(name);
        }
        return string.Join(" → ", names);
    }

    private static bool IsPlain(ActionBinding binding)
        => !HasAny(binding.TriggerList) && !HasAny(binding.Action.Stages.Triggers);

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

    /// <summary>
    /// How many axes a source fills (1 for buttons and single axes; 0 without a source): its
    /// <see cref="InputSource.Axes"/>, and 4 when the input does not say (it can carry any shape and is not checked).
    /// </summary>
    public static int Dimensions(InputSource source) => source == null ? 0 : source.Axes ?? 4;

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
internal static class IssueRules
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
    public const string UnboundTriggerAction = "unbound-trigger-action";
    public const string ControllersWithoutPad = "controllers-without-pad";
    public const string MissingModifierAction = "missing-modifier-action";
    public const string UnboundModifierAction = "unbound-modifier-action";
    public const string DeltaTimeOnMixedInputs = "delta-time-on-mixed-inputs";
    public const string MissingCondition = "missing-condition";
    public const string IncompleteCondition = "incomplete-condition";
    public const string UnboundConditionAction = "unbound-condition-action";
    public const string SelfCondition = "self-condition";
    public const string ReleaseWindowTooShort = "release-window-too-short";
    public const string TapOfAnyLength = "tap-of-any-length";
    public const string InvalidRule = "invalid-rule";
    public const string MissingSequence = "missing-sequence";
    public const string SequenceNoEnd = "sequence-no-end";
    public const string SequenceUnreachableNode = "sequence-unreachable-node";
    public const string SequenceMissingInput = "sequence-missing-input";
    public const string SequenceEmptyEvent = "sequence-empty-event";
    public const string SequenceWindowSwapped = "sequence-window-swapped";
    public const string SequenceDuplicateId = "sequence-duplicate-id";
    public const string SequenceDanglingLink = "sequence-dangling-link";
    public const string SequenceInstantCycle = "sequence-instant-cycle";
    public const string SequenceValueCycle = "sequence-value-cycle";
    public const string SequenceStructuredValue = "sequence-structured-value";
    public const string ActionEventLoop = "action-event-loop";
    public const string SequenceDeadEnd = "sequence-dead-end";
    public const string SequenceModifierKind = "sequence-modifier-kind";
    public const string SequenceChordDuplicate = "sequence-chord-duplicate";
    public const string SequenceAmbiguousAlternatives = "sequence-ambiguous-alternatives";
    public const string SequenceNoSteps = "sequence-no-steps";
    public const string SequenceNoEvents = "sequence-no-events";
    public const string ConditionNoEvents = "condition-no-events";
    public const string ConditionCycle = "condition-cycle";

    /// <summary>A trigger group holds itself, directly or through others: it stays idle.</summary>
    public const string TriggerGroupCycle = "trigger-group-cycle";

    /// <summary>A trigger group has no enabled trigger: it acts as an empty set (a blocker group never blocks).</summary>
    public const string EmptyTriggerGroup = "empty-trigger-group";
    public const string DynamicRuleAction = "rule-dynamic-action";
    public const string StatusKindMismatch = "condition-status-kind";
    public const string SourceCycle = "source-cycle";

    /// <summary>A composite input nests composites deeper than <see cref="InputSource.MaxCompositeDepth"/>.</summary>
    public const string SourceTooDeep = "source-too-deep";
    public const string NestingTooDeep = "nesting-too-deep";

    /// <summary>
    /// One evaluation of a list's stages would enter more trigger groups, macros and branch modifiers than players
    /// allow (<see cref="ReentryGuard.MaxEntries"/>): a stage reached many ways counts once per way.
    /// </summary>
    public const string NestingTooManyPaths = "nesting-too-many-paths";

    /// <summary>
    /// A stage of the project's (a custom modifier, trigger, condition or sequence node) threw while the validator read
    /// what players read of it (what it reads, the kinds and fields it supports, its role): players refuse the binding
    /// or action while it does (see <see cref="StageGuard"/>).
    /// </summary>
    public const string StageThrew = "stage-threw";

    /// <summary>
    /// An input that is not one (a sentinel joypad button or axis, a side on a key that has none, a composite whose part
    /// count does not fit its mode…): it has no source path (<see cref="InputSourcePath"/>).
    /// </summary>
    public const string InvalidSource = "invalid-source";
    public const string ModifierCycle = "modifier-cycle";
    public const string SequenceNestedCycle = "sequence-nested-cycle";
    public const string ActionReadCycle = "action-read-cycle";

    /// <summary>A modifier's or trigger's setting is outside the range it works in (it does something else than it says).</summary>
    public const string SettingOutOfRange = "setting-out-of-range";
    /// <summary>A problem in a config's binding layouts (<see cref="InputBindingLayout.Validate"/>): its Subject is the layout's id.</summary>
    public const string Layout = "layout";
#pragma warning restore CS1591

    private static readonly Dictionary<string, string> Titles = new()
    {
        [Layout] = "Binding layout",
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
        [UnboundTriggerAction] = "Trigger action not mapped",
        [ControllersWithoutPad] = "Controller limit on non-pad input",
        [MissingModifierAction] = "Modifier without its action",
        [UnboundModifierAction] = "Modifier action not mapped",
        [DeltaTimeOnMixedInputs] = "Delta time on mixed inputs",
        [MissingCondition] = "Missing condition",
        [IncompleteCondition] = "Condition not filled in",
        [UnboundConditionAction] = "Condition action not mapped",
        [SelfCondition] = "Condition reads its own action",
        [ReleaseWindowTooShort] = "Release window shorter than the hold",
        [TapOfAnyLength] = "Single tap of any length",
        [InvalidRule] = "Rule does not parse",
        [MissingSequence] = "Sequence trigger without a sequence",
        [SequenceNoEnd] = "Sequence never ends",
        [SequenceUnreachableNode] = "Sequence step never reached",
        [SequenceMissingInput] = "Sequence step without its input",
        [SequenceEmptyEvent] = "Sequence marker without its event",
        [SequenceWindowSwapped] = "Sequence step window swapped",
        [SequenceDuplicateId] = "Sequence nodes share an id",
        [SequenceDanglingLink] = "Sequence link to a missing node",
        [SequenceInstantCycle] = "Sequence loops without waiting",
        [SequenceValueCycle] = "Sequence modifiers wired in a loop",
        [SequenceStructuredValue] = "Sequence step reads a structured value",
        [ActionEventLoop] = "Action event fires its action again",
        [SequenceDeadEnd] = "Sequence branch never reaches the end",
        [SequenceModifierKind] = "Modifier cannot apply to the step",
        [SequenceChordDuplicate] = "Chord presses one input twice",
        [SequenceAmbiguousAlternatives] = "Sequence alternatives wait for the same thing",
        [SequenceNoSteps] = "Sequence has no step to wait for",
        [SequenceNoEvents] = "Sequence step waits for no event",
        [ConditionNoEvents] = "Condition waits for no event",
        [ConditionCycle] = "Condition holds itself",
        [TriggerGroupCycle] = "Trigger group holds itself",
        [EmptyTriggerGroup] = "Trigger group with no enabled trigger",
        [DynamicRuleAction] = "Rule names an action at run time",
        [StatusKindMismatch] = "Status the action's kind never has",
        [SourceCycle] = "Input holds itself",
        [SourceTooDeep] = "Input nested too deep",
        [NestingTooDeep] = "Nested too deep",
        [NestingTooManyPaths] = "Nested too many ways",
        [StageThrew] = "A stage threw",
        [InvalidSource] = "Input is not an input",
        [ModifierCycle] = "Branch holds itself",
        [SequenceNestedCycle] = "Macro holds itself",
        [ActionReadCycle] = "Actions read each other",
        [SettingOutOfRange] = "Setting out of range",
    };

    /// <summary>A rule's name for people; the code itself for a rule this version does not know.</summary>
    public static string TitleOf(string rule) => rule != null && Titles.TryGetValue(rule, out var title) ? title : rule ?? string.Empty;

    /// <summary>Every rule code.</summary>
    public static IEnumerable<string> All => Titles.Keys;
}

