using System.Reflection;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// <see cref="ScriptCollectionRelease"/> when a release reenters it (#169 review): disposing the waiting wrapper can free
/// the last reference to its collection, and an object freed with it can, in its teardown, make another script call that
/// returns a collection. That nested wrapper is registered while the outer registration is still running. Each wrapper
/// must be disposed exactly once, on the engine thread, and only after its own call has returned (Godot has marshalled
/// it): none left to the finalizer, none disposed early.
/// </summary>
[Collection("Godot")]
public sealed class ScriptCollectionReentrancyTests(EngineFixture fixture)
{
    // Freed with the collection that holds it last: its teardown reads the user's contexts through the script form,
    // and records what it received.
    private const string TeardownSource = """
        extends RefCounted
        var user
        var record: Array
        func _notification(what):
            if what == NOTIFICATION_PREDELETE and user != null:
                var contexts = user.get_contexts()
                record.append(contexts.size())
        """;

    /// <summary>
    /// A wrapper released by the next registration frees an object whose teardown calls a collection form: the nested
    /// form's wrapper is released on the engine thread too, after its call returned, not left to the finalizer.
    /// </summary>
    [Fact]
    public void ATeardownThatCallsACollectionForm_DuringARelease_HasItsWrapperReleasedToo()
    {
        using var w = ScriptCollectionReleaseTests.Pressed();
        var watched = ScriptCollectionReleaseTests.Watched(w);
        int contexts = w.User.Contexts.Count;
        Assert.True(contexts > 0);
        var script = new GDScript { SourceCode = TeardownSource };
        Assert.Equal(Error.Ok, script.Reload());
        using var record = new Godot.Collections.Array();
        fixture.Frame(0);
        LifecycleBoundsTests.Collect();
        var baseline = ScriptCollectionReleaseTests.Refs(watched);

        int[] inside = null;
        ScriptCollectionReleaseTests.NoGC(() =>
        {
            // The collection whose wrapper waits holds the object's last reference.
            var holder = new Godot.Collections.Array();
            var teardown = new RefCounted();
            teardown.SetScript(script);
            // Each Variant made for a call is disposed here, so none of their references is left to the finalizer.
            using (Variant user = w.User) teardown.Set("user", user);
            using (Variant kept = record) teardown.Set("record", kept);
            using (Variant held = teardown) holder.Add(held);
            teardown.Dispose();
            ScriptCollectionRelease.AfterMarshalling(holder);
            Assert.True(ScriptCollectionRelease.Waiting);
            Assert.Equal(0, record.Count);

            // The next registration releases it: the teardown runs inside that release and registers its own wrapper.
            ScriptCollectionRelease.AfterMarshalling(new Godot.Collections.Array());
            Assert.Single(record);
            using (var received = record[0])
                Assert.Equal(contexts, received.AsInt32());   // its call answered whole: nothing released before Godot had it
            fixture.Frame(0);
            Assert.False(ScriptCollectionRelease.Waiting);
            inside = ScriptCollectionReleaseTests.Refs(watched);
        });
        LifecycleBoundsTests.Collect();
        var after = ScriptCollectionReleaseTests.Refs(watched);
        Assert.True(inside.SequenceEqual(after), string.Join("\n", watched.Select((o, i) => (o, i)).Where(x => inside[x.i] != after[x.i])
            .Select(x => $"{ScriptCollectionReleaseTests.Describe(x.o)}: {inside[x.i]} after the frame, {after[x.i]} once the finalizers ran (a wrapper was left to the finalizer)")));
        Assert.Equal(baseline, after);
    }

    // The registration ScriptCollectionRelease's public forms make, with wrappers that count their disposals.
    private static readonly MethodInfo Wait = typeof(ScriptCollectionRelease).GetMethod("Wait", BindingFlags.NonPublic | BindingFlags.Static)
        ?? throw new InvalidOperationException("ScriptCollectionRelease.Wait not found");

    private static void Register(IDisposable wrapper) => Wait.Invoke(null, [wrapper]);

    private sealed class Counted(string name, List<string> events) : IDisposable
    {
        public int Disposals;
        public bool Returned = true;   // false while its own registration call runs
        public Action OnDispose;

        public void Dispose()
        {
            Disposals++;
            events.Add($"{name} disposed{(Returned ? "" : " before its call returned")}");
            OnDispose?.Invoke();
        }
    }

    /// <summary>
    /// Registrations nested in releases, from the next registration and from the end-of-frame release, two deep: each
    /// wrapper is disposed exactly once, only after its own registration returned, and the last waits for the frame.
    /// </summary>
    [Fact]
    public void NestedRegistrations_DuringReleases_AreEachDisposedOnce_AfterTheirCallReturned()
    {
        fixture.Frame(0);
        Assert.False(ScriptCollectionRelease.Waiting);
        var events = new List<string>();
        var first = new Counted("first", events);
        var nested = new Counted("nested", events);
        var deeper = new Counted("deeper", events);
        var next = new Counted("next", events);
        var atFrame = new Counted("at-frame", events);
        void Nest(Counted inner)
        {
            inner.Returned = false;
            Register(inner);
            inner.Returned = true;
        }
        first.OnDispose = () => Nest(nested);
        nested.OnDispose = () => Nest(deeper);

        Register(first);
        Register(next);   // releases first, whose release registers nested, whose release registers deeper
        Assert.Equal(1, first.Disposals);
        Assert.Equal(1, nested.Disposals);
        Assert.Equal(1, deeper.Disposals);
        Assert.Equal(0, next.Disposals);   // its call has not returned: it waits
        Assert.True(ScriptCollectionRelease.Waiting);

        // At the end of the frame: a release that registers another.
        next.OnDispose = () => Nest(atFrame);
        fixture.Frame(0);
        fixture.Frame(0);
        Assert.Equal(1, next.Disposals);
        Assert.Equal(1, atFrame.Disposals);
        Assert.False(ScriptCollectionRelease.Waiting);
        Assert.DoesNotContain(events, e => e.Contains("before", StringComparison.Ordinal));
        Assert.Equal(["first disposed", "nested disposed", "deeper disposed", "next disposed", "at-frame disposed"], events);
    }
}
