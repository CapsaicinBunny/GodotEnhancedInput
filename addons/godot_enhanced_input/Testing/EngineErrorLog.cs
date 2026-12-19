using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Every error Godot reports while it is registered (<see cref="OS.AddLogger"/>): GD.PushError's reports, engine
/// errors, and the exceptions a C# method lets escape into its caller when Godot calls it (GDScript's call, a signal,
/// a virtual), which Godot's .NET interop catches at the boundary and reports as an error. For the plugin's own tests:
/// a Logger has to be a class of a Godot project's assembly for Godot to call its virtuals.
/// </summary>
internal sealed partial class EngineErrorLog : Logger
{
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

    /// <summary>
    /// One reported error: where it was raised, its code and its text, as Godot gives them, and whether it was raised on
    /// Godot's main thread. One raised elsewhere (the .NET finalizer releasing an object nobody disposed, say) is not
    /// the doing of whatever the main thread was calling at the time.
    /// </summary>
    public readonly record struct Entry(string Function, string File, int Line, string Code, string Rationale, int ErrorType,
                                        bool OnMainThread = true)
    {
        /// <summary>The error's text: GD.PushError's message and an escaped exception's text are its code.</summary>
        public string Message => string.IsNullOrEmpty(Rationale) ? Code ?? string.Empty : string.IsNullOrEmpty(Code) ? Rationale : $"{Code}: {Rationale}";

        public override string ToString() => $"{Message} (at {Function} in {File}:{Line}, type {ErrorType}{(OnMainThread ? "" : ", off the main thread")})";
    }

    private readonly List<Entry> _entries = new();

    /// <summary>A copy of the errors reported so far.</summary>
    public List<Entry> Entries
    {
        get { lock (_entries) return new List<Entry>(_entries); }
    }

    /// <summary>Forgets the errors reported so far.</summary>
    [IgnoreMember]
    public void Clear()
    {
        lock (_entries) _entries.Clear();
    }

    public override void _LogError(string function, string file, int line, string code, string rationale, bool editorNotify,
                                   int errorType, Godot.Collections.Array<ScriptBacktrace> scriptBacktraces)
    {
        bool main = OS.GetThreadCallerId() == OS.GetMainThreadId();
        lock (_entries) _entries.Add(new Entry(function, file, line, code, rationale, errorType, main));
    }
}
