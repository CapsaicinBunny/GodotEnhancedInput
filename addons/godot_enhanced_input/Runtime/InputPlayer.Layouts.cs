using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>Alternate binding layouts (<see cref="InputBindingLayout"/>): which one the player uses, and resolving bindings through it.</summary>
public partial class InputPlayer
{
    /// <summary>Emitted when the player switches layouts (the new layout's id; empty for the base bindings).</summary>
    [Signal] public delegate void LayoutChangedEventHandler(string layoutId);

    private InputBindingLayout _layout;
    private long _layoutSignature;

    /// <summary>
    /// The binding layout the player uses, or null for the base bindings (the default layout). Setting it is
    /// <see cref="SetLayout(InputBindingLayout)"/>.
    /// </summary>
    public InputBindingLayout Layout
    {
        get => _layout;
        set => SetLayout(value);
    }

    /// <summary>The id of the layout the player uses (empty: the base bindings).</summary>
    public string LayoutId => _layout?.Id ?? string.Empty;

    /// <summary>
    /// Switches to a layout of the loaded configuration by id or display name (empty or null: the base
    /// bindings). False, and nothing changes, when the configuration has no such layout.
    /// </summary>
    public bool SetLayout(string idOrName)
    {
        if (string.IsNullOrEmpty(idOrName))
        {
            SetLayout((InputBindingLayout)null);
            return true;
        }
        var layout = Configuration?.FindLayout(idOrName);
        if (layout == null) return false;
        SetLayout(layout);
        return true;
    }

    /// <summary>
    /// Switches to a layout (null: the base bindings). The active contexts stay active; their bindings are compiled
    /// again once, before the next tick. A binding whose input, modifiers and triggers are the same in both layouts
    /// keeps its state (a hold under way goes on); one that changed starts afresh, ending as
    /// <see cref="InputEndReason.LayoutChanged"/>. The player's own rebinds still apply on top of the layout.
    /// </summary>
    public void SetLayout(InputBindingLayout layout)
    {
        if (ReferenceEquals(_layout, layout)) return;
        _layout = layout;
        _planDirty = true;
        _planChangeReason = InputEndReason.LayoutChanged;
        EmitSignal(SignalName.BindingsChanged);
        EmitSignal(SignalName.LayoutChanged, LayoutId);
    }

    /// <summary>Goes back to the base bindings (the default layout).</summary>
    public void ResetLayout() => SetLayout((InputBindingLayout)null);

    /// <summary>The layouts the player can switch to: the loaded configuration's.</summary>
    public List<InputBindingLayout> GetLayouts()
    {
        var list = new List<InputBindingLayout>();
        if (Configuration != null)
            foreach (var layout in Configuration.Layouts)
                if (layout != null) list.Add(layout);
        return list;
    }

    /// <summary>
    /// A binding as the player's layout resolves it (what it reads before the player's own rebinds, its modifiers,
    /// triggers, whether it is used, its glyph). <paramref name="context"/> may be null.
    /// </summary>
    public ResolvedBinding ResolveBinding(ActionBinding binding, EnhancedInputMappingContext context = null)
        => InputBindingLayout.Resolve(_layout, context, binding);

    /// <summary>
    /// The bindings a context has for this player in its layout: its own, without those the layout disables, then
    /// those the layout adds.
    /// </summary>
    public List<ActionBinding> GetBindings(EnhancedInputMappingContext context)
    {
        var list = new List<ActionBinding>();
        if (context == null) return list;
        foreach (var binding in context.Bindings)
            if (binding != null && (_layout == null || ResolveBinding(binding, context).Enabled)) list.Add(binding);
        if (_layout != null)
            foreach (var binding in _layout.AddedBindings(context))
                if (ResolveBinding(binding, context).Enabled) list.Add(binding);
        return list;
    }

    /// <summary>The triggers a binding has in the player's layout.</summary>
    public Godot.Collections.Array<InputTrigger> GetEffectiveTriggers(ActionBinding binding)
        => _layout == null || binding == null ? binding?.Triggers : ResolveBinding(binding).Triggers;

    /// <summary>The glyph a binding's prompts show in the player's layout (null: automatic).</summary>
    public Texture2D GetEffectivePromptGlyph(ActionBinding binding)
        => _layout == null || binding == null ? binding?.PromptGlyph : ResolveBinding(binding).PromptGlyph;

    /// <summary>What a binding reads in the player's layout, before the player's own rebinds.</summary>
    private InputSource LayoutSource(ActionBinding binding)
        => _layout == null || binding == null ? binding?.Source : ResolveBinding(binding).Source;

    // Whether the layout (or one it inherits from) changed since the bindings were compiled.
    private bool LayoutIsStale() => _layout != null && _layout.Signature != _layoutSignature;
}
