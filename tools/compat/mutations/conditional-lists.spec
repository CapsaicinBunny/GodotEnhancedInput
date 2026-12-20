# Mutations for the conditionally saved stage lists (ConditionalStorageTests). One textual change per mutant.
# id|list|defect|file (from addons/godot_enhanced_input)|original|replacement
# The original must occur exactly once in the file. \n is a newline, \| a literal |. Run with run.py in this folder.
#
# EnhancedInputAction.Modifiers (stored only when not empty)
AM-rename|EnhancedInputAction.Modifiers|renamed|Resources/EnhancedInputAction.cs|    [Export]\n    public Array<InputModifier> Modifiers\n|    [Export] public Array<InputModifier> ActionModifiers { get => Modifiers; set => Modifiers = value; }\n    public Array<InputModifier> Modifiers\n
AM-remove|EnhancedInputAction.Modifiers|removed|Resources/EnhancedInputAction.cs|    [Export]\n    public Array<InputModifier> Modifiers\n|    public Array<InputModifier> Modifiers\n
AM-discard|EnhancedInputAction.Modifiers|contents discarded|Resources/EnhancedInputAction.cs|Stages.Modifiers = value;|Stages.Modifiers = new();
AM-reorder|EnhancedInputAction.Modifiers|order changed|Resources/EnhancedInputAction.cs|Stages.Modifiers = value;|Stages.Modifiers = value == null ? null : new(System.Linq.Enumerable.Reverse(value));
AM-unshare|EnhancedInputAction.Modifiers|shared reference split|Resources/EnhancedInputAction.cs|Stages.Modifiers = value;|Stages.Modifiers = value == null ? null : new(System.Linq.Enumerable.Select(value, e => (InputModifier)e.Duplicate()));
AM-default|EnhancedInputAction.Modifiers|wrong default|Resources/EnhancedInputAction.cs|    public Array<InputModifier> Modifiers = new();|    public Array<InputModifier> Modifiers = new() { new NegateModifier() };
AM-always|EnhancedInputAction.Modifiers|condition changed (always stored)|Resources/EnhancedInputAction.cs|(name == nameof(Modifiers) && (Stages.Modifiers?.Count ?? 0) == 0) \|\| |
AM-widen|EnhancedInputAction.Modifiers|condition changed (one element dropped)|Resources/EnhancedInputAction.cs|(Stages.Modifiers?.Count ?? 0) == 0|(Stages.Modifiers?.Count ?? 0) <= 1
#
# EnhancedInputAction.Triggers (stored only when not empty)
AT-rename|EnhancedInputAction.Triggers|renamed|Resources/EnhancedInputAction.cs|    [Export]\n    public Array<InputTrigger> Triggers\n|    [Export] public Array<InputTrigger> ActionTriggers { get => Triggers; set => Triggers = value; }\n    public Array<InputTrigger> Triggers\n
AT-remove|EnhancedInputAction.Triggers|removed|Resources/EnhancedInputAction.cs|    [Export]\n    public Array<InputTrigger> Triggers\n|    public Array<InputTrigger> Triggers\n
AT-discard|EnhancedInputAction.Triggers|contents discarded|Resources/EnhancedInputAction.cs|Stages.Triggers = value;|Stages.Triggers = new();
AT-reorder|EnhancedInputAction.Triggers|order changed|Resources/EnhancedInputAction.cs|Stages.Triggers = value;|Stages.Triggers = value == null ? null : new(System.Linq.Enumerable.Reverse(value));
AT-unshare|EnhancedInputAction.Triggers|shared reference split|Resources/EnhancedInputAction.cs|Stages.Triggers = value;|Stages.Triggers = value == null ? null : new(System.Linq.Enumerable.Select(value, e => (InputTrigger)e.Duplicate()));
AT-default|EnhancedInputAction.Triggers|wrong default|Resources/EnhancedInputAction.cs|    public Array<InputTrigger> Triggers = new();|    public Array<InputTrigger> Triggers = new() { new PressedTrigger() };
AT-always|EnhancedInputAction.Triggers|condition changed (always stored)|Resources/EnhancedInputAction.cs| \|\| (name == nameof(Triggers) && (Stages.Triggers?.Count ?? 0) == 0)|
AT-widen|EnhancedInputAction.Triggers|condition changed (one element dropped)|Resources/EnhancedInputAction.cs|(Stages.Triggers?.Count ?? 0) == 0|(Stages.Triggers?.Count ?? 0) <= 1
#
# ActionBinding.Modifiers (always stored)
BM-rename|ActionBinding.Modifiers|renamed|Resources/ActionBinding.cs|    [Export]\n    public Array<InputModifier> Modifiers\n|    [Export] public Array<InputModifier> BindingModifiers { get => Modifiers; set => Modifiers = value; }\n    public Array<InputModifier> Modifiers\n
BM-remove|ActionBinding.Modifiers|removed|Resources/ActionBinding.cs|    [Export]\n    public Array<InputModifier> Modifiers\n|    public Array<InputModifier> Modifiers\n
BM-discard|ActionBinding.Modifiers|contents discarded|Resources/ActionBinding.cs|_modifiers = value ?? new();|_modifiers = new();
BM-reorder|ActionBinding.Modifiers|order changed|Resources/ActionBinding.cs|_modifiers = value ?? new();|_modifiers = value == null ? new() : new(System.Linq.Enumerable.Reverse(value));
BM-unshare|ActionBinding.Modifiers|shared reference split|Resources/ActionBinding.cs|_modifiers = value ?? new();|_modifiers = value == null ? new() : new(System.Linq.Enumerable.Select(value, e => (InputModifier)e.Duplicate()));
BM-default|ActionBinding.Modifiers|wrong default|Resources/ActionBinding.cs|    private Array<InputModifier> _modifiers = new();|    private Array<InputModifier> _modifiers = new() { new NegateModifier() };
BM-empty|ActionBinding.Modifiers|condition changed (omitted when empty)|Resources/ActionBinding.cs|        if (property["name"].AsString() != nameof(OptionId)) return;|        if (property["name"].AsString() == nameof(Modifiers) && _modifiers.Count == 0) property["usage"] = property["usage"].AsInt64() & ~(long)PropertyUsageFlags.Storage;\n        if (property["name"].AsString() != nameof(OptionId)) return;
BM-widen|ActionBinding.Modifiers|condition changed (one element dropped)|Resources/ActionBinding.cs|        if (property["name"].AsString() != nameof(OptionId)) return;|        if (property["name"].AsString() == nameof(Modifiers) && _modifiers.Count <= 1) property["usage"] = property["usage"].AsInt64() & ~(long)PropertyUsageFlags.Storage;\n        if (property["name"].AsString() != nameof(OptionId)) return;
#
# ActionBinding.Triggers (always stored)
BT-rename|ActionBinding.Triggers|renamed|Resources/ActionBinding.cs|    [Export]\n    public Array<InputTrigger> Triggers\n|    [Export] public Array<InputTrigger> BindingTriggers { get => Triggers; set => Triggers = value; }\n    public Array<InputTrigger> Triggers\n
BT-remove|ActionBinding.Triggers|removed|Resources/ActionBinding.cs|    [Export]\n    public Array<InputTrigger> Triggers\n|    public Array<InputTrigger> Triggers\n
BT-discard|ActionBinding.Triggers|contents discarded|Resources/ActionBinding.cs|_triggers = value ?? new();|_triggers = new();
BT-reorder|ActionBinding.Triggers|order changed|Resources/ActionBinding.cs|_triggers = value ?? new();|_triggers = value == null ? new() : new(System.Linq.Enumerable.Reverse(value));
BT-unshare|ActionBinding.Triggers|shared reference split|Resources/ActionBinding.cs|_triggers = value ?? new();|_triggers = value == null ? new() : new(System.Linq.Enumerable.Select(value, e => (InputTrigger)e.Duplicate()));
BT-default|ActionBinding.Triggers|wrong default|Resources/ActionBinding.cs|    private Array<InputTrigger> _triggers = new();|    private Array<InputTrigger> _triggers = new() { new PressedTrigger() };
BT-empty|ActionBinding.Triggers|condition changed (omitted when empty)|Resources/ActionBinding.cs|        if (property["name"].AsString() != nameof(OptionId)) return;|        if (property["name"].AsString() == nameof(Triggers) && _triggers.Count == 0) property["usage"] = property["usage"].AsInt64() & ~(long)PropertyUsageFlags.Storage;\n        if (property["name"].AsString() != nameof(OptionId)) return;
BT-widen|ActionBinding.Triggers|condition changed (one element dropped)|Resources/ActionBinding.cs|        if (property["name"].AsString() != nameof(OptionId)) return;|        if (property["name"].AsString() == nameof(Triggers) && _triggers.Count <= 1) property["usage"] = property["usage"].AsInt64() & ~(long)PropertyUsageFlags.Storage;\n        if (property["name"].AsString() != nameof(OptionId)) return;
#
# InputSource.Parts (stored only when not empty)
SP-rename|InputSource.Parts|renamed|Resources/InputSource.cs|    [Export]\n    public Godot.Collections.Array<InputSource> Parts\n|    [Export] public Godot.Collections.Array<InputSource> CompositeParts { get => Parts; set => Parts = value; }\n    public Godot.Collections.Array<InputSource> Parts\n
SP-remove|InputSource.Parts|removed|Resources/InputSource.cs|    [Export]\n    public Godot.Collections.Array<InputSource> Parts\n|    public Godot.Collections.Array<InputSource> Parts\n
SP-discard|InputSource.Parts|contents discarded|Resources/InputSource.cs|set => Edit(ref _parts, value);|set => Edit(ref _parts, new());
SP-reorder|InputSource.Parts|order changed|Resources/InputSource.cs|set => Edit(ref _parts, value);|set => Edit(ref _parts, value == null ? null : new(System.Linq.Enumerable.Reverse(value)));
SP-unshare|InputSource.Parts|shared reference split|Resources/InputSource.cs|set => Edit(ref _parts, value);|set => Edit(ref _parts, value == null ? null : new(System.Linq.Enumerable.Select(value, e => (InputSource)e.Duplicate())));
SP-default|InputSource.Parts|wrong default|Resources/InputSource.cs|                _parts = new();|                _parts = _kind == SourceKind.Composite ? new() { new InputSource() } : new();
SP-always|InputSource.Parts|condition changed (always stored)|Resources/InputSource.cs|        if (name == nameof(Parts) && (_parts?.Count ?? 0) == 0)\n            property["usage"] = property["usage"].AsInt64() & ~(long)PropertyUsageFlags.Storage;\n|
SP-widen|InputSource.Parts|condition changed (one element dropped)|Resources/InputSource.cs|(_parts?.Count ?? 0) == 0|(_parts?.Count ?? 0) <= 1
