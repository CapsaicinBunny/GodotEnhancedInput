using System.IO;
using System.Text.Json.Nodes;
using Godot;

namespace GodotEnhancedInput.Tests.Diagnostics;

/// <summary>
/// A project's custom payload and the diagnostics that write it as JSON: a recording being made (which measures each
/// entry against its size budget as it is recorded), the profiler, and the debugger's live profiler stream. A payload
/// whose <see cref="ICustomInputPayload.TypeId"/> or <see cref="ICustomInputPayload.ToJson"/> throws, or whose
/// ToJson returns a node it keeps (cached, or a part of another JSON tree), must not interrupt live input: the same
/// scenario gives the same action values, the same events in the same order, to every user and action, with the
/// diagnostic on as with it off; no call into the plugin throws. The diagnostic's own outcome is explicit and bounded:
/// the recording keeps every entry and whole ticks within its budget, and its save is refused (InvalidData) while a
/// payload cannot write itself, or succeeds and reads back; the payload's own node is never changed.
/// </summary>
[Collection("Godot")]
public sealed class RecordingPayloadIsolationTests
{
    public enum Payload { ThrowingTypeId, ThrowingToJson, Cached, Parented }

    public enum Diagnostic { None, Recording, Profiler, Stream }

    private const int Ticks = 8;

    private sealed class ThrowingTypeId : ICustomInputPayload
    {
        public string TypeId => throw new HostileExtensionException(nameof(TypeId));
        public JsonNode ToJson() => new JsonObject { ["v"] = 1 };
        public Variant ToVariant() => 1;
    }

    private sealed class ThrowingToJson : ICustomInputPayload
    {
        public string TypeId => "test.isolation.throwing/v1";
        public JsonNode ToJson() => throw new HostileExtensionException(nameof(ToJson));
        public Variant ToVariant() => 1;
    }

    // Returns the same node every time (a payload that builds its JSON once).
    private sealed class Cached : ICustomInputPayload
    {
        public const string Type = "test.isolation.cached/v1";
        public readonly JsonObject Node = new() { ["v"] = 1 };
        public string TypeId => Type;
        public JsonNode ToJson() => Node;
        public Variant ToVariant() => 1;
    }

    // Returns a node that belongs to a JSON document of its own.
    private sealed class Parented : ICustomInputPayload
    {
        public const string Type = "test.isolation.parented/v1";
        public readonly JsonObject Document = new() { ["record"] = new JsonObject { ["v"] = 1 } };
        public string TypeId => Type;
        public JsonNode ToJson() => Document["record"];
        public Variant ToVariant() => 1;
    }

    private static ICustomInputPayload NewPayload(Payload kind) => kind switch
    {
        Payload.ThrowingTypeId => new ThrowingTypeId(),
        Payload.ThrowingToJson => new ThrowingToJson(),
        Payload.Cached => new Cached(),
        _ => new Parented(),
    };

    private static bool Throws(Payload kind) => kind is Payload.ThrowingTypeId or Payload.ThrowingToJson;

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
        public ICustomInputPayload Payload;
        public readonly List<string> Transcript = new();
        public readonly List<string> Escaped = new();
        public long BoundBeforeStop;
        public bool FullBeforeStop;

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
    // second a digital action of its own. Only the first user is recorded or profiled (the stream profiles both).
    private static Run Scenario(Payload kind, Diagnostic diagnostic)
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

        for (int i = 0; i < Ticks; i++)
        {
            var flags = ActionValueFlags.Present | ActionValueFlags.Valid | (i % 4 < 2 ? ActionValueFlags.Actuated : ActionValueFlags.None);
            var value = ActionValue.FromCustom(payload, flags, new Vector4(i * 0.125f, 0, 0, 0), new Vector4(i, 0, 0, 0));
            Try($"tick {i} backend", () => backend.Reading(value));
            Try($"tick {i} inject", () => run.A.Inject(held, value));
            Try($"tick {i} A jump", () => run.A.SetVirtualControl("jump", new Vector4(i % 2, 0, 0, 0)));
            Try($"tick {i} B jump", () => run.B.SetVirtualControl("jump", new Vector4((i + 1) % 2, 0, 0, 0)));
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

    private static (List<string> Transcript, List<string> Escaped) Baseline(Payload kind)
    {
        using var off = Scenario(kind, Diagnostic.None);
        return (off.Transcript.ToList(), off.Escaped.ToList());   // before closing the host cancels what is held
    }

    private static void AssertLiveInputIsUnaffected(Payload kind, Run run)
    {
        var (transcript, escaped) = Baseline(kind);
        Assert.Empty(escaped);   // the control: with no diagnostic, nothing throws
        Assert.Empty(run.Escaped);
        Assert.Equal(transcript, run.Transcript);
        // The scenario reaches what it means to: the glove's value reaches both users (the second one after the
        // recorded or profiled one), with its record, and every action has events.
        Assert.Contains(run.Transcript, l => l.StartsWith("tick 0 B isolation_grip", System.StringComparison.Ordinal) && l.Contains("same=True triggered=True", System.StringComparison.Ordinal));
        Assert.Contains(run.Transcript, l => l.StartsWith("tick 0 A isolation_held", System.StringComparison.Ordinal) && l.Contains("same=True triggered=True", System.StringComparison.Ordinal));
        foreach (var name in new[] { "A event isolation_grip", "A event isolation_held", "A event isolation_jump", "B event isolation_grip", "B event isolation_jump" })
            Assert.Contains(run.Transcript, l => l.StartsWith(name, System.StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(Payload.Cached)]
    [InlineData(Payload.Parented)]
    public void WhileRecording_APayloadsJson_DoesNotInterruptLiveInput_AndTheRecordingsOutcomeIsExplicitAndBounded(Payload kind)
    {
        CustomPayloads.Register(Cached.Type, _ => new Cached());
        CustomPayloads.Register(Parented.Type, _ => new Parented());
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
            Assert.False(run.FullBeforeStop, "a few entries do not fill the budget");
            Assert.True(run.BoundBeforeStop <= SavedJsonFormats.Recording.MaxBytes);
            Assert.Equal(Ticks, recording.Ticks.Count);   // every tick, kept whole
            var entries = recording.Ticks.SelectMany(t => t.Inputs).ToList();
            Assert.Equal(Ticks, entries.Count(e => e.Kind == RecordedInputKind.Custom && ReferenceEquals(e.Payload, run.Payload)));
            Assert.Equal(Ticks, entries.Count(e => e.Kind == RecordedInputKind.Inject && ReferenceEquals(e.Payload, run.Payload)));
            Assert.Equal(Ticks, entries.Count(e => e.Kind == RecordedInputKind.Virtual));
            Assert.All(recording.Ticks, t => Assert.Equal(3, t.Inputs.Count));

            string path = Path.Combine(dir, "recording.json");
            if (Throws(kind))
            {
                // Logged once while it fails (16 entries), naming the payload's type; the recording keeps the entries,
                // and its save is refused as it always was for a payload that cannot write itself.
                Assert.Single(errors, m => m.Contains(run.Payload.GetType().FullName!, System.StringComparison.Ordinal) && m.Contains("recording", System.StringComparison.Ordinal));
                log.Clear();
                Assert.Equal(Error.InvalidData, recording.Save(path));
                Assert.False(File.Exists(path));
                Assert.Contains(log.Entries, e => e.Message.Contains(run.Payload.GetType().FullName!, System.StringComparison.Ordinal));
                Assert.Throws<HostileExtensionException>(() => recording.ToJson());   // a direct call keeps its contract
            }
            else
            {
                Assert.Empty(errors);
                Assert.Equal(Error.Ok, recording.Save(path));
                Assert.True(new FileInfo(path).Length <= run.BoundBeforeStop, "the size counted is an upper bound of what is saved");
                var loaded = InputRecording.Load(path);
                Assert.NotNull(loaded);
                Assert.Equal(Ticks, loaded.Ticks.Count);
                Assert.Equal(3 * Ticks, loaded.Ticks.Sum(t => t.Inputs.Count));
                Assert.Equal(2 * Ticks, loaded.Ticks.SelectMany(t => t.Inputs).Count(e => e.Payload?.GetType() == run.Payload.GetType()));
                Assert.Equal(recording.ToJson(), recording.ToJson());   // the direct call works, and again
            }
            AssertTheNodeIsUntouched(run.Payload);
        }
        finally
        {
            OS.RemoveLogger(log);
            CustomPayloads.Unregister(Cached.Type);
            CustomPayloads.Unregister(Parented.Type);
            Directory.Delete(dir, recursive: true);
        }
    }

    [Theory]
    [InlineData(Payload.Cached)]
    [InlineData(Payload.Parented)]
    public void WhileProfiling_APayloadsJson_DoesNotInterruptLiveInput_AndTheTracesOutcomeIsExplicit(Payload kind)
    {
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

            string path = Path.Combine(dir, "trace.json");
            if (Throws(kind))
            {
                Assert.Throws<HostileExtensionException>(() => profiler.ToJson());   // a direct call keeps its contract
                Assert.Equal(Error.InvalidData, run.A.Diagnostics.stop_profiling(path));
                Assert.False(File.Exists(path));
            }
            else
            {
                Assert.Equal(profiler.ToJson(), profiler.ToJson());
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
            // A frame whose payload cannot write itself is refused and logged once for the run (#158); a cached or
            // parented node is written like any other.
            Assert.Equal(Throws(kind) ? 1 : 0, run.Host.StreamFaults.Logged);
            AssertTheNodeIsUntouched(run.Payload);
        }
        finally { OS.RemoveLogger(log); }
    }
}
