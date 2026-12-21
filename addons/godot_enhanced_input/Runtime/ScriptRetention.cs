using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Loader;
using System.Threading;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Keeps the script resources of the plugin's own reference-counted classes loaded for the rest of the session, from the
/// first plugin object made: a workaround for an engine defect, godotengine/godot#109711, not a fix of it.
/// </summary>
/// <remarks>
/// <para>
/// The defect: a C# class constructed with <c>new</c> is tied to its <c>CSharpScript</c>, and that script is referenced
/// only by the class's live instances. When the last instance of a <see cref="RefCounted"/> class is released on the .NET
/// finalizer thread, the script's count reaches zero there, and the script leaves Godot's type-to-script table only
/// afterwards. A <c>new</c> of the same class on the main thread in between gets a null script and Godot aborts the
/// process (<c>FATAL: Condition "script.is_null()" is true</c> in <c>tie_user_managed_to_unmanaged</c>). With a reference
/// of its own on each script, the count never reaches zero, so that window never opens.
/// </para>
/// <para>
/// Scope: the public, concrete <see cref="RefCounted"/> (and so <see cref="Resource"/>) script classes of this plugin,
/// found by their <see cref="ScriptPathAttribute"/> under the plugin's folder. Each has a public constructor, so a game's
/// code can make it with <c>new</c>, and the plugin itself makes many of them. Editor-only classes are left out, and so
/// is the one internal class, which only the plugin's tests make. A game's own classes are not covered: their scripts
/// are the game's.
/// </para>
/// <para>
/// A game's subclasses of the plugin's classes (a custom trigger, modifier, condition or sequence node, say): every
/// plugin class a game can derive from calls <see cref="EnsureOwnScript"/> from its constructor. The first object of
/// each such subclass holds that subclass's own script, once, for the same session; no other game script is looked at
/// or loaded. This runs after Godot's constructor, which is safe: the defect needs an earlier instance of the class to
/// have been released, and the first instance of a class has none. Later instances find the class already seen, in
/// one dictionary read.
/// </para>
/// <para>
/// When: every reference-counted class of the plugin calls <see cref="Ensure"/> from a field initializer of its first
/// plugin class, which runs before Godot's <c>RefCounted</c> constructor, both for <c>new</c> and for an instance Godot
/// makes (a resource loaded from a file). The first call, on whatever thread makes the first plugin object, loads the
/// scripts; every later call is one read. No call waits: one made while another thread is loading returns at once, so a
/// resource load on a worker thread cannot deadlock against it. Nothing earlier is safe. The assembly's module
/// initializer runs while Godot is still registering the assembly's classes: a script loaded there is not bound to its
/// class yet ("Cannot instantiate C# script because the associated class could not be found"). An exported game enters
/// this assembly to set up Godot's interop, so there it can run before that. The <c>EnhancedInput</c> autoload comes
/// too late: another autoload's constructor, or any static initializer, can make plugin objects before it exists.
/// </para>
/// <para>
/// Until when, and who lets go: the session. In a game, Godot itself disposes the held array on the main thread as it
/// shuts down (its tracker of disposables, once the scene tree is gone). In the editor, a C# rebuild unloads this
/// assembly: the scripts are let go then, on the unloading thread, and that load of the assembly never holds them again.
/// </para>
/// </remarks>
internal sealed class ScriptRetention
{
    private const string PluginRoot = "res://addons/godot_enhanced_input/";

    private const int NotHeld = 0, Loading = 1, Held = 2, Closed = 3;

    /// <summary>The session's retention.</summary>
    internal static readonly ScriptRetention Shared = new();

    private static readonly object PathsGate = new();
    private static string[] _paths;

    private int _state;
    private Godot.Collections.Array _scripts;   // our own reference on each script

    // The classes whose own script was looked at (the plugin's own: nothing to hold; a game's subclasses: held), and
    // our own reference on each game subclass's script.
    private readonly ConcurrentDictionary<Type, byte> _seenClasses = new();
    private readonly object _ownGate = new();
    private Godot.Collections.Array _ownScripts;

    /// <summary>For the field initializers of the plugin's classes: makes sure the scripts are held. Always true.</summary>
    internal static bool Ensure()
    {
        var shared = Shared;
        if (Volatile.Read(ref shared._state) == NotHeld) shared.Take();
        return true;
    }

    /// <summary>
    /// For the constructors of the plugin's classes a game can derive from: if <paramref name="instance"/> is of a
    /// game's subclass, makes sure that subclass's own script is held for the session.
    /// </summary>
    internal static void EnsureOwnScript(GodotObject instance)
    {
        var shared = Shared;
        var type = instance.GetType();
        if (!shared._seenClasses.ContainsKey(type)) shared.HoldOwnScript(instance, type);
    }

    /// <summary>Holds the own script of <paramref name="instance"/>, of <paramref name="type"/>, if that class is new.</summary>
    internal void HoldOwnScript(GodotObject instance, Type type)
    {
        // This object already uses its script, so getting it loads nothing. The plugin's own scripts are held already
        // (a class with no script of its own of the game's shows the plugin class's).
        Script script = null;
        if (!IsPluginClass(type))
        {
            // GetScript() returns a new Variant holding the script; release it here, not on the .NET finalizer thread.
            using var held = instance.GetScript();
            script = held.As<Script>();
        }
        if (script != null && script.ResourcePath.StartsWith(PluginRoot, StringComparison.Ordinal)) script = null;
        lock (_ownGate)
        {
            if (!_seenClasses.TryAdd(type, 0) || script == null || IsClosed) return;
            // An explicit Variant, released at once: the array keeps its own reference. An implicit conversion's
            // Variant is left to the .NET finalizer, which can release it after Godot's C# layer has shut down.
            using var entry = Variant.From(script);
            (_ownScripts ??= new Godot.Collections.Array()).Add(entry);
        }
    }

    /// <summary>Whether objects of <paramref name="type"/> were seen (their own script held, if it is a game's).</summary>
    internal bool HasSeen(Type type) => _seenClasses.ContainsKey(type);

    /// <summary>How many game subclasses' scripts are held now.</summary>
    internal int OwnScriptCount
    {
        get { lock (_ownGate) return _ownScripts?.Count ?? 0; }
    }

    /// <summary>Whether the scripts are held now.</summary>
    internal bool IsHeld => Volatile.Read(ref _state) == Held;

    /// <summary>Whether the scripts were let go for good (the assembly is unloading).</summary>
    internal bool IsClosed => Volatile.Read(ref _state) == Closed;

    /// <summary>How many scripts are held now.</summary>
    internal int HeldCount => IsHeld ? Volatile.Read(ref _scripts)?.Count ?? 0 : 0;

    /// <summary>The scripts held: one per public, concrete, reference-counted runtime class of the plugin.</summary>
    internal static IReadOnlyList<string> Paths
    {
        get { lock (PathsGate) return _paths ??= FindPaths(); }
    }

    /// <summary>Loads and holds the scripts, unless they are held, being loaded by another call, or let go for good.</summary>
    internal void Take()
    {
        if (Interlocked.CompareExchange(ref _state, Loading, NotHeld) != NotHeld) return;
        var scripts = new Godot.Collections.Array();
        try
        {
            if (this == Shared) HookUnload();
            foreach (var path in Paths)
            {
                // Already loaded when an instance exists: this takes one more reference, it does not reload. A plugin
                // object this load makes calls Ensure again: the state is Loading, so it returns at once.
                var script = ResourceLoader.Load<Script>(path, null, ResourceLoader.CacheMode.Reuse);
                if (script != null)
                {
                    using var entry = Variant.From(script);   // released at once; the array keeps its own reference
                    scripts.Add(entry);
                }
                else GD.PushError($"[GodotEnhancedInput] could not load the plugin script {path} to keep it loaded (godotengine/godot#109711 workaround).");
            }
        }
        finally
        {
            // Held from now on (what loaded, if a load threw: no retry on every later construction), unless the assembly
            // began unloading meanwhile: then they go now.
            Volatile.Write(ref _scripts, scripts);
            if (Interlocked.CompareExchange(ref _state, Held, Loading) != Loading)
                Interlocked.Exchange(ref _scripts, null)?.Dispose();
        }
    }

    /// <summary>Lets the scripts go for good: nothing holds them again on this load of the assembly.</summary>
    internal void Close()
    {
        // While another call is loading, that call lets them go when it finishes.
        if (Interlocked.Exchange(ref _state, Closed) != Loading)
            Interlocked.Exchange(ref _scripts, null)?.Dispose();
        lock (_ownGate)
        {
            _ownScripts?.Dispose();
            _ownScripts = null;
        }
    }

    // An editor rebuild unloads this assembly: the scripts are let go then, on the unloading thread, not later by a
    // finalizer, and the old assembly never holds them again. The next load of the assembly starts from nothing.
    private static void HookUnload()
    {
        var context = AssemblyLoadContext.GetLoadContext(typeof(ScriptRetention).Assembly);
        if (context == null || !context.IsCollectible) return;
        context.Unloading += _ => Shared.Close();
    }

    private static bool IsPluginClass(Type type)
    {
        foreach (var attribute in type.GetCustomAttributes<ScriptPathAttribute>(false))
            if (attribute.Path.StartsWith(PluginRoot, StringComparison.Ordinal)) return true;
        return false;
    }

    private static string[] FindPaths()
    {
        var paths = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var type in RetainedTypes())
            foreach (var attribute in type.GetCustomAttributes<ScriptPathAttribute>(false))
                if (attribute.Path.StartsWith(PluginRoot, StringComparison.Ordinal)) paths.Add(attribute.Path);
        var found = new string[paths.Count];
        paths.CopyTo(found);
        return found;
    }

    /// <summary>The plugin's public, concrete, non-generic, reference-counted runtime classes.</summary>
    internal static IEnumerable<Type> RetainedTypes()
    {
        Type[] types;
        try { types = typeof(ScriptRetention).Assembly.GetTypes(); }
        catch (ReflectionTypeLoadException e) { types = Array.FindAll(e.Types, t => t != null); }
        foreach (var type in types)
        {
            if (type.IsAbstract || type.IsGenericTypeDefinition || !typeof(RefCounted).IsAssignableFrom(type)) continue;
            // A game reaches only the public classes. The one internal class (the tests' error logger) is never made in
            // a game: the plugin itself does not make it.
            if (!type.IsVisible || IsEditorOnly(type)) continue;
            yield return type;
        }
    }

    // A class built on an editor class (an inspector plugin, say) exists only in the editor: it is not a runtime class.
    private static bool IsEditorOnly(Type type)
    {
        for (var t = type; t != null && t != typeof(GodotObject); t = t.BaseType)
            if (t.Assembly != typeof(GodotObject).Assembly && t.Assembly != type.Assembly) return true;
        return false;
    }
}
