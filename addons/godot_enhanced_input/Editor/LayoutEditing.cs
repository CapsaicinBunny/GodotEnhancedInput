#if TOOLS
using System;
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
                });
            }
            contexts.Add(new Dictionary { ["c"] = context, ["id"] = context.ContextId, ["bindings"] = bindings, ["added"] = new Array<ActionBinding>(context.Added) });
        }
        return new Dictionary
        {
            ["layout"] = layout, ["id"] = layout.Id, ["name"] = layout.DisplayName, ["description"] = layout.Description,
            ["parent"] = layout.Parent, ["contexts"] = contexts,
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
                bindings.Add(o);
            }
            context.Bindings = bindings;
            context.Added = new Array<ActionBinding>(c["added"].AsGodotArray<ActionBinding>());
            overrides.Add(context);
        }
        layout.Overrides = overrides;
        layout.NotifyChanged();
    }
}

/// <summary>Copy on write: what a layout overrides gets copies of its own, so editing them never changes the base.</summary>
internal static class LayoutCopy
{
    /// <summary>
    /// A copy of a modifier or trigger for a layout, with copies of everything inside it (conditions, sequences,
    /// curves), so editing it never changes the original; actions, contexts, configs, textures and scripts are shared.
    /// </summary>
    public static T Of<T>(T resource) where T : Resource => (T)CopyResource(resource, new System.Collections.Generic.Dictionary<Resource, Resource>());

    /// <summary>A copy as <see cref="Of{T}(T)"/>, noting every original and its copy in <paramref name="copies"/>.</summary>
    public static T Of<T>(T resource, System.Collections.Generic.Dictionary<Resource, Resource> copies) where T : Resource
        => (T)CopyResource(resource, copies ?? new System.Collections.Generic.Dictionary<Resource, Resource>());

    private static Resource CopyResource(Resource resource, System.Collections.Generic.Dictionary<Resource, Resource> done)
    {
        if (resource == null || resource is EnhancedInputResource or Texture or Script) return resource;
        if (done.TryGetValue(resource, out var already)) return already;
        var copy = (Resource)resource.Duplicate(false);
        done[resource] = copy;
        foreach (var property in copy.GetPropertyList())
        {
            var usage = (PropertyUsageFlags)property["usage"].AsInt32();
            var name = property["name"].AsStringName();
            if ((usage & PropertyUsageFlags.Storage) == 0 || name == "script") continue;
            var value = copy.Get(name);
            switch (value.VariantType)
            {
                case Variant.Type.Object when value.AsGodotObject() is Resource inner:
                    copy.Set(name, CopyResource(inner, done));
                    break;
                case Variant.Type.Array:
                {
                    // A shallow copy shares its lists: give the copy lists of its own.
                    var list = value.AsGodotArray().Duplicate();
                    for (int i = 0; i < list.Count; i++)
                        if (list[i].AsGodotObject() is Resource item) list[i] = CopyResource(item, done);
                    copy.Set(name, list);
                    break;
                }
                case Variant.Type.Dictionary:
                    copy.Set(name, value.AsGodotDictionary().Duplicate());
                    break;
            }
        }
        return copy;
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
