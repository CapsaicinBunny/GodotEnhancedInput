#if TOOLS
using System;
using System.Linq;
using Godot;
using Godot.Collections;

namespace GodotEnhancedInput;

/// <summary>
/// The dock's input menu, opened for a layout override instead of the selected mapping: where the chosen input goes.
/// Plain state for the moment the menu is open (an assembly reload simply closes it).
/// </summary>
internal static class LayoutPick
{
    private static Action<InputSource> _target;

    /// <summary>The menu's title while it chooses for a layout.</summary>
    public static string Title { get; private set; } = string.Empty;

    /// <summary>The path the menu marks as chosen now.</summary>
    public static string CurrentPath { get; private set; }

    /// <summary>Whether the open menu chooses for a layout.</summary>
    public static bool Active => _target != null;

    public static void Begin(string title, InputSource current, Action<InputSource> target)
    {
        _target = target;
        Title = title ?? string.Empty;
        CurrentPath = current == null ? null : InputSourcePath.Format(current);
    }

    /// <summary>Hands the chosen input over (once) and ends.</summary>
    public static void Deliver(InputSource source)
    {
        var target = _target;
        End();
        target?.Invoke(source);
    }

    public static void End()
    {
        _target = null;
        CurrentPath = null;
    }
}

/// <summary>
/// The layouts of a configuration as they are at one moment — the list, and each layout's properties, overrides and
/// added bindings — for undo and redo: restoring a snapshot puts every one of those objects back as it was.
/// </summary>
internal static class LayoutSnapshot
{
    public static Dictionary Capture(EnhancedInputConfig config)
    {
        var each = new Godot.Collections.Array();
        foreach (var layout in config.Layouts)
            if (layout != null) each.Add(Capture(layout));
        return new Dictionary { ["list"] = new Array<InputBindingLayout>(config.Layouts), ["each"] = each };
    }

    public static void Restore(EnhancedInputConfig config, Dictionary snapshot)
    {
        config.Layouts = new Array<InputBindingLayout>(snapshot["list"].AsGodotArray<InputBindingLayout>());
        foreach (var entry in snapshot["each"].AsGodotArray()) Restore(entry.AsGodotDictionary());
    }

    private static Dictionary Capture(InputBindingLayout layout)
    {
        var contexts = new Godot.Collections.Array();
        foreach (var context in layout.Overrides)
        {
            if (context == null) continue;
            var bindings = new Godot.Collections.Array();
            foreach (var o in context.Bindings)
            {
                if (o == null) continue;
                bindings.Add(new Dictionary
                {
                    ["o"] = o, ["id"] = o.BindingId, ["fields"] = (int)o.Fields, ["source"] = o.Source,
                    ["modifiers"] = new Array<InputModifier>(o.Modifiers), ["triggers"] = new Array<InputTrigger>(o.Triggers),
                    ["enabled"] = o.Enabled, ["glyph"] = o.PromptGlyph,
                    ["groups"] = o.Groups ?? System.Array.Empty<string>(), ["controllers"] = (int)o.Controllers, ["rebind"] = o.RebindId,
                });
            }
            contexts.Add(new Dictionary { ["c"] = context, ["id"] = context.ContextId, ["bindings"] = bindings, ["added"] = new Array<ActionBinding>(context.Added) });
        }
        var actions = new Godot.Collections.Array();
        foreach (var a in layout.Actions)
        {
            if (a == null) continue;
            actions.Add(new Dictionary
            {
                ["o"] = a, ["id"] = a.ActionId, ["fields"] = (int)a.Fields, ["accumulation"] = (int)a.Accumulation,
                ["modifiers"] = new Array<InputModifier>(a.Modifiers), ["triggers"] = new Array<InputTrigger>(a.Triggers), ["events"] = new Array<ActionEventEffect>(a.Events),
            });
        }
        return new Dictionary
        {
            ["layout"] = layout, ["id"] = layout.Id, ["name"] = layout.DisplayName, ["description"] = layout.Description,
            ["parent"] = layout.Parent, ["contexts"] = contexts, ["actions"] = actions,
        };
    }

    private static void Restore(Dictionary snapshot)
    {
        var layout = snapshot["layout"].As<InputBindingLayout>();
        if (layout == null) return;
        layout.Id = snapshot["id"].AsString();
        layout.DisplayName = snapshot["name"].AsString();
        layout.Description = snapshot["description"].AsString();
        layout.Parent = snapshot["parent"].As<InputBindingLayout>();
        var overrides = new Array<ContextLayoutOverride>();
        foreach (var entry in snapshot["contexts"].AsGodotArray())
        {
            var c = entry.AsGodotDictionary();
            var context = c["c"].As<ContextLayoutOverride>();
            context.ContextId = c["id"].AsString();
            var bindings = new Array<BindingLayoutOverride>();
            foreach (var b in c["bindings"].AsGodotArray())
            {
                var d = b.AsGodotDictionary();
                var o = d["o"].As<BindingLayoutOverride>();
                o.BindingId = d["id"].AsString();
                o.Fields = (BindingOverrideFields)d["fields"].AsInt32();
                o.Source = d["source"].As<InputSource>();
                o.Modifiers = new Array<InputModifier>(d["modifiers"].AsGodotArray<InputModifier>());
                o.Triggers = new Array<InputTrigger>(d["triggers"].AsGodotArray<InputTrigger>());
                o.Enabled = d["enabled"].AsBool();
                o.PromptGlyph = d["glyph"].As<Texture2D>();
                if (d.ContainsKey("groups")) o.Groups = d["groups"].AsStringArray();
                if (d.ContainsKey("controllers")) o.Controllers = (ControllerFamilies)d["controllers"].AsInt32();
                if (d.ContainsKey("rebind")) o.RebindId = d["rebind"].AsString();
                bindings.Add(o);
            }
            context.Bindings = bindings;
            context.Added = new Array<ActionBinding>(c["added"].AsGodotArray<ActionBinding>());
            overrides.Add(context);
        }
        layout.Overrides = overrides;
        var actions = new Array<ActionLayoutOverride>();
        if (snapshot.ContainsKey("actions"))
            foreach (var entry in snapshot["actions"].AsGodotArray())
            {
                var d = entry.AsGodotDictionary();
                var a = d["o"].As<ActionLayoutOverride>();
                a.ActionId = d["id"].AsString();
                a.Fields = (ActionOverrideFields)d["fields"].AsInt32();
                a.Accumulation = (ValueAccumulation)d["accumulation"].AsInt32();
                a.Modifiers = new Array<InputModifier>(d["modifiers"].AsGodotArray<InputModifier>());
                a.Triggers = new Array<InputTrigger>(d["triggers"].AsGodotArray<InputTrigger>());
                a.Events = new Array<ActionEventEffect>(d["events"].AsGodotArray<ActionEventEffect>());
                actions.Add(a);
            }
        layout.Actions = actions;
        layout.NotifyChanged();
    }
}

/// <summary>Copying what one layout does to a binding into another layout ("Copy to another layout").</summary>
internal static class LayoutTransfer
{
    /// <summary>Whether a layout changes a binding at all (overrides it, its parents do, or it was added by a layout): something to copy.</summary>
    public static bool HasChanges(InputBindingLayout from, EnhancedInputMappingContext context, ActionBinding binding)
        => from != null && binding != null && from.Resolve(context, binding).IsChanged;

    /// <summary>
    /// Makes a binding in <paramref name="to"/> what it is in <paramref name="from"/>: each property <paramref name="from"/>
    /// changes (itself or through its parents) is set in <paramref name="to"/>, with copies of modifiers and triggers.
    /// A binding added by a layout that <paramref name="to"/> does not have becomes a binding of <paramref name="to"/>'s
    /// own (a copy with a new id). Returns the binding <paramref name="to"/> now has, or null when there was nothing to copy.
    /// </summary>
    public static ActionBinding Copy(InputBindingLayout from, InputBindingLayout to, EnhancedInputMappingContext context, ActionBinding binding)
    {
        if (from == null || to == null || from == to || context == null || binding == null) return null;
        var resolved = from.Resolve(context, binding);
        if (!resolved.IsChanged) return null;

        if (resolved.AddedBy != null && to.Resolve(context, binding).AddedBy == null)
        {
            // A binding the other layout doesn't have: a copy of its own, as it is in `from`.
            var copy = LayoutCopy.Of(binding);
            copy.Id = ActionBinding.NewId();
            copy.Source = resolved.Source;
            copy.Modifiers = new Godot.Collections.Array<InputModifier>(resolved.Modifiers.Select(m => LayoutCopy.Of(m)));
            copy.Triggers = new Godot.Collections.Array<InputTrigger>(resolved.Triggers.Select(t => LayoutCopy.Of(t)));
            copy.PromptGlyph = resolved.PromptGlyph;
            copy.Groups = (string[])resolved.Groups.Clone();
            copy.Controllers = resolved.Controllers;
            copy.RebindId = resolved.RebindId;
            to.AddBinding(context, copy);
            if (!resolved.Enabled) to.SetEnabled(context, copy, false);
            return copy;
        }

        var fields = resolved.Overridden | resolved.Inherited;
        if ((fields & BindingOverrideFields.Source) != 0) to.SetSource(context, binding, resolved.Source);
        if ((fields & BindingOverrideFields.Modifiers) != 0) to.SetModifiers(context, binding, resolved.Modifiers.Select(m => LayoutCopy.Of(m)));
        if ((fields & BindingOverrideFields.Triggers) != 0) to.SetTriggers(context, binding, resolved.Triggers.Select(t => LayoutCopy.Of(t)));
        if ((fields & BindingOverrideFields.Enabled) != 0) to.SetEnabled(context, binding, resolved.Enabled);
        if ((fields & BindingOverrideFields.Glyph) != 0) to.SetGlyph(context, binding, resolved.PromptGlyph);
        if ((fields & BindingOverrideFields.Groups) != 0) to.SetGroups(context, binding, (string[])resolved.Groups.Clone());
        if ((fields & BindingOverrideFields.Controllers) != 0) to.SetControllers(context, binding, resolved.Controllers);
        if ((fields & BindingOverrideFields.RebindId) != 0) to.SetRebindId(context, binding, resolved.RebindId);
        return binding;
    }
}

/// <summary>Layout ids from display names ("Bumper Jumper" → "bumper_jumper").</summary>
internal static class LayoutIds
{
    public static string FromName(string name)
    {
        var text = new System.Text.StringBuilder();
        foreach (char c in (name ?? string.Empty).Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c)) text.Append(c);
            else if (text.Length > 0 && text[^1] != '_') text.Append('_');
        }
        return text.ToString().Trim('_');
    }
}
#endif
