using System.IO;
using System.Text.Json.Nodes;
using Godot;

namespace GodotEnhancedInput.Tests.Diagnostics;

/// <summary>
/// A custom payload whose JSON node System.Text.Json cannot write (a value it does not support, a property that throws,
/// more nesting than a saved file may have, a NaN) fails a save with the save's documented failure result
/// (<see cref="Error.InvalidData"/>), and the debugger's live stream drops it, instead of an exception escaping the save
/// or the host's processing. A direct C# call of <see cref="InputRecording.ToJson"/> or <see cref="InputProfiler.ToJson"/>
/// keeps its contract: the exception reaches it. A payload that writes itself is written to the same bytes as before.
/// </summary>
[Collection("Godot")]
public sealed class PayloadSerializationGapTests
{
    public sealed class ThrowingGetter
    {
        public int Value => throw new HostileExtensionException(nameof(Value));
    }

    private sealed class Node : ICustomInputPayload
    {
        public System.Func<JsonNode> Make;
        public string TypeId => "test.serialization_gap/v1";
        public JsonNode ToJson() => Make();
        public Variant ToVariant() => 1;
    }

    private static JsonNode Nested(int depth)
    {
        JsonNode node = new JsonArray();
        for (int i = 1; i < depth; i++) node = new JsonArray(node);
        return node;
    }

    private static System.Func<JsonNode> Unwritable(string which) => which switch
    {
        "unsupported" => () => JsonValue.Create(typeof(int)),   // System.Text.Json does not write System.Type
        "getter" => () => JsonValue.Create(new ThrowingGetter()),
        "too-deep" => () => Nested(70),                          // deeper than any saved file may be on its own
        "too-deep-in-place" => () => Nested(62),                 // fits alone, not where a recording or trace puts it
        _ => () => JsonValue.Create(double.NaN),
    };

    private const ActionValueFlags Held = ActionValueFlags.Present | ActionValueFlags.Valid | ActionValueFlags.Actuated;

    private static InputRecording RecordingOf(ICustomInputPayload payload)
    {
        var recording = new InputRecording();
        var tick = new RecordedTick { Delta = Rig.Dt };
        tick.Inputs.Add(new RecordedInput { Kind = RecordedInputKind.Inject, Name = "gap", ValueKind = (int)ActionValueKind.Custom, Flags = (int)Held, Payload = payload });
        recording.Ticks.Add(tick);
        return recording;
    }

    private static string NewFolder()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gei-serialization-gap-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Theory]
    [InlineData("unsupported")]
    [InlineData("getter")]
    [InlineData("too-deep")]
    [InlineData("too-deep-in-place")]
    [InlineData("nan")]
    public void ARecordingSave_IsRefusedWithInvalidData_WhenAPayloadsNodeCannotBeWritten(string which)
    {
        var dir = NewFolder();
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        try
        {
            var recording = RecordingOf(new Node { Make = Unwritable(which) });
            string fresh = Path.Combine(dir, "fresh.json"), existing = Path.Combine(dir, "existing.json");
            File.WriteAllText(existing, "{\"format\":3,\"ticks\":[]}");
            var before = File.ReadAllBytes(existing);
            System.Exception thrown = null;
            Error saved = Error.Ok, over = Error.Ok;
            try
            {
                saved = recording.Save(fresh);
                over = recording.Save(existing);
            }
            catch (System.Exception e) { thrown = e; }
            Assert.Null(thrown);
            Assert.Equal(Error.InvalidData, saved);
            Assert.Equal(Error.InvalidData, over);
            Assert.False(File.Exists(fresh));
            Assert.Equal(before, File.ReadAllBytes(existing));
            Assert.Equal(new[] { "existing.json" }, Directory.GetFiles(dir).Select(Path.GetFileName).ToArray());
            Assert.Contains(log.Entries, e => e.Message.Contains("could not be saved", System.StringComparison.Ordinal));
            if (which != "too-deep-in-place")   // the payload's own node fails: the error names its type
                Assert.Contains(log.Entries, e => e.Message.Contains(typeof(Node).FullName!, System.StringComparison.Ordinal));
            Assert.ThrowsAny<System.Exception>(() => recording.ToJson());   // a direct call keeps its contract
        }
        finally
        {
            OS.RemoveLogger(log);
            Directory.Delete(dir, recursive: true);
        }
    }

    [Theory]
    [InlineData("unsupported")]
    [InlineData("getter")]
    [InlineData("too-deep")]
    [InlineData("too-deep-in-place")]
    [InlineData("nan")]
    public void ATraceSave_IsRefusedWithInvalidData_WhenAPayloadsNodeCannotBeWritten(string which)
    {
        var dir = NewFolder();
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        try
        {
            var glove = Make.Action("serialization_gap", ActionValueKind.Custom);
            using var rig = new UserRig().Add(Make.Context("C", Make.Bind(glove, InputSource.ForVirtual("glove"))));
            var payload = new Node { Make = Unwritable(which) };
            rig.User.Diagnostics.StartProfiling().IncludeIdle = true;
            rig.User.Inject(glove, ActionValue.FromCustom(payload, Held));
            rig.Tick();
            var profiler = rig.User.Diagnostics.Profiler;
            Assert.ThrowsAny<System.Exception>(() => profiler.ToJson());   // a direct call keeps its contract
            string path = Path.Combine(dir, "trace.json");
            Assert.Equal(Error.InvalidData, rig.User.Diagnostics.stop_profiling(path));
            Assert.False(File.Exists(path));
            Assert.Contains(log.Entries, e => e.Message.Contains("stop_profiling", System.StringComparison.Ordinal)
                                              && e.Message.Contains("could not be written", System.StringComparison.Ordinal));
        }
        finally
        {
            OS.RemoveLogger(log);
            Directory.Delete(dir, recursive: true);
        }
    }

    [Theory]
    [InlineData("unsupported")]
    [InlineData("getter")]
    [InlineData("too-deep")]
    [InlineData("too-deep-in-place")]
    [InlineData("nan")]
    public void TheDebuggerStream_DropsAFrameWhosePayloadsNodeCannotBeWritten_AndTheHostsProcessingGoesOn(string which)
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var glove = Make.Action("serialization_gap_stream", ActionValueKind.Custom);
            user.PushContext(Make.Context("C", Make.Bind(glove, InputSource.ForVirtual("glove"))));
            var payload = new Node { Make = Unwritable(which) };
            host.OnDebuggerMessage("profile_start", new Godot.Collections.Array { 60 });
            host._Process(0.2);
            for (int i = 0; i < 3; i++)
            {
                user.Inject(glove, ActionValue.FromCustom(payload, Held));
                host.Tick(Rig.Dt);
                var e = Record.Exception(() => host._Process(0.2));
                Assert.Null(e);
            }
            // Once for the run of failures. The stream's message is written without a saved file's nesting limit, so a
            // node that is only too deep where a file puts it is sent.
            Assert.Equal(which == "too-deep-in-place" ? 0 : 1, host.StreamFaults.Logged);
            host.OnDebuggerMessage("profile_stop", new Godot.Collections.Array());
        }
        finally
        {
            OS.RemoveLogger(log);
            host.Free();
        }
    }

    // A payload that writes itself is written to the bytes System.Text.Json gives its node directly (escapes, numbers,
    // nesting): copying it through its text changes nothing that is saved.
    [Fact]
    public void APayloadThatWritesItself_IsWrittenToTheSameBytesAsItsOwnNode()
    {
        JsonNode Fresh() => new JsonObject
        {
            ["text"] = "<a & b> é ✓ \"quoted\" \\ \u0001 😀",
            ["numbers"] = new JsonArray(0.1, 0.1f, 1e-7, 1e21, -0.0, long.MaxValue, ulong.MaxValue, 3, decimal.Parse("1.10", System.Globalization.CultureInfo.InvariantCulture)),
            ["flags"] = new JsonArray(true, false, null),
            ["nested"] = Nested(40),
            ["empty"] = new JsonObject(),
        };
        var payload = new Node { Make = Fresh };
        string expected = new JsonObject { ["type"] = payload.TypeId, ["data"] = Fresh() }.ToJsonString(JsonIO.Compact);
        string written = RecordingOf(payload).ToJson();
        Assert.Contains("\"payload\":" + expected, written, System.StringComparison.Ordinal);
    }
}
