using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A user's diagnostics: it observes and never steers. Its state as
/// text, the opt-in profiler and hardware monitor, a binding's modifier memory, the tick counters and the raw input
/// as read. A handle under the lifecycle contract of the user's feature objects.
/// </summary>
[GlobalClass]
public sealed partial class InputUserDiagnostics : RefCounted, IUserFeature
{
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

    private readonly FeatureAccess _a;

    /// <summary>For Godot only: belongs to no user.</summary>
    public InputUserDiagnostics() => _a = new FeatureAccess(this, null, nameof(InputUserDiagnostics));

    internal InputUserDiagnostics(UserState state) => _a = new FeatureAccess(this, state, nameof(InputUserDiagnostics));

    FeatureAccess IUserFeature.Access => _a;

    StringName[] IUserFeature.Signals => Array.Empty<StringName>();

    /// <summary>The user (its tombstone once closed).</summary>
    [IgnoreMember]
    public InputUser User => _a.User;

    /// <summary>The user's state as text: devices, contexts, a running capture, profile overrides and every action.</summary>
    [IgnoreMember]
    [UserRead]
    public string DescribeState(bool onlyActive = false) => _a.Reading?.DescribeState(onlyActive) ?? $"{_a.User} (closed)";

    /// <summary>The attached profiler, or null. Profiling is opt-in: none is attached by default. C# only.</summary>
    public InputProfiler Profiler => _a.Reading?.Profiler;

    /// <summary>Whether a profiler is attached and recording.</summary>
    [IgnoreMember]
    public bool IsProfiling => _a.Reading?.IsProfiling ?? false;

    /// <summary>Attaches a profiler keeping the last <paramref name="capacity"/> ticks and starts it.</summary>
    [UserChange]
    public InputProfiler StartProfiling(int capacity = 600) => _a.Changing().StartProfiling(capacity);

    /// <summary>Stops profiling and returns the profiler with what it kept.</summary>
    [UserChange]
    [ScriptBind("stop_profiling", Via = nameof(ScriptStopProfiling), Refused = "Error.Unavailable")]
    public InputProfiler StopProfiling() => _a.Changing().StopProfiling();

    /// <summary>The attached hardware monitor, or null. C# only.</summary>
    public InputChannelMonitor HardwareMonitor => _a.Reading?.HardwareMonitor;

    /// <summary>Starts measuring the user's channels (range, drift, noise, rate).</summary>
    [UserChange]
    public InputChannelMonitor StartHardwareMonitor() => _a.Changing().StartHardwareMonitor();

    /// <summary>
    /// Stops the hardware monitor and returns it with what it measured (null when none ran). The monitor is C# only:
    /// GDScript's <c>stop_hardware_monitor</c> returns true once the call ran, with or without a monitor.
    /// </summary>
    [UserChange]
    public InputChannelMonitor StopHardwareMonitor() => _a.Changing().StopHardwareMonitor();

    /// <summary>
    /// A copy of a modifier's memory for one binding (smoothing histories and the like), or null: changing it changes
    /// nothing (diagnostics observe, never steer). A custom modifier's own custom state (<see cref="ModifierMemory.GetCustom{T}"/>) is
    /// cloned when it implements <see cref="ICloneable"/>, and otherwise shared: change it and the modifier sees it.
    /// </summary>
    [UserRead]
    public ModifierMemory GetModifierMemory(ActionBinding binding, InputModifier modifier, EnhancedInputAction action = null)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(modifier);
        return _a.Reading?.GetModifierMemory(binding, modifier, action)?.Copy();
    }

    /// <summary>A raw channel's value as the user's runtime holds it now (zero once closed).</summary>
    [UserRead]
    public Vector4 ReadRaw(SourceKey key) => _a.Reading?.Raw.GetCurrent(key) ?? Vector4.Zero;

    /// <summary>How many ticks the user has run.</summary>
    [IgnoreMember]
    public ulong TickCount => _a.Reading?.TickCount ?? 0;

    /// <summary>The last tick's delta, in seconds.</summary>
    [IgnoreMember]
    public double LastDelta => _a.Reading?.LastDelta ?? 0;

    /// <summary>The evaluation steps the last tick ran.</summary>
    [IgnoreMember]
    public int LastTickSteps => _a.Reading?.LastTickSteps ?? 0;

    /// <summary>How many times the user's bindings were compiled.</summary>
    [IgnoreMember]
    public int PlanCompileCount => _a.Reading?.PlanCompileCount ?? 0;

    /// <summary>How many ticks started from inside a tick were ignored.</summary>
    [IgnoreMember]
    public int ReentrantTicksIgnored => _a.Reading?.ReentrantTicksIgnored ?? 0;

    /// <summary>The user's input time, in seconds.</summary>
    [IgnoreMember]
    public double InputTime => _a.Reading?.InputTime ?? 0;

    /// <summary>Whether the scene tree is paused for the user's runtime.</summary>
    [IgnoreMember]
    public bool IsTreePaused => _a.Reading?.IsTreePaused ?? false;

    // GDScript: InputProfiler is a plain C# object, so stop_profiling saves what it kept as JSON to path ("" to drop it)
    // and answers Godot's error code (ERR_DOES_NOT_EXIST when nothing was profiled; ERR_UNAVAILABLE on a closed user).
    [IgnoreMember]
    private Error ScriptStopProfiling(string path, string method)
    {
        var profiler = StopProfiling();
        if (profiler == null) return Error.DoesNotExist;
        if (string.IsNullOrEmpty(path)) return Error.Ok;
        string json;
        try { json = profiler.ToJson(); }
        catch (System.Exception e) when (CustomPayloads.PayloadFailed(e, out var payload))   // a custom payload's own ToJson
        {
            _a.Error(method, $"the trace could not be written: {CustomPayloads.RefusedSave(payload, e)}");
            return Error.InvalidData;
        }
        // What the writer cannot write: a NaN or infinity it kept (ArgumentException), more nesting than a saved file may have.
        catch (System.Exception e) when (FaultRuns.Recoverable(e))
        {
            _a.Error(method, $"the trace could not be written: {e.Message}");
            return Error.InvalidData;
        }
        // Written beside the target, checked, then renamed over it (TextFiles.Write): a failed save leaves the old file.
        // A file there that this version cannot read is kept first (SavedFileBackups).
        return SavedFileBackups.Save(SavedJsonFormats.ProfilerTrace, path, json);
    }
}
