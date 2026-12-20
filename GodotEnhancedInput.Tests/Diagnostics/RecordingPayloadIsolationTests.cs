using System.IO;
using System.Text.Json.Nodes;
using Godot;

namespace GodotEnhancedInput.Tests.Diagnostics;

/// <summary>
/// A project's custom payload and the diagnostics that write it as JSON: a recording being made (which writes each
/// entry as it is recorded, to count it against its size budget), the profiler, and the debugger's live profiler stream.
/// Whatever the payload does (its TypeId or ToJson throws, always or once; it returns a node it keeps, cached or part of
/// another JSON tree; it changes size or content; it stops writing itself after it was recorded), live input is not
/// interrupted: the same scenario gives the same action values, the same events in the same order, to every user and
/// action, with the diagnostic on as with it off, and no call into the plugin throws.
/// The recording's own outcome is explicit and bounded: an entry it cannot write stops it (owner decision, option B):
/// the incomplete tick is dropped whole, every completed tick is kept, the reason is logged once, and nothing more is
/// recorded. Entries are written again when the recording is saved, so the size counted bounds the save only when every
/// payload writes itself then as it did when recorded; a payload that grew, changed or fails by then is written as it is
/// then, and the save refuses what it cannot write with its documented result. The payload's own node is never changed.
/// </summary>
[Collection("Godot")]
public sealed class RecordingPayloadIsolationTests
{
    public enum Payload { ThrowingTypeId, ThrowingToJson, Unserializable, Intermittent, Growing, Mutating, BecomesUnserializable, Cached, Parented }

    public enum Diagnostic { None, Recording, Profiler, Stream }

    private const int Ticks = 8;

    private abstract class TestPayload : ICustomInputPayload
    {
        public int Calls;   // ToJson calls so far
        public abstract string TypeId { get; }
        public JsonNode ToJson() => Write(++Calls);
        protected abstract JsonNode Write(int call);
        public Variant ToVariant() => 1;
    }

    private sealed class ThrowingTypeId : TestPayload
    {
        public override string TypeId => throw new HostileExtensionException(nameof(TypeId));
        protected override JsonNode Write(int call) => new JsonObject { ["v"] = 1 };
    }

    private sealed class ThrowingToJson : TestPayload
    {
        public override string TypeId => "test.isolation.throwing/v1";
        protected override JsonNode Write(int call) => throw new HostileExtensionException(nameof(ToJson));
    }

    // A node System.Text.Json cannot write (not an exception of the payload's own code).
    private sealed class Unserializable : TestPayload
    {
        public override string TypeId => "test.isolation.unserializable/v1";
        protected override JsonNode Write(int call) => JsonValue.Create(typeof(int));
    }

    // Throws on its seventh write only: in the recording scenario, the glove reading of tick 3 (two writes a tick).
    private sealed class Intermittent : TestPayload
    {
        public const int FailingCall = 7;
        public override string TypeId => "test.isolation.intermittent/v1";
        protected override JsonNode Write(int call) => call == FailingCall ? throw new HostileExtensionException(nameof(ToJson)) : new JsonObject { ["v"] = call };
    }

    // Larger at every write: what the save writes is not what was counted.
    private sealed class Growing : TestPayload
    {
        public override string TypeId => "test.isolation.growing/v1";
        protected override JsonNode Write(int call) => new string('g', 1_000 * call);
    }

    // Changed by the game after it was recorded.
    private sealed class Mutating : TestPayload
    {
        public string Value = "before";
        public override string TypeId => "test.isolation.mutating/v1";
        protected override JsonNode Write(int call) => new JsonObject { ["v"] = Value };
    }

    // Writes itself while it is recorded, and no longer by the time the recording is saved.
    private sealed class BecomesUnserializable : TestPayload
    {
        public bool Fail;
        public override string TypeId => "test.isolation.becomes_unserializable/v1";
        protected override JsonNode Write(int call) => Fail ? throw new HostileExtensionException(nameof(ToJson)) : new JsonObject { ["v"] = 1 };
    }

    // Returns the same node every time (a payload that builds its JSON once).
    private sealed class Cached : TestPayload
    {
        public readonly JsonObject Node = new() { ["v"] = 1 };
        public override string TypeId => "test.isolation.cached/v1";
        protected override JsonNode Write(int call) => Node;
    }

    // Returns a node that belongs to a JSON document of its own.
    private sealed class Parented : TestPayload
    {
        public readonly JsonObject Document = new() { ["record"] = new JsonObject { ["v"] = 1 } };
        public override string TypeId => "test.isolation.parented/v1";
        protected override JsonNode Write(int call) => Document["record"];
    }

    private static TestPayload NewPayload(Payload kind) => kind switch
    {
        Payload.ThrowingTypeId => new ThrowingTypeId(),
        Payload.ThrowingToJson => new ThrowingToJson(),
        Payload.Unserializable => new Unserializable(),
        Payload.Intermittent => new Intermittent(),
        Payload.Growing => new Growing(),
        Payload.Mutating => new Mutating(),
        Payload.BecomesUnserializable => new BecomesUnserializable(),
        Payload.Cached => new Cached(),
        _ => new Parented(),
    };

    // Payloads that never write themselves.
    private static bool NeverWrites(Payload kind) => kind is Payload.ThrowingTypeId or Payload.ThrowingToJson or Payload.Unserializable;

    // Readers for the recordings read back (a stand-in: the tests check entries, not the records' contents).
    private sealed class ReadBack : ICustomInputPayload
    {
        public string TypeId => "test.isolation.read_back/v1";
        public JsonNode ToJson() => null;
        public Variant ToVariant() => 1;
    }

    private static readonly string[] ReadableTypes =
    {
        "test.isolation.intermittent/v1", "test.isolation.growing/v1", "test.isolation.mutating/v1",
        "test.isolation.becomes_unserializable/v1", "test.isolation.cached/v1", "test.isolation.parented/v1",
    };

    private sealed class Readers : System.IDisposable
    {
        public Readers() { foreach (var type in ReadableTypes) CustomPayloads.Register(type, _ => new ReadBack()); }
        public void Dispose() { foreach (var type in ReadableTypes) CustomPayloads.Unregister(type); }
    }

    private sealed class Gloves : InputBackend
    {
        public override string Name => "isolation-gloves";
        public override void Attached() => AddDevice("glove", 0, "Glove", "isolation-glove");
        public void Reading(in ActionValue value) => SetCustom("glove", 0, "bends", value);
    }

    /// <summary>One run of the scenario: what the users saw, what escaped, and the diagnostic left to check.</summary>
    private sealed class Run : System.IDisposable
    {
        public EnhancedInput Host;
        public InputUser A, B;
        public TestPayload Payload;
        public readonly List<string> Transcript = new();
        public readonly List<string> Escaped = new();
        public readonly List<(int Readings, int Injections)> PerTick = new();
        public long BoundBeforeStop;
        public bool FullBeforeStop;
        public string StoppedBy;

        public void Dispose()
        {
            if (GodotObject.IsInstanceValid(Host))
            {
                Host.OnDebuggerMessage("profile_stop", new Godot.Collections.Array());
                Host.Free();
            }
        }
    }

    // Two users read one backend glove; the first also gets a custom value by injection and a digital action, the
    // second a digital action of its own. Only the first user is recorded or profiled (the stream profiles both). With a
    // seed, each tick gives a random number of glove readings and injections (several samples in one tick, some without
    // Present) and random digital values.
    private static Run Scenario(Payload kind, Diagnostic diagnostic, int seed = 0, int ticks = Ticks)
    {
        var run = new Run { Host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual }, Payload = NewPayload(kind) };
        var host = run.Host;
        var backend = new Gloves();
        run.A = host.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyBackendDevice).Shared());
        run.B = host.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyBackendDevice).Shared());
        var grip = Make.Action("isolation_grip", ActionValueKind.Custom);
        var held = Make.Action("isolation_held", ActionValueKind.Custom);
        var jump = Make.Action("isolation_jump");
        run.A.PushContext(Make.Context("A",
            Make.Bind(grip, InputSource.ForDeviceControl("glove", "bends")),
            Make.Bind(held, InputSource.ForVirtual("held")),
            Make.Bind(jump, InputSource.ForVirtual("jump"))));
        run.B.PushContext(Make.Context("B",
            Make.Bind(grip, InputSource.ForDeviceControl("glove", "bends")),
            Make.Bind(jump, InputSource.ForVirtual("jump"))));
        host.AddBackend(backend);

        var payload = run.Payload;
        void Note(string who, ActionEventArgs e)
            => run.Transcript.Add($"{who} event {e.Action.Name} {e.Event} {e.Phase} raw={e.Value.Raw} l1={e.Value.Lane1} flags={e.Value.Flags} same={ReferenceEquals(e.Value.Payload, payload)}");
        run.A.ActionEvent += e => Note("A", e);
        run.B.ActionEvent += e => Note("B", e);

        switch (diagnostic)
        {
            case Diagnostic.Recording: run.A.Recording.Start(); break;
            case Diagnostic.Profiler: run.A.Diagnostics.StartProfiling().IncludeIdle = true; break;
            case Diagnostic.Stream: host.OnDebuggerMessage("profile_start", new Godot.Collections.Array { 60 }); break;
        }

        void Try(string what, System.Action call)
        {
            try { call(); }
            catch (System.Exception e) { run.Escaped.Add($"{what}: {e.GetType().Name}: {e.Message}"); run.Transcript.Add($"{what} threw"); }
        }

        var random = seed == 0 ? null : new System.Random(seed);
        ActionValue Random()
        {
            var flags = ActionValueFlags.Valid | (random.Next(5) > 0 ? ActionValueFlags.Present : ActionValueFlags.None)
                        | (random.Next(2) == 0 ? ActionValueFlags.Actuated : ActionValueFlags.None);
            return ActionValue.FromCustom(payload, flags, new Vector4(random.Next(9) * 0.125f, 0, 0, 0), new Vector4(random.Next(4), 0, 0, 0));
        }
        for (int i = 0; i < ticks; i++)
        {
            if (random != null)
            {
                int readings = random.Next(4), injections = random.Next(3);
                for (int r = 0; r < readings; r++) { var v = Random(); Try($"tick {i} backend {r}", () => backend.Reading(v)); }
                for (int r = 0; r < injections; r++) { var v = Random(); Try($"tick {i} inject {r}", () => run.A.Inject(held, v)); }
                run.PerTick.Add((readings, injections));
                float a = random.Next(2), b = random.Next(2);
                Try($"tick {i} A jump", () => run.A.SetVirtualControl("jump", new Vector4(a, 0, 0, 0)));
                Try($"tick {i} B jump", () => run.B.SetVirtualControl("jump", new Vector4(b, 0, 0, 0)));
            }
            else
            {
                var flags = ActionValueFlags.Present | ActionValueFlags.Valid | (i % 4 < 2 ? ActionValueFlags.Actuated : ActionValueFlags.None);
                var value = ActionValue.FromCustom(payload, flags, new Vector4(i * 0.125f, 0, 0, 0), new Vector4(i, 0, 0, 0));
                Try($"tick {i} backend", () => backend.Reading(value));
                Try($"tick {i} inject", () => run.A.Inject(held, value));
                run.PerTick.Add((1, 1));
                Try($"tick {i} A jump", () => run.A.SetVirtualControl("jump", new Vector4(i % 2, 0, 0, 0)));
                Try($"tick {i} B jump", () => run.B.SetVirtualControl("jump", new Vector4((i + 1) % 2, 0, 0, 0)));
            }
            Try($"tick {i} tick", () => host.Tick(Rig.Dt));
            Try($"tick {i} process", () => host._Process(0.2));   // the debugger stream sends its frames here
            foreach (var (who, user, actions) in new[] { ("A", run.A, new[] { grip, held, jump }), ("B", run.B, new[] { grip, jump }) })
                foreach (var action in actions)
                {
                    var read = user.Read(action);
                    run.Transcript.Add($"tick {i} {who} {action.Name} raw={read.Raw} l1={read.Lane1} flags={read.Flags} same={ReferenceEquals(read.Payload, payload)} triggered={user.IsTriggered(action)}");
                }
        }
        var player = run.A.State.Runtime;
        run.BoundBeforeStop = player.RecordingBytesBound;
        run.FullBeforeStop = player.RecordingFull;
        run.StoppedBy = player.RecordingStoppedBy;
        return run;
    }

    private static void AssertTheNodeIsUntouched(ICustomInputPayload payload)
    {
        switch (payload)
        {
            case Cached cached:
                Assert.Null(cached.Node.Parent);
                Assert.Equal("{\"v\":1}", cached.Node.ToJsonString());
                break;
            case Parented parented:
                var record = Assert.IsType<JsonObject>(parented.Document["record"]);
                Assert.Same(parented.Document, record.Parent);
                Assert.Equal("{\"record\":{\"v\":1}}", parented.Document.ToJsonString());
                break;
        }
    }

    private static string NewFolder()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gei-isolation-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static List<string> Baseline(Payload kind, int seed = 0, int ticks = Ticks)
    {
        using var off = Scenario(kind, Diagnostic.None, seed, ticks);
        Assert.Empty(off.Escaped);   // the control: with no diagnostic, nothing throws
        return off.Transcript.ToList();   // before closing the host cancels what is held
    }

    private static void AssertLiveInputIsUnaffected(Payload kind, Run run)
    {
        Assert.Empty(run.Escaped);
        Assert.Equal(Baseline(kind), run.Transcript);
        // The scenario reaches what it means to: the glove's value reaches both users (the second one after the
        // recorded or profiled one), with its record, and every action has events.
        Assert.Contains(run.Transcript, l => l.StartsWith("tick 0 B isolation_grip", System.StringComparison.Ordinal) && l.Contains("same=True triggered=True", System.StringComparison.Ordinal));
        Assert.Contains(run.Transcript, l => l.StartsWith("tick 0 A isolation_held", System.StringComparison.Ordinal) && l.Contains("same=True triggered=True", System.StringComparison.Ordinal));
        foreach (var name in new[] { "A event isolation_grip", "A event isolation_held", "A event isolation_jump", "B event isolation_grip", "B event isolation_jump" })
            Assert.Contains(run.Transcript, l => l.StartsWith(name, System.StringComparison.Ordinal));
    }

    // The entries a tick of the scenario gives the recording: its glove readings, its injections and A's digital value.
    private static void AssertWholeTick(RecordedTick tick, (int Readings, int Injections) given)
    {
        Assert.Equal(given.Readings, tick.Inputs.Count(e => e.Kind == RecordedInputKind.Custom));
        Assert.Equal(given.Injections, tick.Inputs.Count(e => e.Kind == RecordedInputKind.Inject));
        Assert.Equal(1, tick.Inputs.Count(e => e.Kind == RecordedInputKind.Virtual));
    }

    [Theory]
    [InlineData(Payload.ThrowingTypeId)]
    [InlineData(Payload.ThrowingToJson)]
    [InlineData(Payload.Unserializable)]
    [InlineData(Payload.Intermittent)]
    [InlineData(Payload.Growing)]
    [InlineData(Payload.Mutating)]
    [InlineData(Payload.BecomesUnserializable)]
    [InlineData(Payload.Cached)]
    [InlineData(Payload.Parented)]
    public void WhileRecording_APayloadsJson_DoesNotInterruptLiveInput_AndTheRecordingsOutcomeIsExplicitAndBounded(Payload kind)
    {
        using var readers = new Readers();
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        var dir = NewFolder();
        try
        {
            using var run = Scenario(kind, Diagnostic.Recording);
            var errors = log.Entries.Where(e => e.ErrorType == 0).Select(e => e.Message).ToList();
            AssertLiveInputIsUnaffected(kind, run);

            var recording = run.A.Recording.Stop();
            Assert.NotNull(recording);
            Assert.True(run.BoundBeforeStop <= SavedJsonFormats.Recording.MaxBytes);
            // The ticks completed before the first entry it could not write, each whole; nothing after.
            int kept = NeverWrites(kind) ? 0 : kind == Payload.Intermittent ? (Intermittent.FailingCall - 1) / 2 : Ticks;
            Assert.Equal(kept, recording.Ticks.Count);
            for (int i = 0; i < kept; i++)
            {
                AssertWholeTick(recording.Ticks[i], run.PerTick[i]);
                Assert.All(recording.Ticks[i].Inputs.Where(e => e.Payload != null), e => Assert.Same(run.Payload, e.Payload));
            }
            bool stopped = kept < Ticks;
            Assert.Equal(stopped, run.FullBeforeStop);
            if (stopped)
            {
                // The reason, once, naming the payload's type and its failure.
                string type = run.Payload.GetType().FullName!;
                Assert.NotNull(run.StoppedBy);
                Assert.Contains(type, run.StoppedBy, System.StringComparison.Ordinal);
                Assert.Single(errors, m => m.Contains("recording stopped", System.StringComparison.Ordinal));
                Assert.Contains(type, errors.Single(m => m.Contains("recording stopped", System.StringComparison.Ordinal)), System.StringComparison.Ordinal);
            }
            else
            {
                Assert.Null(run.StoppedBy);
                Assert.Empty(errors);
            }

            string path = Path.Combine(dir, "recording.json");
            switch (kind)
            {
                case Payload.Growing:
                    // Written again at the save, larger: the save holds what the payload writes now, past the count.
                    Assert.Equal(Error.Ok, recording.Save(path));
                    Assert.True(new FileInfo(path).Length > run.BoundBeforeStop, "the payload grew after it was counted");
                    break;
                case Payload.Mutating:
                    ((Mutating)run.Payload).Value = "after";
                    Assert.Equal(Error.Ok, recording.Save(path));
                    Assert.DoesNotContain("before", File.ReadAllText(path), System.StringComparison.Ordinal);
                    Assert.Contains("after", File.ReadAllText(path), System.StringComparison.Ordinal);
                    break;
                case Payload.BecomesUnserializable:
                    ((BecomesUnserializable)run.Payload).Fail = true;
                    Assert.Equal(Error.InvalidData, recording.Save(path));   // the documented result: nothing written
                    Assert.False(File.Exists(path));
                    Assert.Throws<HostileExtensionException>(() => recording.ToJson());   // a direct call keeps its contract
                    ((BecomesUnserializable)run.Payload).Fail = false;
                    Assert.Equal(Error.Ok, recording.Save(path));
                    break;
                default:
                    // Every kept entry wrote itself when it was recorded and does so again (or the recording is empty):
                    // the save is within the count, and reads back whole.
                    Assert.Equal(Error.Ok, recording.Save(path));
                    Assert.True(new FileInfo(path).Length <= run.BoundBeforeStop, "the size counted is an upper bound of what is saved");
                    var loaded = InputRecording.Load(path);
                    Assert.NotNull(loaded);
                    Assert.Equal(kept, loaded.Ticks.Count);
                    Assert.Equal(recording.Ticks.Sum(t => t.Inputs.Count), loaded.Ticks.Sum(t => t.Inputs.Count));
                    break;
            }
            AssertTheNodeIsUntouched(run.Payload);
        }
        finally
        {
            OS.RemoveLogger(log);
            Directory.Delete(dir, recursive: true);
        }
    }

    [Theory]
    [InlineData(Payload.ThrowingTypeId)]
    [InlineData(Payload.ThrowingToJson)]
    [InlineData(Payload.Unserializable)]
    [InlineData(Payload.Intermittent)]
    [InlineData(Payload.Growing)]
    [InlineData(Payload.Mutating)]
    [InlineData(Payload.BecomesUnserializable)]
    [InlineData(Payload.Cached)]
    [InlineData(Payload.Parented)]
    public void WhileProfiling_APayloadsJson_DoesNotInterruptLiveInput_AndTheTracesOutcomeIsExplicit(Payload kind)
    {
        using var readers = new Readers();
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        var dir = NewFolder();
        try
        {
            using var run = Scenario(kind, Diagnostic.Profiler);
            AssertLiveInputIsUnaffected(kind, run);
            var profiler = run.A.Diagnostics.Profiler;
            Assert.Equal(Ticks, profiler.FrameCount);
            Assert.All(profiler.Frames, f => Assert.Contains(f.Actions, a => a.Action == "isolation_held" && ReferenceEquals(a.Sample.Payload, run.Payload)));
            Assert.Equal(0, run.Payload.Calls);   // profiling writes no JSON while it runs

            string path = Path.Combine(dir, "trace.json");
            if (NeverWrites(kind))
            {
                Assert.ThrowsAny<System.Exception>(() => profiler.ToJson());   // a direct call keeps its contract
                Assert.Equal(Error.InvalidData, run.A.Diagnostics.stop_profiling(path));
                Assert.False(File.Exists(path));
            }
            else if (kind == Payload.Intermittent)
            {
                // Its one failure falls on the save (its seventh write): refused with the documented result.
                Assert.Equal(Error.InvalidData, run.A.Diagnostics.stop_profiling(path));
                Assert.False(File.Exists(path));
            }
            else
            {
                Assert.Equal(Error.Ok, run.A.Diagnostics.stop_profiling(path));
                var trace = InputProfiler.FromJson(File.ReadAllText(path));
                Assert.NotNull(trace);
                Assert.Equal(Ticks, trace.FrameCount);
            }
            AssertTheNodeIsUntouched(run.Payload);
        }
        finally
        {
            OS.RemoveLogger(log);
            Directory.Delete(dir, recursive: true);
        }
    }

    [Theory]
    [InlineData(Payload.ThrowingTypeId)]
    [InlineData(Payload.ThrowingToJson)]
    [InlineData(Payload.Unserializable)]
    [InlineData(Payload.Intermittent)]
    [InlineData(Payload.Growing)]
    [InlineData(Payload.Mutating)]
    [InlineData(Payload.BecomesUnserializable)]
    [InlineData(Payload.Cached)]
    [InlineData(Payload.Parented)]
    public void WhileTheDebuggerStreams_APayloadsJson_DoesNotInterruptLiveInputOrTheHostsProcessing(Payload kind)
    {
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        try
        {
            using var run = Scenario(kind, Diagnostic.Stream);
            AssertLiveInputIsUnaffected(kind, run);
            // A frame whose payload cannot write itself is refused and logged once for its run of failures (#158); the
            // intermittent payload's one failure is one such run, and the others write like any record.
            Assert.Equal(NeverWrites(kind) || kind == Payload.Intermittent ? 1 : 0, run.Host.StreamFaults.Logged);
            AssertTheNodeIsUntouched(run.Payload);
        }
        finally { OS.RemoveLogger(log); }
    }

    // Randomized scenarios (several samples a tick, values that come and go): the same transcript with each diagnostic on
    // as with none, nothing thrown; the recording keeps whole ticks only, up to its first entry it could not write.
    [Theory]
    [InlineData(Payload.ThrowingTypeId)]
    [InlineData(Payload.ThrowingToJson)]
    [InlineData(Payload.Unserializable)]
    [InlineData(Payload.Intermittent)]
    [InlineData(Payload.Growing)]
    [InlineData(Payload.Cached)]
    [InlineData(Payload.Parented)]
    public void RandomizedScenarios_GiveTheSameLiveInput_WithEachDiagnosticOnAsWithNone(Payload kind)
    {
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        try
        {
            for (int seed = 1; seed <= 12; seed++)
            {
                var off = Baseline(kind, seed, ticks: 40);
                foreach (var diagnostic in new[] { Diagnostic.Recording, Diagnostic.Profiler, Diagnostic.Stream })
                {
                    using var on = Scenario(kind, diagnostic, seed, ticks: 40);
                    Assert.True(on.Escaped.Count == 0, $"seed {seed}, {diagnostic}: {string.Join("; ", on.Escaped)}");
                    Assert.True(off.SequenceEqual(on.Transcript), $"seed {seed}, {diagnostic}: the transcript differs at line {off.Zip(on.Transcript).TakeWhile(p => p.First == p.Second).Count()}");
                    AssertTheNodeIsUntouched(on.Payload);
                    if (diagnostic != Diagnostic.Recording) continue;
                    var recording = on.A.Recording.Stop();
                    int kept = recording.Ticks.Count;
                    for (int i = 0; i < kept; i++) AssertWholeTick(recording.Ticks[i], on.PerTick[i]);
                    if (NeverWrites(kind))
                    {
                        // Stopped at the first tick with a record in it.
                        int first = on.PerTick.FindIndex(t => t.Readings + t.Injections > 0);
                        Assert.Equal(first < 0 ? 40 : first, kept);
                    }
                    else if (kind != Payload.Intermittent) Assert.Equal(40, kept);
                    Assert.Equal(kept < 40, on.FullBeforeStop);
                    Assert.True(on.BoundBeforeStop <= SavedJsonFormats.Recording.MaxBytes);
                    if (kind is Payload.Cached or Payload.Parented || NeverWrites(kind))
                        Assert.True(System.Text.Encoding.UTF8.GetByteCount(recording.ToJson()) <= on.BoundBeforeStop, $"seed {seed}: the count is an upper bound of the saved size");
                }
            }
        }
        finally { OS.RemoveLogger(log); }
    }

    // A recording entry is measured with the nesting it may have where the saved text puts it: a payload as deep as a
    // saved file allows there is recorded, saved and read back; one level deeper stops the recording (it could not be
    // saved), and the input goes on.
    [Theory]
    [InlineData(58, false)]
    [InlineData(59, true)]
    public void APayloadTooDeepForTheSavedText_StopsTheRecording_OneThatFitsIsSavedAndReadBack(int depth, bool stops)
    {
        using var readers = new Readers();
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        var dir = NewFolder();
        try
        {
            var held = Make.Action("isolation_deep", ActionValueKind.Custom);
            using var rig = new Rig().Add(Make.Context("C", Make.Bind(held, InputSource.ForVirtual("held"))));
            var payload = new Deep(depth);
            var value = ActionValue.FromCustom(payload, ActionValueFlags.Present | ActionValueFlags.Valid | ActionValueFlags.Actuated);
            var recording = rig.Player.StartRecording();
            rig.Tick();   // one tick without the payload
            rig.Player.InjectInput(held, value);
            rig.Tick();
            Assert.True(rig.Player.IsTriggered(held));
            Assert.Equal(stops, rig.Player.RecordingFull);
            rig.Player.StopRecording();
            Assert.Equal(stops ? 1 : 2, recording.Ticks.Count);
            string path = Path.Combine(dir, "deep.json");
            Assert.Equal(Error.Ok, recording.Save(path));
            var loaded = InputRecording.Load(path);
            Assert.NotNull(loaded);
            Assert.Equal(stops ? 0 : 1, loaded.Ticks.Sum(t => t.Inputs.Count));
        }
        finally
        {
            OS.RemoveLogger(log);
            Directory.Delete(dir, recursive: true);
        }
    }

    private sealed class Deep(int depth) : ICustomInputPayload
    {
        public string TypeId => "test.isolation.cached/v1";   // a registered type, read back as a stand-in
        public JsonNode ToJson()
        {
            JsonNode node = new JsonArray();
            for (int i = 1; i < depth; i++) node = new JsonArray(node);
            return node;
        }
        public Variant ToVariant() => 1;
    }

    // Entries keep counting against the budget: a flood fills it, whole ticks only, and the reason is the budget's.
    [Fact]
    public void AFloodOfPayloadEntries_FillsTheBudget_WithWholeTicks()
    {
        var held = Make.Action("isolation_flood", ActionValueKind.Custom);
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(held, InputSource.ForVirtual("held"))));
        var recording = rig.Player.StartRecording(new string('n', (int)SavedJsonFormats.Recording.MaxBytes - 100_000));
        var value = ActionValue.FromCustom(new Cached(), ActionValueFlags.Present | ActionValueFlags.Valid | ActionValueFlags.Actuated);
        int ticks = 0;
        while (!rig.Player.RecordingFull && ticks < 1_000)
        {
            for (int i = 0; i < 50; i++) rig.Player.InjectInput(held, value);
            rig.Tick();
            ticks++;
        }
        Assert.True(rig.Player.RecordingFull);
        Assert.Contains("the most a recording may be", rig.Player.RecordingStoppedBy, System.StringComparison.Ordinal);
        Assert.True(rig.Player.RecordingBytesBound <= SavedJsonFormats.Recording.MaxBytes);
        Assert.InRange(recording.Ticks.Count, 1, ticks - 1);
        Assert.All(recording.Ticks, t => Assert.Equal(50, t.Inputs.Count));
        rig.Player.StopRecording();
        Assert.True(System.Text.Encoding.UTF8.GetByteCount(recording.ToJson()) <= SavedJsonFormats.Recording.MaxBytes);
    }
}
