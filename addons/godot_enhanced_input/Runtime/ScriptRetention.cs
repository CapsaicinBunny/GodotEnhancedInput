using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Loader;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Keeps the script resources of the plugin's own reference-counted classes loaded while at least one
/// <see cref="EnhancedInput"/> host is alive: a workaround for an engine defect, godotengine/godot#109711, not a fix of it.
/// </summary>
/// <remarks>
/// <para>
/// The defect: a C# class constructed with <c>new</c> is tied to its <c>CSharpScript</c>, and that script is referenced
/// only by the class's live instances. When the last instance of a <see cref="RefCounted"/> class is released on the .NET
/// finalizer thread, the script's count reaches zero there, and the script leaves Godot's type-to-script table only
/// afterwards. A <c>new</c> of the same class on the main thread in between gets a null script and Godot aborts the
/// process (<c>FATAL: Condition "script.is_null()" is true</c> in <c>tie_user_managed_to_unmanaged</c>). With a reference
/// of its own on each script, the count never reaches zero while a host lives, so that window never opens.
/// </para>
/// <para>
/// Scope: the concrete <see cref="RefCounted"/> (and so <see cref="Resource"/>) script classes of this plugin, found by
/// their <see cref="ScriptPathAttribute"/> under the plugin's folder; editor-only classes are left out. A game's own
/// classes, a game's subclasses of the plugin's classes, and plugin objects made while no host is alive are not covered.
/// </para>
/// <para>
/// Ownership: a count shared by the hosts (<see cref="Shared"/>). A host takes a hold once (when it enters the tree, or when it first creates a
/// user outside the tree) and gives it back once, when it is deleted. The first hold loads the scripts; the last
/// release lets them go, on the thread that deletes the host (the main thread), so that release can never be the
/// finalizer's. A hold is a token object (<see cref="Hold"/>), not a number, so it is never carried over by Godot's
/// reload serialization. The holds are reset when the assembly's load context unloads (an editor rebuild), and a token
/// of an earlier load gives nothing back.
/// </para>
/// </remarks>
internal sealed class ScriptRetention
{
    private const string PluginRoot = "res://addons/godot_enhanced_input/";

    /// <summary>The hosts' shared retention.</summary>
    internal static readonly ScriptRetention Shared = new();

    private static readonly object PathsGate = new();
    private static string[] _paths;
    private static bool _unloadHooked;

    private readonly object _gate = new();
    private int _holds;
    private int _generation = 1;
    private Godot.Collections.Array _scripts;   // our own reference on each script; disposed on release

    /// <summary>One host's hold, given back once.</summary>
    internal sealed class Hold
    {
        internal readonly int Generation;
        internal bool Released;
        internal Hold(int generation) => Generation = generation;
    }

    /// <summary>How many holds are taken (hosts alive that took one).</summary>
    internal int Holds { get { lock (_gate) return _holds; } }

    /// <summary>How many scripts are held now (0 when no hold is taken).</summary>
    internal int HeldCount { get { lock (_gate) return _scripts?.Count ?? 0; } }

    /// <summary>The scripts a hold keeps loaded: one per concrete reference-counted runtime class of the plugin.</summary>
    internal static IReadOnlyList<string> Paths
    {
        get { lock (PathsGate) return _paths ??= FindPaths(); }
    }

    /// <summary>Takes a hold, to be given back to <see cref="Release"/> once.</summary>
    internal Hold Acquire()
    {
        if (this == Shared) HookUnload();
        var paths = Paths;
        lock (_gate)
        {
            if (_holds++ == 0)
            {
                var scripts = new Godot.Collections.Array();
                foreach (var path in paths)
                {
                    // Already loaded when an instance exists: this takes one more reference, it does not reload.
                    var script = ResourceLoader.Load<Script>(path, null, ResourceLoader.CacheMode.Reuse);
                    if (script != null) scripts.Add(script);
                    else GD.PushError($"[GodotEnhancedInput] could not load the plugin script {path} to keep it loaded (godotengine/godot#109711 workaround).");
                }
                _scripts = scripts;
            }
            return new Hold(_generation);
        }
    }

    /// <summary>Gives a hold back (a second time does nothing); the last one lets the scripts go.</summary>
    internal void Release(Hold hold)
    {
        Godot.Collections.Array released;
        lock (_gate)
        {
            if (hold == null || hold.Released) return;
            hold.Released = true;
            if (hold.Generation != _generation || _holds == 0) return;
            if (--_holds > 0) return;
            released = _scripts;
            _scripts = null;
        }
        // Outside the lock: a script whose last reference this was is destroyed right here, on this thread.
        released?.Dispose();
    }

    // Every hold let go at once, and the holds already given out made void: the assembly is unloading.
    private void Reset()
    {
        Godot.Collections.Array released;
        lock (_gate)
        {
            released = _scripts;
            _scripts = null;
            _holds = 0;
            _generation++;
        }
        released?.Dispose();
    }

    // An editor rebuild unloads this assembly with hosts possibly still alive: their holds die with it, and the scripts
    // are let go then, on the unloading thread, not later by a finalizer. The next load starts again from no hold.
    private static void HookUnload()
    {
        lock (PathsGate)
        {
            if (_unloadHooked) return;
            _unloadHooked = true;
        }
        var context = AssemblyLoadContext.GetLoadContext(typeof(ScriptRetention).Assembly);
        if (context == null || !context.IsCollectible) return;
        context.Unloading += _ => Shared.Reset();
    }

    private static string[] FindPaths()
    {
        var paths = new SortedSet<string>(StringComparer.Ordinal);
        Type[] types;
        try { types = typeof(ScriptRetention).Assembly.GetTypes(); }
        catch (ReflectionTypeLoadException e) { types = Array.FindAll(e.Types, t => t != null); }
        foreach (var type in types)
        {
            if (type.IsAbstract || type.IsGenericTypeDefinition || !typeof(RefCounted).IsAssignableFrom(type)) continue;
            if (IsEditorOnly(type)) continue;
            foreach (var attribute in type.GetCustomAttributes<ScriptPathAttribute>(false))
                if (attribute.Path.StartsWith(PluginRoot, StringComparison.Ordinal)) paths.Add(attribute.Path);
        }
        var found = new string[paths.Count];
        paths.CopyTo(found);
        return found;
    }

    // A class built on an editor class (an inspector plugin, say) exists only in the editor: it is not a runtime class.
    private static bool IsEditorOnly(Type type)
    {
        for (var t = type; t != null && t != typeof(GodotObject); t = t.BaseType)
            if (t.Assembly != typeof(GodotObject).Assembly && t.Assembly != type.Assembly) return true;
        return false;
    }
}
