using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A user's diagnostics (api-proposal.md §2.3, module "Profiler &amp; debug"): it observes and never steers. Its state as
/// text, the opt-in profiler and hardware monitor, a binding's modifier memory, the tick counters and the raw input
/// as read. A handle under the lifecycle contract of the user's feature objects.
/// </summary>
[GlobalClass]
public sealed partial class InputUserDiagnostics : RefCounted, IUserFeature
{
    private readonly FeatureAccess _a;

    /// <summary>For Godot only: belongs to no user.</summary>
    public InputUserDiagnostics() => _a = new FeatureAccess(this, null, nameof(InputUserDiagnostics));

    internal InputUserDiagnostics(UserState state) => _a = new FeatureAccess(this, state, nameof(InputUserDiagnostics));

    FeatureAccess IUserFeature.Access => _a;

    StringName[] IUserFeature.Signals => Array.Empty<StringName>();

    /// <summary>The user (its tombstone once closed).</summary>
    public InputUser User => _a.User;

    /// <summary>The user's state as text: devices, contexts, a running capture, profile overrides and every action.</summary>
    [UserRead]
    public string DescribeState(bool onlyActive = false) => _a.Reading?.DescribeState(onlyActive) ?? $"{_a.User} (closed)";

    /// <summary>The attached profiler, or null. Profiling is opt-in: none is attached by default. C# only.</summary>
    public InputProfiler Profiler => _a.Reading?.Profiler;

    /// <summary>Whether a profiler is attached and recording.</summary>
    public bool IsProfiling => _a.Reading?.IsProfiling ?? false;

    /// <summary>Attaches a profiler keeping the last <paramref name="capacity"/> ticks and starts it.</summary>
    [UserChange]
    public InputProfiler StartProfiling(int capacity = 600) => _a.Changing().StartProfiling(capacity);

    /// <summary>Stops profiling and returns the profiler with what it kept.</summary>
    [UserChange]
    public InputProfiler StopProfiling() => _a.Changing().StopProfiling();

    /// <summary>The attached hardware monitor, or null. C# only.</summary>
    public InputChannelMonitor HardwareMonitor => _a.Reading?.HardwareMonitor;

    /// <summary>Starts measuring the user's channels (range, drift, noise, rate).</summary>
    [UserChange]
    public InputChannelMonitor StartHardwareMonitor() => _a.Changing().StartHardwareMonitor();

    /// <summary>Stops the hardware monitor and returns it with what it measured.</summary>
    [UserChange]
    public InputChannelMonitor StopHardwareMonitor() => _a.Changing().StopHardwareMonitor();

    /// <summary>
    /// A copy of a modifier's memory for one binding (smoothing histories and the like), or null: changing it changes
    /// nothing (diagnostics observe, never steer). A custom modifier's own <see cref="ModifierMemory.Custom"/> object is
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
    public ulong TickCount => _a.Reading?.TickCount ?? 0;

    /// <summary>The last tick's delta, in seconds.</summary>
    public double LastDelta => _a.Reading?.LastDelta ?? 0;

    /// <summary>The evaluation steps the last tick ran.</summary>
    public int LastTickSteps => _a.Reading?.LastTickSteps ?? 0;

    /// <summary>How many times the user's bindings were compiled.</summary>
    public int PlanCompileCount => _a.Reading?.PlanCompileCount ?? 0;

    /// <summary>How many ticks started from inside a tick were ignored.</summary>
    public int ReentrantTicksIgnored => _a.Reading?.ReentrantTicksIgnored ?? 0;

    /// <summary>The user's input time, in seconds.</summary>
    public double InputTime => _a.Reading?.InputTime ?? 0;

    /// <summary>Whether the scene tree is paused for the user's runtime.</summary>
    public bool IsTreePaused => _a.Reading?.IsTreePaused ?? false;

    // ------------------------------------------------------------------
    //  GDScript: the profiler and monitor are C# objects; the counters and the text are not
    // ------------------------------------------------------------------

    /// <summary>GDScript: the user.</summary>
    [UserRead]
    public InputUser get_user() => User;

    /// <summary>GDScript: the user's state as text.</summary>
    [UserRead]
    public string describe_state(bool only_active) => DescribeState(only_active);

    /// <summary>GDScript: whether profiling runs.</summary>
    [UserRead]
    public bool is_profiling() => IsProfiling;

    /// <summary>GDScript: starts profiling. False, with an error, on a closed user.</summary>
    [UserChange]
    public bool start_profiling(int capacity)
    {
        if (!_a.Open("start_profiling")) return false;
        StartProfiling(capacity);
        return true;
    }

    /// <summary>GDScript: stops profiling and saves what it kept as JSON to <paramref name="path"/> ("" to drop it); Godot's error code.</summary>
    [UserChange]
    public int stop_profiling(string path)
    {
        if (!_a.Open("stop_profiling")) return (int)Error.Unavailable;
        var profiler = StopProfiling();
        if (profiler == null) return (int)Error.DoesNotExist;
        if (string.IsNullOrEmpty(path)) return (int)Error.Ok;
        // Written beside the target, then renamed over it: a crash mid-write never leaves a half-written profile.
        string temporary = path + ".tmp";
        using (var file = FileAccess.Open(temporary, FileAccess.ModeFlags.Write))
        {
            if (file == null) return (int)FileAccess.GetOpenError();
            file.StoreString(profiler.ToJson());
        }
        return (int)DirAccess.RenameAbsolute(temporary, path);
    }

    /// <summary>GDScript: starts the hardware monitor.</summary>
    [UserChange]
    public bool start_hardware_monitor()
    {
        if (!_a.Open("start_hardware_monitor")) return false;
        StartHardwareMonitor();
        return true;
    }

    /// <summary>GDScript: stops the hardware monitor.</summary>
    [UserChange]
    public bool stop_hardware_monitor()
    {
        if (!_a.Open("stop_hardware_monitor")) return false;
        StopHardwareMonitor();
        return true;
    }

    /// <summary>GDScript: how many ticks the user has run.</summary>
    [UserRead]
    public long get_tick_count() => (long)TickCount;

    /// <summary>GDScript: the last tick's delta.</summary>
    [UserRead]
    public double get_last_delta() => LastDelta;

    /// <summary>GDScript: the steps the last tick ran.</summary>
    [UserRead]
    public int get_last_tick_steps() => LastTickSteps;

    /// <summary>GDScript: how many times the bindings were compiled.</summary>
    [UserRead]
    public int get_plan_compile_count() => PlanCompileCount;

    /// <summary>GDScript: how many nested ticks were ignored.</summary>
    [UserRead]
    public int get_reentrant_ticks_ignored() => ReentrantTicksIgnored;

    /// <summary>GDScript: the user's input time.</summary>
    [UserRead]
    public double get_input_time() => InputTime;

    /// <summary>GDScript: whether the tree is paused for the user's runtime.</summary>
    [UserRead]
    public bool is_tree_paused() => IsTreePaused;
}
