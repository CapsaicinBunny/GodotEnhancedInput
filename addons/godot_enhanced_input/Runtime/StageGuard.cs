using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Runs a project's own stage code (a custom modifier, trigger, condition or sequence node, and a
/// <see cref="PredicateCondition"/>'s function) inside an evaluation, so that an exception it throws, or a result it may
/// not give, refuses that evaluation instead of leaving the tick. A refusal is the one the nesting limits already make
/// (<see cref="ReentryGuard.DepthRefusals"/>): the binding or action whose stages ran gives nothing, its stage memories
/// start over, and an action it held ends canceled, never released.
/// <para>
/// Only the call into the project's code is guarded, so an exception is put down to the code that threw it: the plugin's
/// own stages are called unguarded, and an exception out of one of them (a defect of the plugin) reaches the caller as it
/// always did, even when it was called from inside a project's stage (it is marked on its way out, see
/// <see cref="MarkInternal"/>). Outside an evaluation (a tool or a test calling a stage itself) nothing is guarded, and
/// failures that leave nothing to recover from (out of memory, the stack exhausted) are never refusals.
/// </para>
/// </summary>
internal static class StageGuard
{
    // How many calls into a project's code are under way on this thread (one inside another: a custom modifier running
    // another's chain). While one is, an exception out of the plugin's own code is marked as the plugin's.
    [ThreadStatic] private static int _external;

    // The first stage failure since it was last taken: what the binding's log line names.
    [ThreadStatic] private static StageFault _fault;

    /// <summary>Key in <see cref="Exception.Data"/> marking an exception that came out of the plugin's own code.</summary>
    internal const string InternalMark = "GodotEnhancedInput.Internal";

    /// <summary>
    /// Test-only: when set, a project's stage that throws is not refused but its exception reaches the caller (so a test
    /// can see where it came from). Never set by the plugin itself.
    /// </summary>
    [field: ThreadStatic] internal static bool RethrowForTests { get; set; }

    /// <summary>
    /// Whose code a stage's type is, kept on the stage once asked (null until then). A class, not a number, so Godot does
    /// not register the field as a property scripts could set.
    /// </summary>
    internal sealed class Origin
    {
        internal static readonly Origin Plugin = new(), Project = new();

        private Origin() { }
    }

    /// <summary>Whether code of a stage type is the project's: classified once per instance (see <see cref="BuiltInTypes"/>).</summary>
    internal static bool IsProjects(object stage, ref Origin origin)
    {
        origin ??= BuiltInTypes.Contains(stage.GetType()) ? Origin.Plugin : Origin.Project;
        return ReferenceEquals(origin, Origin.Project);
    }

    /// <summary>Whether a call into a stage should run guarded or skipped: only inside an evaluation.</summary>
    internal static bool Evaluating => ReentryGuard.InWork;

    /// <summary>Whether the evaluation under way was refused already: its later stages are not run.</summary>
    internal static bool Refused => ReentryGuard.RefusedInWork;

    /// <summary>
    /// A failure a refusal can stand for: not one the runtime itself cannot go on from, and not one marked as the
    /// plugin's (see <see cref="MarkInternal"/>). Use it as the exception filter of the guard.
    /// </summary>
    internal static bool Refusable(Exception e)
        => !RethrowForTests && e is not (OutOfMemoryException or InsufficientExecutionStackException or StackOverflowException)
           && !(e.Data is { IsReadOnly: false } data && data.Contains(InternalMark));

    /// <summary>
    /// Exception filter for the plugin's own code that a project's code can call into (a built-in stage it runs, an action
    /// it reads): while a call into a project's code is under way, marks the exception as the plugin's, so the guard
    /// around that call lets it through. Never catches (returns false).
    /// </summary>
    internal static bool MarkInternal(Exception e)
    {
        if (_external > 0 && e.Data is { IsReadOnly: false } data && !data.Contains(InternalMark)) data[InternalMark] = true;
        return false;
    }

    /// <summary>Whether a call into a project's code is under way on this thread.</summary>
    internal static bool InProjectCode => _external > 0;

    internal static void Enter() => _external++;

    internal static void Leave() => _external--;

    /// <summary>
    /// Refuses the evaluation under way for a project's stage: <paramref name="e"/> it threw (caught where
    /// <see cref="Refusable"/> said so), or a result it may not give (<paramref name="invalid"/>).
    /// </summary>
    internal static void Refuse(object stage, string member, Exception e, string invalid = null)
    {
        _fault ??= new StageFault(stage?.GetType(), member, e, invalid);
        ReentryGuard.RefuseStage();
    }

    /// <summary>Refuses the evaluation for a result a stage may not give (a non-finite number, an undefined phase).</summary>
    internal static void RefuseResult(object stage, string member, string invalid) => Refuse(stage, member, null, invalid);

    /// <summary>The first stage failure since the last call, then forgets it (null when the refusal was for depth).</summary>
    internal static StageFault TakeFault()
    {
        var fault = _fault;
        _fault = null;
        return fault;
    }

    // How many scopes outside an evaluation guard project code on this thread (a plan compiling a binding, the validator
    // checking one), and the first failure inside the innermost one.
    [ThreadStatic] private static int _scopes;
    [ThreadStatic] private static StageFault _scopeFault;

    /// <summary>Whether a read of a project's stage member is guarded here: inside an evaluation or a scope.</summary>
    internal static bool Scoped => _scopes > 0 || ReentryGuard.InWork;

    /// <summary>
    /// Opens a scope in which a project's stage member that throws is put down to the stage and noted (see
    /// <see cref="EndScope"/>) instead of leaving: a plan compiling one binding, the validator checking one. Returns
    /// the enclosing scope's failure, to hand back to <see cref="EndScope"/>.
    /// </summary>
    internal static StageFault BeginScope()
    {
        _scopes++;
        var outer = _scopeFault;
        _scopeFault = null;
        return outer;
    }

    /// <summary>Closes the scope <see cref="BeginScope"/> opened: the first failure in it, or null.</summary>
    internal static StageFault EndScope(StageFault outer)
    {
        _scopes--;
        var fault = _scopeFault;
        _scopeFault = outer;
        return fault;
    }

    // A project's member failed where it was guarded: inside a scope it is noted for the scope; inside an evaluation it
    // refuses the evaluation.
    private static void Failed(object stage, string member, Exception e)
    {
        if (_scopes > 0) _scopeFault ??= new StageFault(stage?.GetType(), member, e, null);
        else Refuse(stage, member, e);
    }

    /// <summary>
    /// Reads an overridable member of a stage (a property such as ReadsOtherActions, a question such as
    /// SupportsValueKind): the plugin's own stages unguarded, a project's guarded where <see cref="Scoped"/>, giving
    /// <paramref name="fallback"/> when it throws (the evaluation or scope it is read in is refused, so the fallback is
    /// never acted on as the stage's answer). Outside an evaluation or a scope it is read as it always was.
    /// </summary>
    internal static T Read<T>(object stage, ref Origin origin, string member, Func<object, T> read, T fallback)
    {
        if (!IsProjects(stage, ref origin))
        {
            if (!InProjectCode) return read(stage);
            try { return read(stage); }
            catch (Exception e) when (MarkInternal(e)) { throw; }
        }
        if (!Scoped) return read(stage);
        Enter();
        try { return read(stage); }
        catch (Exception e) when (Refusable(e))
        {
            Failed(stage, member, e);
            return fallback;
        }
        finally { Leave(); }
    }

    /// <summary><see cref="Read{T}"/> for a member that takes an argument.</summary>
    internal static T Read<TArg, T>(object stage, ref Origin origin, string member, TArg arg, Func<object, TArg, T> read, T fallback)
    {
        if (!IsProjects(stage, ref origin))
        {
            if (!InProjectCode) return read(stage, arg);
            try { return read(stage, arg); }
            catch (Exception e) when (MarkInternal(e)) { throw; }
        }
        if (!Scoped) return read(stage, arg);
        Enter();
        try { return read(stage, arg); }
        catch (Exception e) when (Refusable(e))
        {
            Failed(stage, member, e);
            return fallback;
        }
        finally { Leave(); }
    }

    /// <summary>
    /// A stage member that adds to a list (CollectActions, CollectConditions), guarded as <see cref="Read{T}"/>: when a
    /// project's throws, what it added is taken out again, so the list is left as it was.
    /// </summary>
    internal static void Collect<TItem>(object stage, ref Origin origin, string member, System.Collections.Generic.List<TItem> into,
        Action<object, System.Collections.Generic.List<TItem>> collect)
    {
        if (!IsProjects(stage, ref origin) || !Scoped)
        {
            if (!InProjectCode || !ReferenceEquals(origin, Origin.Plugin)) collect(stage, into);
            else
            {
                try { collect(stage, into); }
                catch (Exception e) when (MarkInternal(e)) { throw; }
            }
            return;
        }
        int count = into.Count;
        Enter();
        try { collect(stage, into); }
        catch (Exception e) when (Refusable(e))
        {
            Failed(stage, member, e);
            if (into.Count > count) into.RemoveRange(count, into.Count - count);
        }
        finally { Leave(); }
    }

    // Stage types whose description failed, each told once (bounded by the types there are).
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, bool> DescribeFailed = new();

    /// <summary>
    /// A stage's description for text (a validator message, a prompt): a project's that throws gives its type's name
    /// instead, noted in a scope (the validator reports it) and otherwise logged once for the type.
    /// </summary>
    internal static string Describe(object stage, ref Origin origin, Func<object, string> describe)
    {
        if (!IsProjects(stage, ref origin))
        {
            if (!InProjectCode) return describe(stage);
            try { return describe(stage); }
            catch (Exception e) when (MarkInternal(e)) { throw; }
        }
        Enter();
        try { return describe(stage) ?? stage.GetType().Name; }
        catch (Exception e) when (Refusable(e))
        {
            if (Scoped) Failed(stage, "Describe", e);
            else if (DescribeFailed.TryAdd(stage.GetType(), true))
                GD.PushError($"[GodotEnhancedInput] {stage.GetType().Name}.Describe threw {e.GetType().Name}: {e.Message}. Its type's name is shown instead.\n{e}");
            return stage.GetType().Name;
        }
        finally { Leave(); }
    }

    /// <summary>Whether every component is a finite number.</summary>
    internal static bool IsFinite(Vector4 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z) && float.IsFinite(v.W);

    /// <summary>What was wrong with a non-finite value, for the log.</summary>
    internal static string NotFinite(Vector4 v) => $"gave {v}, which is not a finite number in every component";
}

/// <summary>What a refused stage did: its type, the member that failed, and the exception or the invalid result.</summary>
internal sealed record StageFault(Type StageType, string Member, Exception Exception, string Invalid)
{
    /// <summary>The stage and member ("MyModifier.Apply").</summary>
    public string Where => $"{StageType?.Name ?? "(stage)"}.{Member}";

    /// <summary>What went wrong, in words.</summary>
    public string What => Exception != null ? $"threw {Exception.GetType().Name}: {Exception.Message}" : Invalid;

    /// <summary>The same failure again (same stage type, member and kind of failure): its log is not repeated.</summary>
    public bool SameAs(StageFault other)
        => other != null && other.StageType == StageType && other.Member == Member
           && (other.Exception?.GetType() == Exception?.GetType()) && (other.Exception == null) == (Exception == null);
}
