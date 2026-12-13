using System;

namespace GodotEnhancedInput;

/// <summary>
/// The plugin's stable diagnostic codes, for tools that read problems without parsing messages: the editor, the
/// debugger, tests and other integrations. A code's number never changes and is never reused (tools/BindingGenerator's
/// check fails on a code that disappears or changes its rule). Its text is "GEI" and the number:
/// <see cref="SharedRebindId"/> is GEI1006. 1000s: the configuration's validation (each a check of the validator, its
/// rule id on <c>BindingIssue.Rule</c>); 2000s: problems found while running (a script call with an unknown action);
/// a new area takes the next free thousand.
/// </summary>
/// <remarks>
/// Each code's rule id and title come from its [DiagnosticInfo] in this file; the generator writes them into a static
/// table and docs/metadata/diagnostics.json. Add a code at the end of its range.
/// </remarks>
public enum InputDiagnosticCode
{
    /// <summary>No code: a problem from a version or an extension that does not give one.</summary>
    [DiagnosticInfo("", "Unknown problem")]
    None = 0,

    /// <summary>Empty mapping context.</summary>
    [DiagnosticInfo("empty-context", "Empty mapping context")]
    EmptyContext = 1001,

    /// <summary>Empty slot.</summary>
    [DiagnosticInfo("empty-slot", "Empty slot")]
    EmptySlot = 1002,

    /// <summary>Mapping without an action.</summary>
    [DiagnosticInfo("no-action", "Mapping without an action")]
    NoAction = 1003,

    /// <summary>Missing physical input.</summary>
    [DiagnosticInfo("no-input", "Missing physical input")]
    NoInput = 1004,

    /// <summary>Fewer axes than the action.</summary>
    [DiagnosticInfo("fewer-axes", "Fewer axes than the action")]
    FewerAxes = 1005,

    /// <summary>Shared rebind id.</summary>
    [DiagnosticInfo("shared-rebind-id", "Shared rebind id")]
    SharedRebindId = 1006,

    /// <summary>Input mapped twice.</summary>
    [DiagnosticInfo("duplicate-input", "Input mapped twice")]
    DuplicateInput = 1007,

    /// <summary>Input drives two actions.</summary>
    [DiagnosticInfo("input-drives-two-actions", "Input drives two actions")]
    InputDrivesTwoActions = 1008,

    /// <summary>Unnamed action.</summary>
    [DiagnosticInfo("unnamed-action", "Unnamed action")]
    UnnamedAction = 1009,

    /// <summary>Duplicate action name.</summary>
    [DiagnosticInfo("duplicate-action-name", "Duplicate action name")]
    DuplicateActionName = 1010,

    /// <summary>Input cannot give this value.</summary>
    [DiagnosticInfo("wrong-source", "Input cannot give this value")]
    WrongSource = 1011,

    /// <summary>Input carries no record.</summary>
    [DiagnosticInfo("no-record", "Input carries no record")]
    NoRecord = 1012,

    /// <summary>Position only.</summary>
    [DiagnosticInfo("position-only", "Position only")]
    PositionOnly = 1013,

    /// <summary>No option selected.</summary>
    [DiagnosticInfo("no-option", "No option selected")]
    NoOption = 1014,

    /// <summary>Unknown option.</summary>
    [DiagnosticInfo("unknown-option", "Unknown option")]
    UnknownOption = 1015,

    /// <summary>Parts on different devices.</summary>
    [DiagnosticInfo("mixed-devices", "Parts on different devices")]
    MixedDevices = 1016,

    /// <summary>Accumulation ignored.</summary>
    [DiagnosticInfo("accumulation-ignored", "Accumulation ignored")]
    AccumulationIgnored = 1017,

    /// <summary>Enum without options.</summary>
    [DiagnosticInfo("no-options", "Enum without options")]
    NoOptions = 1018,

    /// <summary>Option without an id.</summary>
    [DiagnosticInfo("option-without-id", "Option without an id")]
    OptionWithoutId = 1019,

    /// <summary>Duplicate option id.</summary>
    [DiagnosticInfo("duplicate-option-id", "Duplicate option id")]
    DuplicateOptionId = 1020,

    /// <summary>Unknown default option.</summary>
    [DiagnosticInfo("unknown-default-option", "Unknown default option")]
    UnknownDefaultOption = 1021,

    /// <summary>Integer range swapped.</summary>
    [DiagnosticInfo("integer-range-swapped", "Integer range swapped")]
    IntegerRangeSwapped = 1022,

    /// <summary>Modifier cannot apply.</summary>
    [DiagnosticInfo("unsupported-modifier", "Modifier cannot apply")]
    UnsupportedModifier = 1023,

    /// <summary>Trigger field missing.</summary>
    [DiagnosticInfo("missing-trigger-field", "Trigger field missing")]
    MissingTriggerField = 1024,

    /// <summary>Trigger action not mapped.</summary>
    [DiagnosticInfo("unbound-trigger-action", "Trigger action not mapped")]
    UnboundTriggerAction = 1025,

    /// <summary>Controller limit on non-pad input.</summary>
    [DiagnosticInfo("controllers-without-pad", "Controller limit on non-pad input")]
    ControllersWithoutPad = 1026,

    /// <summary>Modifier without its action.</summary>
    [DiagnosticInfo("missing-modifier-action", "Modifier without its action")]
    MissingModifierAction = 1027,

    /// <summary>Modifier action not mapped.</summary>
    [DiagnosticInfo("unbound-modifier-action", "Modifier action not mapped")]
    UnboundModifierAction = 1028,

    /// <summary>Delta time on mixed inputs.</summary>
    [DiagnosticInfo("delta-time-on-mixed-inputs", "Delta time on mixed inputs")]
    DeltaTimeOnMixedInputs = 1029,

    /// <summary>Missing condition.</summary>
    [DiagnosticInfo("missing-condition", "Missing condition")]
    MissingCondition = 1030,

    /// <summary>Condition not filled in.</summary>
    [DiagnosticInfo("incomplete-condition", "Condition not filled in")]
    IncompleteCondition = 1031,

    /// <summary>Condition action not mapped.</summary>
    [DiagnosticInfo("unbound-condition-action", "Condition action not mapped")]
    UnboundConditionAction = 1032,

    /// <summary>Condition reads its own action.</summary>
    [DiagnosticInfo("self-condition", "Condition reads its own action")]
    SelfCondition = 1033,

    /// <summary>Release window shorter than the hold.</summary>
    [DiagnosticInfo("release-window-too-short", "Release window shorter than the hold")]
    ReleaseWindowTooShort = 1034,

    /// <summary>Single tap of any length.</summary>
    [DiagnosticInfo("tap-of-any-length", "Single tap of any length")]
    TapOfAnyLength = 1035,

    /// <summary>Rule does not parse.</summary>
    [DiagnosticInfo("invalid-rule", "Rule does not parse")]
    InvalidRule = 1036,

    /// <summary>Sequence trigger without a sequence.</summary>
    [DiagnosticInfo("missing-sequence", "Sequence trigger without a sequence")]
    MissingSequence = 1037,

    /// <summary>Sequence never ends.</summary>
    [DiagnosticInfo("sequence-no-end", "Sequence never ends")]
    SequenceNoEnd = 1038,

    /// <summary>Sequence step never reached.</summary>
    [DiagnosticInfo("sequence-unreachable-node", "Sequence step never reached")]
    SequenceUnreachableNode = 1039,

    /// <summary>Sequence step without its input.</summary>
    [DiagnosticInfo("sequence-missing-input", "Sequence step without its input")]
    SequenceMissingInput = 1040,

    /// <summary>Sequence marker without its event.</summary>
    [DiagnosticInfo("sequence-empty-event", "Sequence marker without its event")]
    SequenceEmptyEvent = 1041,

    /// <summary>Sequence step window swapped.</summary>
    [DiagnosticInfo("sequence-window-swapped", "Sequence step window swapped")]
    SequenceWindowSwapped = 1042,

    /// <summary>Sequence nodes share an id.</summary>
    [DiagnosticInfo("sequence-duplicate-id", "Sequence nodes share an id")]
    SequenceDuplicateId = 1043,

    /// <summary>Sequence link to a missing node.</summary>
    [DiagnosticInfo("sequence-dangling-link", "Sequence link to a missing node")]
    SequenceDanglingLink = 1044,

    /// <summary>Sequence loops without waiting.</summary>
    [DiagnosticInfo("sequence-instant-cycle", "Sequence loops without waiting")]
    SequenceInstantCycle = 1045,

    /// <summary>Sequence modifiers wired in a loop.</summary>
    [DiagnosticInfo("sequence-value-cycle", "Sequence modifiers wired in a loop")]
    SequenceValueCycle = 1046,

    /// <summary>Sequence step reads a structured value.</summary>
    [DiagnosticInfo("sequence-structured-value", "Sequence step reads a structured value")]
    SequenceStructuredValue = 1047,

    /// <summary>Action event fires its action again.</summary>
    [DiagnosticInfo("action-event-loop", "Action event fires its action again")]
    ActionEventLoop = 1048,

    /// <summary>Sequence branch never reaches the end.</summary>
    [DiagnosticInfo("sequence-dead-end", "Sequence branch never reaches the end")]
    SequenceDeadEnd = 1049,

    /// <summary>Modifier cannot apply to the step.</summary>
    [DiagnosticInfo("sequence-modifier-kind", "Modifier cannot apply to the step")]
    SequenceModifierKind = 1050,

    /// <summary>Chord presses one input twice.</summary>
    [DiagnosticInfo("sequence-chord-duplicate", "Chord presses one input twice")]
    SequenceChordDuplicate = 1051,

    /// <summary>Sequence alternatives wait for the same thing.</summary>
    [DiagnosticInfo("sequence-ambiguous-alternatives", "Sequence alternatives wait for the same thing")]
    SequenceAmbiguousAlternatives = 1052,

    /// <summary>Sequence has no step to wait for.</summary>
    [DiagnosticInfo("sequence-no-steps", "Sequence has no step to wait for")]
    SequenceNoSteps = 1053,

    /// <summary>Sequence step waits for no event.</summary>
    [DiagnosticInfo("sequence-no-events", "Sequence step waits for no event")]
    SequenceNoEvents = 1054,

    /// <summary>Condition waits for no event.</summary>
    [DiagnosticInfo("condition-no-events", "Condition waits for no event")]
    ConditionNoEvents = 1055,

    /// <summary>Condition holds itself.</summary>
    [DiagnosticInfo("condition-cycle", "Condition holds itself")]
    ConditionCycle = 1056,

    /// <summary>A trigger group holds itself, directly or through others: it stays idle.</summary>
    [DiagnosticInfo("trigger-group-cycle", "Trigger group holds itself")]
    TriggerGroupCycle = 1057,

    /// <summary>A trigger group has no enabled trigger: it acts as an empty set (a blocker group never blocks).</summary>
    [DiagnosticInfo("empty-trigger-group", "Trigger group with no enabled trigger")]
    EmptyTriggerGroup = 1058,

    /// <summary>Rule names an action at run time.</summary>
    [DiagnosticInfo("rule-dynamic-action", "Rule names an action at run time")]
    DynamicRuleAction = 1059,

    /// <summary>Status the action's kind never has.</summary>
    [DiagnosticInfo("condition-status-kind", "Status the action's kind never has")]
    StatusKindMismatch = 1060,

    /// <summary>Input holds itself.</summary>
    [DiagnosticInfo("source-cycle", "Input holds itself")]
    SourceCycle = 1061,

    /// <summary>A composite input nests composites deeper than <see cref="InputSource.MaxCompositeDepth"/>.</summary>
    [DiagnosticInfo("source-too-deep", "Input nested too deep")]
    SourceTooDeep = 1062,

    /// <summary>Branch holds itself.</summary>
    [DiagnosticInfo("modifier-cycle", "Branch holds itself")]
    ModifierCycle = 1063,

    /// <summary>Macro holds itself.</summary>
    [DiagnosticInfo("sequence-nested-cycle", "Macro holds itself")]
    SequenceNestedCycle = 1064,

    /// <summary>Actions read each other.</summary>
    [DiagnosticInfo("action-read-cycle", "Actions read each other")]
    ActionReadCycle = 1065,

    /// <summary>A modifier's or trigger's setting is outside the range it works in (it does something else than it says).</summary>
    [DiagnosticInfo("setting-out-of-range", "Setting out of range")]
    SettingOutOfRange = 1066,

    /// <summary>A problem in a config's binding layouts (<see cref="InputBindingLayout.Validate"/>): its Subject is the layout's id.</summary>
    [DiagnosticInfo("layout", "Binding layout")]
    Layout = 1067,

    /// <summary>An input's path is not a valid source (it does not parse or does not round-trip), so it reads nothing.</summary>
    [DiagnosticInfo("invalid-source", "Input is not an input")]
    InvalidSource = 1068,

    /// <summary>A modifier that multiplies by the frame time or sums over time (Scale by delta time, Integrate) reads a position: the result depends on the frame rate.</summary>
    [DiagnosticInfo("delta-time-on-position", "Delta time on a position")]
    DeltaTimeOnPosition = 1069,

    /// <summary>Trigger groups or branch modifiers nest deeper than players evaluate (<c>ReentryGuard.MaxDepth</c>): the deeper ones never run.</summary>
    [DiagnosticInfo("nesting-too-deep", "Nested too deep")]
    NestingTooDeep = 1070,

    /// <summary>A script named an action that is not in the user's configuration (by resource, id or name).</summary>
    [DiagnosticInfo("unknown-action", "Unknown action")]
    UnknownAction = 2001,

    /// <summary>A script named a mapping context that is not in the user's configuration.</summary>
    [DiagnosticInfo("unknown-context", "Unknown mapping context")]
    UnknownContext = 2002,

    /// <summary>A call on a user, feature or handle that has closed: nothing changed.</summary>
    [DiagnosticInfo("closed", "Used after closing")]
    Closed = 2003,

    /// <summary>A call's argument was refused (null, out of range, the wrong kind): nothing changed.</summary>
    [DiagnosticInfo("invalid-argument", "Invalid argument")]
    InvalidArgument = 2004,

    /// <summary>A call is not allowed in the object's current state (a change during a tick, a second capture): nothing changed.</summary>
    [DiagnosticInfo("invalid-state", "Not allowed now")]
    InvalidState = 2005,
}

/// <summary>A diagnostic code's rule id and title, for the generated table. Internal: only the plugin defines codes.</summary>
[AttributeUsage(AttributeTargets.Field)]
internal sealed class DiagnosticInfoAttribute : Attribute
{
    public DiagnosticInfoAttribute(string rule, string title)
    {
        Rule = rule;
        Title = title;
    }

    public string Rule { get; }

    public string Title { get; }
}
