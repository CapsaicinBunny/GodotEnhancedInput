using System.IO;
using System.Text.Json.Nodes;
using Godot;

namespace GodotEnhancedInput.Tests.Diagnostics;

/// <summary>
/// Every save that writes custom payload JSON checks the final text against its size budget before anything is
/// written: <see cref="InputRecording.Save"/>, the user's <c>stop(path)</c>, <c>stop_profiling(path)</c> and the
/// editor's trace save. The order is: write the text, measure it, compare it with the budget, and only then keep an
/// unreadable file's backup or replace the file. Payloads that grew after they were recorded make the real size larger
/// than the recording counted, so this check is what refuses them: <see cref="Error.ParameterRangeError"/>, and the
/// file already at the path, its folder and every other file there stay byte for byte as they were.
/// </summary>
[Collection("Godot")]
public sealed class PayloadSaveBudgetTests
{
    private const string Type = "test.save_budget.growing/v1";
    private const int Entries = 40;
    private const int GrownChars = 1 << 20;   // 40 entries of 1 MiB: over the 32 MiB budget

    // Small while it is recorded or profiled; a mebibyte once grown.
    private sealed class Growing : ICustomInputPayload
    {
        public bool Grown;
        public string TypeId => Type;
        public JsonNode ToJson() => Grown ? new string('g', GrownChars) : "small";
        public Variant ToVariant() => 1;
    }

    private sealed class ReadBack : ICustomInputPayload
    {
        public string TypeId => Type;
        public JsonNode ToJson() => "small";
        public Variant ToVariant() => 1;
    }

    private const ActionValueFlags Held = ActionValueFlags.Present | ActionValueFlags.Valid | ActionValueFlags.Actuated;

    /// <summary>A folder holding the destination, a readable one or an unreadable one, and a neighbour.</summary>
    private sealed class Destination : System.IDisposable
    {
        public readonly string Folder = Path.Combine(Path.GetTempPath(), "gei-save-budget-" + System.Guid.NewGuid().ToString("N"));
        public readonly string Path_;
        private readonly Dictionary<string, byte[]> _before = new();

        public Destination(string existing)
        {
            Directory.CreateDirectory(Folder);
            Path_ = Path.Combine(Folder, "target.json");
            File.WriteAllText(Path_, existing);
            File.WriteAllText(Path.Combine(Folder, "neighbour.txt"), "unrelated");
            foreach (var file in Directory.GetFiles(Folder)) _before[Path.GetFileName(file)] = File.ReadAllBytes(file);
        }

        public void AssertUnchanged()
        {
            var now = Directory.GetFiles(Folder).Select(Path.GetFileName).OrderBy(n => n, System.StringComparer.Ordinal).ToArray();
            Assert.Equal(_before.Keys.OrderBy(n => n, System.StringComparer.Ordinal).ToArray(), now);   // no backup, no temporary file
            foreach (var (name, bytes) in _before) Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(Folder, name)));
            Assert.Empty(Directory.GetDirectories(Folder));
        }

        public void Dispose() => Directory.Delete(Folder, recursive: true);
    }

    // A recording of this format this version reads; and a file it cannot read (which a save would first keep as a backup).
    private const string Readable = "{\"format\":3,\"ticks\":[]}";
    private const string Unreadable = "not a recording";

    public static TheoryData<string> Existing => new() { Readable, Unreadable };

    private static void AssertRefusedForSize(EngineErrorLog log) =>
        Assert.Contains(log.Entries, e => e.ErrorType == 0 && e.Message.Contains("larger than 32 MiB", System.StringComparison.Ordinal));

    // Records the payload live, once a tick, as a backend reading and an injection would be.
    private static (InputRecording Recording, long Bound) RecordLive(Rig rig, EnhancedInputAction held, Growing payload)
    {
        var recording = rig.Player.StartRecording();
        for (int i = 0; i < Entries; i++)
        {
            rig.Player.InjectInput(held, ActionValue.FromCustom(payload, Held));
            rig.Tick();
        }
        long bound = rig.Player.RecordingBytesBound;
        Assert.False(rig.Player.RecordingFull);
        rig.Player.StopRecording();
        return (recording, bound);
    }

    [Theory]
    [MemberData(nameof(Existing))]
    public void ARecordingWhosePayloadsGrewPastTheBudget_IsRefusedBeforeAnythingIsWritten(string existing)
    {
        CustomPayloads.Register(Type, _ => new ReadBack());
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        using var at = new Destination(existing);
        try
        {
            var held = Make.Action("save_budget_held", ActionValueKind.Custom);
            using var rig = new Rig().Add(Make.Context("C", Make.Bind(held, InputSource.ForVirtual("held"))));
            var payload = new Growing();
            var (recording, bound) = RecordLive(rig, held, payload);
            Assert.True(bound < 64 * 1024, $"counted {bound} bytes while the payload was small");

            payload.Grown = true;
            Assert.True(System.Text.Encoding.UTF8.GetByteCount(recording.ToJson()) > SavedJsonFormats.Recording.MaxBytes, "the real size is over the budget");
            log.Clear();
            Assert.Equal(Error.ParameterRangeError, recording.Save(at.Path_));
            AssertRefusedForSize(log);
            at.AssertUnchanged();

            // Still held in memory: saved once its payloads write themselves within the budget again.
            payload.Grown = false;
            Assert.Equal(Error.Ok, recording.Save(at.Path_));
            Assert.Equal(Entries, InputRecording.Load(at.Path_).Ticks.Sum(t => t.Inputs.Count));
        }
        finally
        {
            OS.RemoveLogger(log);
            CustomPayloads.Unregister(Type);
        }
    }

    [Theory]
    [MemberData(nameof(Existing))]
    public void AUsersStopToAPath_WithPayloadsThatGrewPastTheBudget_IsRefusedBeforeAnythingIsWritten(string existing)
    {
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        using var at = new Destination(existing);
        try
        {
            var held = Make.Action("save_budget_user", ActionValueKind.Custom);
            using var rig = new UserRig().Add(Make.Context("C", Make.Bind(held, InputSource.ForVirtual("held"))));
            var payload = new Growing();
            Assert.True(rig.User.Recording.start(""));
            for (int i = 0; i < Entries; i++)
            {
                rig.User.Inject(held, ActionValue.FromCustom(payload, Held));
                rig.Tick();
            }
            Assert.True(rig.User.State.Runtime.RecordingBytesBound < 64 * 1024);
            payload.Grown = true;
            log.Clear();
            Assert.Equal(Error.ParameterRangeError, rig.User.Recording.stop(at.Path_));
            AssertRefusedForSize(log);
            at.AssertUnchanged();
        }
        finally { OS.RemoveLogger(log); }
    }

    [Theory]
    [MemberData(nameof(Existing))]
    public void ATraceWhosePayloadsGrewPastTheBudget_IsRefusedByStopProfiling_BeforeAnythingIsWritten(string existing)
    {
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        using var at = new Destination(existing);
        try
        {
            var held = Make.Action("save_budget_trace", ActionValueKind.Custom);
            using var rig = new UserRig().Add(Make.Context("C", Make.Bind(held, InputSource.ForVirtual("held"))));
            var payload = new Growing();
            rig.User.Diagnostics.StartProfiling().IncludeIdle = true;
            for (int i = 0; i < Entries; i++)
            {
                rig.User.Inject(held, ActionValue.FromCustom(payload, Held));
                rig.Tick();
            }
            payload.Grown = true;
            log.Clear();
            Assert.Equal(Error.ParameterRangeError, rig.User.Diagnostics.stop_profiling(at.Path_));
            AssertRefusedForSize(log);
            at.AssertUnchanged();
        }
        finally { OS.RemoveLogger(log); }
    }

    [Theory]
    [MemberData(nameof(Existing))]
    public void ATraceWhosePayloadsGrewPastTheBudget_IsRefusedByTheEditorsSave_BeforeAnythingIsWritten(string existing)
    {
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        using var at = new Destination(existing);
        var tab = new EnhancedInputDebuggerTab();
        try
        {
            tab.Setup(null, 0);
            var payload = new Growing();
            for (int i = 0; i < Entries; i++)
            {
                var frame = new ProfiledFrame { Tick = (ulong)(i + 1), Delta = Rig.Dt };
                frame.Actions.Add(new ProfiledAction { Action = "save_budget_editor", Kind = ActionValueKind.Custom, Sample = ActionValue.FromCustom(payload, Held) });
                tab.Profiler.AddFrame(frame);
            }
            payload.Grown = true;
            log.Clear();
            var write = typeof(EnhancedInputDebuggerTab).GetMethod("WriteTrace", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.NotNull(write);
            write.Invoke(tab, new object[] { at.Path_ });
            AssertRefusedForSize(log);
            at.AssertUnchanged();
        }
        finally
        {
            OS.RemoveLogger(log);
            tab.Free();
        }
    }
}
