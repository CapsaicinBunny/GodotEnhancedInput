using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The log of a project's code that the plugin calls outside the evaluation of bindings (a backend's
/// <see cref="InputBackend.Poll"/>, <see cref="InputBackend.HandleEvent"/> or <see cref="InputBackend.DescribeDevice"/>,
/// an output's commands): one line when a call starts failing and one when the same call works again; the same failure
/// coming back after that is logged once more and then no longer, and a different failure is logged as new. Kept per
/// object called and operation, so a call that fails is not taken for recovered because another one works.
/// </summary>
internal sealed class FaultRuns
{
    private sealed class Run
    {
        public Type Failure;
        public bool Failing, Quiet;
    }

    private readonly struct Key : IEquatable<Key>
    {
        public readonly object Target;
        public readonly string Operation;
        public Key(object target, string operation) { Target = target; Operation = operation; }
        public bool Equals(Key other) => ReferenceEquals(Target, other.Target) && ReferenceEquals(Operation, other.Operation);
        public override bool Equals(object obj) => obj is Key other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(RuntimeHelpers.GetHashCode(Target), RuntimeHelpers.GetHashCode(Operation));
    }

    private readonly Dictionary<Key, Run> _runs = new();
    private readonly Func<string> _owner;

    /// <param name="owner">Names who made the calls (a user), at the start of each line; null for the host.</param>
    internal FaultRuns(Func<string> owner = null) => _owner = owner;

    /// <summary>Tests: the lines logged for failures and recoveries, and how many calls are kept.</summary>
    internal int Logged, Recoveries;

    internal int Kept => _runs.Count;

    /// <summary>
    /// Whether a failure is one the caller may go on from: not one the runtime cannot go on after (out of memory, out of
    /// stack). Use it as the exception filter around the call.
    /// </summary>
    internal static bool Recoverable(Exception e) => e is not (OutOfMemoryException or InsufficientExecutionStackException);

    /// <summary>A call failed: logged when it starts a run of failures (see the class).</summary>
    /// <param name="target">The backend or output whose call failed.</param>
    /// <param name="operation">A constant naming the call (it is compared by reference).</param>
    /// <param name="e">What the call threw.</param>
    internal void Failed(object target, string operation, Exception e)
    {
        var key = new Key(target, operation);
        if (!_runs.TryGetValue(key, out var run)) _runs[key] = run = new Run();
        var failure = e.GetType();
        bool same = run.Failure == failure, wasFailing = run.Failing;
        run.Failing = true;
        run.Failure = failure;
        if (same && (wasFailing || run.Quiet)) return;   // the run goes on, or a failure that keeps coming back
        if (same)
        {
            run.Quiet = true;
            GD.PushError($"[GodotEnhancedInput] {Who(target)}: {operation} failed again: {e}\n"
                         + "It failed so before and worked in between: this failure is not logged again, nor its recoveries.");
        }
        else
        {
            run.Quiet = false;
            GD.PushError($"[GodotEnhancedInput] {Who(target)}: {operation} failed: {e}\n"
                         + "Until it works again, it is not logged again.");
        }
        Logged++;
    }

    /// <summary>
    /// A call failed whose target was removed during it (a backend that removed itself and then threw): logged, and not
    /// kept, so it belongs to no run and a later attachment of the same target starts clean.
    /// </summary>
    internal void FailedUnkept(object target, string operation, Exception e)
    {
        GD.PushError($"[GodotEnhancedInput] {Who(target)}: {operation} failed: {e}\n"
                     + "It was removed during the call: this failure is not kept.");
        Logged++;
    }

    /// <summary>A call worked: logged when it ends a run of failures. Costs one check while nothing fails.</summary>
    internal void Succeeded(object target, string operation)
    {
        if (_runs.Count == 0 || !_runs.TryGetValue(new Key(target, operation), out var run) || !run.Failing) return;
        run.Failing = false;
        if (run.Quiet) return;
        GD.Print($"[GodotEnhancedInput] {Who(target)}: {operation} works again.");
        Recoveries++;
    }

    /// <summary>Forgets what is known about an object's calls (a backend removed, an output replaced).</summary>
    internal void Forget(object target)
    {
        if (_runs.Count == 0 || target == null) return;
        List<Key> gone = null;
        foreach (var key in _runs.Keys)
            if (ReferenceEquals(key.Target, target)) (gone ??= new()).Add(key);
        if (gone != null) foreach (var key in gone) _runs.Remove(key);
    }

    private string Who(object target) => _owner == null ? Name(target) : $"{_owner()}: {Name(target)}";

    private static string Name(object target) => target switch
    {
        InputBackend backend => $"backend {backend.Name}",
        null => "(none)",
        _ => target.GetType().Name,
    };
}
