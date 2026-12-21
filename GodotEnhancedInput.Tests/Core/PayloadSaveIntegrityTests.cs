using System.IO;
using System.Text.Json.Nodes;
using Godot;

namespace GodotEnhancedInput.Tests;

/// <summary>
/// A custom payload whose own <see cref="ICustomInputPayload.ToJson"/> throws while a recording or a profiler trace is
/// saved (owner decision D3 of the Step 7 closure, #148): the save is refused with its existing failure result
/// (<see cref="Error.InvalidData"/>) and an error naming the payload's type; nothing is written, so a new file is not
/// made and a file already there keeps its exact bytes, with no temporary file or backup left beside it; what is in
/// memory is kept, and saving works again once the payload writes itself. A script reading the value
/// (<c>get_custom</c>) when its <see cref="ICustomInputPayload.ToVariant"/> throws is refused as any script call is
/// (an error and the call's neutral answer), never given made-up data. Direct C# calls keep their contract: the
/// payload's exception reaches them.
/// </summary>
[Collection("Godot")]
public sealed class PayloadSaveIntegrityTests
{
    private sealed class Flaky : ICustomInputPayload
    {
        public bool Fail;
        public string TypeId => "test.flaky/v1";
        public JsonNode ToJson() => Fail ? throw new HostileExtensionException(nameof(ToJson)) : new JsonObject { ["ok"] = true };
        public Variant ToVariant() => Fail ? throw new HostileExtensionException(nameof(ToVariant)) : new Godot.Collections.Dictionary { ["ok"] = true };
    }

    private const ActionValueFlags Held = ActionValueFlags.Present | ActionValueFlags.Valid | ActionValueFlags.Actuated;

    private static string NewFolder()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gei-payload-save-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string[] Listing(string dir) => Directory.GetFiles(dir).Select(Path.GetFileName).OrderBy(n => n, System.StringComparer.Ordinal).ToArray();

    // A user given a custom value by injection, recorded and profiled over a few ticks.
    private static (EnhancedInput Host, InputUser User, Flaky Payload, EnhancedInputAction Glove) World()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        var user = host.CreateUser(InputRoute.Manual());
        var glove = Make.Action("payload_glove", ActionValueKind.Custom);
        user.PushContext(Make.Context("C"));
        var payload = new Flaky();
        user.Diagnostics.StartProfiling().IncludeIdle = true;
        user.Recording.Start();
        user.Inject(glove, ActionValue.FromCustom(payload, Held));
        host.Tick(Rig.Dt);
        host.Tick(Rig.Dt);
        return (host, user, payload, glove);
    }

    [Fact]
    public void ARecordingSave_IsRefused_WhileAPayloadCannotWriteItself_AndTheFileThereIsUntouched()
    {
        var (host, user, payload, _) = World();
        var dir = NewFolder();
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        try
        {
            var recording = user.Recording.Stop();
            string fresh = Path.Combine(dir, "new.json"), existing = Path.Combine(dir, "existing.json");
            Assert.Equal(Error.Ok, recording.Save(existing));
            var before = File.ReadAllBytes(existing);
            int entries = recording.Ticks.Sum(t => t.Inputs.Count);

            payload.Fail = true;
            log.Clear();
            Assert.Equal(Error.InvalidData, recording.Save(fresh));
            Assert.Equal(Error.InvalidData, recording.Save(existing));
            Assert.False(File.Exists(fresh), "no file is made");
            Assert.Equal(before, File.ReadAllBytes(existing));
            Assert.Equal(new[] { "existing.json" }, Listing(dir));   // no temporary file, no backup
            Assert.Equal(2, log.Entries.Count(e => e.Message.Contains(typeof(Flaky).FullName!, System.StringComparison.Ordinal)));
            Assert.Equal(entries, recording.Ticks.Sum(t => t.Inputs.Count));
            Assert.Throws<HostileExtensionException>(() => recording.ToJson());   // the direct call keeps its contract

            payload.Fail = false;
            Assert.Equal(Error.Ok, recording.Save(fresh));
            Assert.Equal(Error.Ok, recording.Save(existing));
            Assert.Contains("test.flaky/v1", File.ReadAllText(fresh), System.StringComparison.Ordinal);
            Assert.Equal(new[] { "existing.json", "new.json" }, Listing(dir));
        }
        finally
        {
            OS.RemoveLogger(log);
            host.Free();
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ATraceSavedFromAScript_IsRefused_WhileAPayloadCannotWriteItself_AndTheFileThereIsUntouched()
    {
        var (host, user, payload, glove) = World();
        var dir = NewFolder();
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        try
        {
            string existing = Path.Combine(dir, "trace.json"), fresh = Path.Combine(dir, "fresh.json");
            File.WriteAllText(existing, "{\"format\":2,\"arrivals\":[],\"frames\":[]}");
            var before = File.ReadAllBytes(existing);
            payload.Fail = true;
            var profiler = user.Diagnostics.StartProfiling();   // the one already running
            int frames = profiler.Frames.Count;
            Assert.Equal(Error.InvalidData, user.Diagnostics.stop_profiling(existing));
            Assert.Equal(before, File.ReadAllBytes(existing));
            Assert.Equal(new[] { "trace.json" }, Listing(dir));
            Assert.Contains(log.Entries, e => e.Message.Contains("stop_profiling", System.StringComparison.Ordinal)
                                              && e.Message.Contains(typeof(Flaky).FullName!, System.StringComparison.Ordinal));
            Assert.Equal(frames, profiler.Frames.Count);
            Assert.Throws<HostileExtensionException>(() => profiler.ToJson());

            payload.Fail = false;
            Assert.Contains("test.flaky/v1", profiler.ToJson(), System.StringComparison.Ordinal);   // kept, and writable now
            user.Diagnostics.StartProfiling().IncludeIdle = true;
            user.Inject(glove, ActionValue.FromCustom(payload, Held));
            host.Tick(Rig.Dt);
            Assert.Equal(Error.Ok, user.Diagnostics.stop_profiling(fresh));
            Assert.Contains("test.flaky/v1", File.ReadAllText(fresh), System.StringComparison.Ordinal);
        }
        finally
        {
            OS.RemoveLogger(log);
            host.Free();
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void AScriptReadingTheValue_IsRefused_WhileThePayloadCannotConvertItself_AndGetsItOnceItCan()
    {
        var (host, user, payload, glove) = World();
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        try
        {
            user.Inject(glove, ActionValue.FromCustom(payload, Held));   // an injection gives one tick its value
            host.Tick(Rig.Dt);
            payload.Fail = true;
            var refused = user.ScriptDictionary("get_custom", glove);
            Assert.Null(refused);   // the call's neutral answer, no made-up record
            Assert.Contains(log.Entries, e => e.Message.Contains("get_custom", System.StringComparison.Ordinal)
                                              && e.Message.Contains(typeof(Flaky).FullName!, System.StringComparison.Ordinal));
            Assert.Throws<HostileExtensionException>(() => user.Read<Flaky>(glove).ToVariant());

            payload.Fail = false;
            var data = user.ScriptDictionary("get_custom", glove);
            Assert.Equal("test.flaky/v1", data["type"].AsString());
            Assert.True(data["payload"].AsGodotDictionary()["ok"].AsBool());
        }
        finally
        {
            OS.RemoveLogger(log);
            host.Free();
        }
    }

    [Fact]
    public void AScriptReadingAFrame_IsRefusedTheSameWay_WithNoExceptionEscapingToTheEngine()
    {
        // InputFrame's script calls have no generated guard: the frame's read refuses as InputUser's does (an error
        // naming the call and the payload's type, and null), seen from a real GDScript call. Before, the conversion's
        // exception escaped to Godot's interop, which logged it as an unhandled exception.
        var (host, user, payload, glove) = World();
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        try
        {
            var script = new GDScript { SourceCode = "extends RefCounted\nfunc read(frame, action):\n\treturn frame.get_custom(action)\n" };
            Assert.Equal(Error.Ok, script.Reload());
            var caller = (GodotObject)script.New();
            user.Inject(glove, ActionValue.FromCustom(payload, Held));
            host.Tick(Rig.Dt);
            host._Process(Rig.Dt);   // publishes the process frame
            var frame = user.Process;
            payload.Fail = true;
            log.Clear();
            Assert.Equal(Variant.Type.Nil, caller.Call("read", frame, glove).VariantType);
            var entry = Assert.Single(log.Entries);
            Assert.StartsWith("[GodotEnhancedInput] get_custom", entry.Message, System.StringComparison.Ordinal);
            Assert.Contains(typeof(Flaky).FullName!, entry.Message, System.StringComparison.Ordinal);
            Assert.Throws<HostileExtensionException>(() => frame.Read<Flaky>(glove).ToVariant());   // C# keeps its contract

            payload.Fail = false;
            var data = caller.Call("read", frame, glove).AsGodotDictionary();
            Assert.Equal("test.flaky/v1", data["type"].AsString());
            Assert.True(data["payload"].AsGodotDictionary()["ok"].AsBool());
        }
        finally
        {
            OS.RemoveLogger(log);
            host.Free();
        }
    }
}
