using System.Linq;
using System.Text;
using FluentAssertions;
using Godot;
using Xunit;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// Step 6 D9 (#121): every saved format the plugin reads back has a size budget (profiles and touch layouts 4 MiB,
/// recordings and profiler traces 32 MiB). Readers refuse more without reading it into memory, saves refuse to write more
/// and leave the file there as it was, and a recording stops growing at its budget with whole ticks, so it can be saved
/// and read back (when its custom payloads, if any, write themselves at the save as they did when recorded).
/// </summary>
[Collection("Godot")]
public sealed class PersistenceBudgetTests : System.IDisposable
{
    private readonly string _folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"gei-budget-{System.Environment.ProcessId}-{System.Guid.NewGuid():N}");

    public PersistenceBudgetTests() => System.IO.Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try { System.IO.Directory.Delete(_folder, recursive: true); } catch (System.IO.IOException) { }
    }

    private string PathOf(string name) => System.IO.Path.Combine(_folder, name);

    // A valid-looking file of the format, padded past its budget (the padding is inside a JSON string).
    private string WriteOversized(SavedJsonFormat format, string name, long extra = 1)
    {
        string path = PathOf(name);
        string head = format == SavedJsonFormats.Recording ? "{\"format\":3,\"ticks\":[],\"notes\":\"" : "{\"format\":1,\"name\":\"";
        using (var stream = System.IO.File.Create(path))
        {
            var bytes = Encoding.UTF8.GetBytes(head);
            stream.Write(bytes);
            var pad = new byte[1 << 20];
            System.Array.Fill(pad, (byte)'x');
            long left = format.MaxBytes + extra - bytes.Length - 2;
            while (left > 0)
            {
                int n = (int)System.Math.Min(pad.Length, left);
                stream.Write(pad, 0, n);
                left -= n;
            }
            stream.Write(Encoding.UTF8.GetBytes("\"}"));
        }
        return path;
    }

    [Fact]
    public void TheBudgets_AreTheApprovedOnes()
    {
        SavedJsonFormats.Profile.MaxBytes.Should().Be(4L << 20);
        SavedJsonFormats.TouchLayout.MaxBytes.Should().Be(4L << 20);
        SavedJsonFormats.Recording.MaxBytes.Should().Be(32L << 20);
        SavedJsonFormats.ProfilerTrace.MaxBytes.Should().Be(32L << 20);
    }

    [Fact]
    public void AProfileOverItsBudget_IsRefusedAsUnreadable_AndOneAtItIsRead()
    {
        var path = WriteOversized(SavedJsonFormats.Profile, "big.profile.json");
        InputProfile.Load(path, null, out var status).Should().BeNull();
        status.Should().Be(ProfileLoadStatus.Unreadable);

        var atLimit = WriteOversized(SavedJsonFormats.Profile, "limit.profile.json", extra: 0);
        new System.IO.FileInfo(atLimit).Length.Should().Be(SavedJsonFormats.Profile.MaxBytes);
        InputProfile.Load(atLimit, null, out status).Should().NotBeNull("a file at the budget is still read");
        status.Should().Be(ProfileLoadStatus.Loaded);
    }

    [Fact]
    public void ARecordingFileFarOverItsBudget_IsRefused_WithoutBeingReadIntoMemory()
    {
        var path = WriteOversized(SavedJsonFormats.Recording, "big.recording.json", extra: 64L << 20);   // 96 MiB
        long before = System.GC.GetAllocatedBytesForCurrentThread();
        InputRecording.Load(path).Should().BeNull();
        long allocated = System.GC.GetAllocatedBytesForCurrentThread() - before;
        allocated.Should().BeLessThan(40L << 20, "at most the budget and one more byte are read, never the whole 96 MiB file");
    }

    [Fact]
    public void TextOverTheBudget_IsRefusedBeforeParsing_ByEveryReader()
    {
        string profile = "{\"format\":1,\"name\":\"" + new string('x', (int)SavedJsonFormats.Profile.MaxBytes) + "\"}";
        var warnings = new System.Collections.Generic.List<string>();
        InputProfile.FromJson(profile, warnings).Should().BeNull();
        warnings.Should().ContainSingle(w => w.Contains("larger than the 4 MiB"));
        TouchLayout.FromJson("{\"format\":1,\"n\":\"" + new string('x', (int)SavedJsonFormats.TouchLayout.MaxBytes) + "\"}").Should().BeNull();
        SavedJsonFormats.Recording.Open("{\"format\":3,\"ticks\":[],\"notes\":\"" + new string('x', (int)SavedJsonFormats.Recording.MaxBytes) + "\"}", out _, out _, out var problem)
            .Should().Be(SavedJsonStatus.TooLarge);
        problem.Should().Contain("32 MiB");
        // Counted as UTF-8: 1.5 million three-byte characters are 4.5 MB, over 4 MiB, though fewer than 4 Mi characters.
        SavedJsonFormats.Profile.IsTooLarge(new string('€', 1_500_000)).Should().BeTrue();
        SavedJsonFormats.Profile.IsTooLarge(new string('€', 1_300_000)).Should().BeFalse();
    }

    [Fact]
    public void ASaveOverTheBudget_IsRefused_AndLeavesTheFileThereAsItWas()
    {
        var recordingPath = PathOf("kept.recording.json");
        new InputRecording { Notes = "the previous one" }.Save(recordingPath).Should().Be(Error.Ok);
        var previous = System.IO.File.ReadAllBytes(recordingPath);
        var big = new InputRecording { Notes = new string('n', (int)SavedJsonFormats.Recording.MaxBytes) };
        big.Save(recordingPath).Should().Be(Error.ParameterRangeError);
        System.IO.File.ReadAllBytes(recordingPath).Should().Equal(previous);
        System.IO.Directory.GetFiles(_folder).Should().ContainSingle("no backup or temporary file is left");

        var profilePath = PathOf("kept.profile.json");
        new InputProfile { Name = "previous" }.Save(profilePath).Should().Be(Error.Ok);
        var previousProfile = System.IO.File.ReadAllBytes(profilePath);
        new InputProfile { Name = new string('p', (int)SavedJsonFormats.Profile.MaxBytes) }.Save(profilePath).Should().Be(Error.ParameterRangeError);
        System.IO.File.ReadAllBytes(profilePath).Should().Equal(previousProfile);

        SavedFileBackups.Save(SavedJsonFormats.ProfilerTrace, PathOf("trace.json"), "{\"format\":2,\"frames\":[],\"x\":\"" + new string('t', (int)SavedJsonFormats.ProfilerTrace.MaxBytes) + "\"}")
            .Should().Be(Error.ParameterRangeError);
        System.IO.File.Exists(PathOf("trace.json")).Should().BeFalse();
    }

    [Fact]
    public void AnOversizedFileAtTheDestination_IsNotSavedOver()
    {
        // Too large to keep a backup of without reading it into memory, so it is left alone rather than lost.
        var path = WriteOversized(SavedJsonFormats.Profile, "huge.profile.json");
        long length = new System.IO.FileInfo(path).Length;
        new InputProfile { Name = "small" }.Save(path).Should().Be(Error.ParameterRangeError);
        new System.IO.FileInfo(path).Length.Should().Be(length);
    }

    [Fact]
    public void ARecording_StopsGrowingAtItsBudget_WithWholeTicks_AndCanBeSavedAndReadBack()
    {
        var jump = Make.Action("jump");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space)));
        // Notes that leave room for only a few thousand ticks, so the budget is reached quickly.
        var recording = rig.Player.StartRecording(new string('n', (int)SavedJsonFormats.Recording.MaxBytes - 200_000));
        int ticks = 0;
        while (!rig.Player.RecordingFull && ticks < 100_000)
        {
            rig.Press(Key.Space).Release(Key.Space).Tick();
            ticks++;
        }
        rig.Player.RecordingFull.Should().BeTrue();
        int kept = recording.Ticks.Count;
        kept.Should().BeGreaterThan(100);
        rig.Press(Key.Space).Release(Key.Space).Tick(5);
        recording.Ticks.Count.Should().Be(kept, "nothing more is recorded once the budget is reached");
        rig.Player.IsRecording.Should().BeTrue("it stays the recording until stopped");
        recording.Ticks.Should().OnlyContain(t => t.Inputs.Count == 2, "every tick is kept whole: a press and a release");
        rig.Player.StopRecording().Should().BeSameAs(recording);

        var path = PathOf("full.recording.json");
        recording.Save(path).Should().Be(Error.Ok, "a recording that reached its budget still fits it");
        new System.IO.FileInfo(path).Length.Should().BeLessThanOrEqualTo(SavedJsonFormats.Recording.MaxBytes);
        var loaded = InputRecording.Load(path);
        loaded.Should().NotBeNull();
        loaded.Ticks.Count.Should().Be(kept);
    }

    [Fact]
    public void AFloodInsideOneFrame_StopsTheRecordingBeforeTheFrameEnds()
    {
        // Memory is bounded within a frame too: entries stop being kept as soon as the next would not fit, and the
        // frame's partial tick is not kept.
        var jump = Make.Action("jump");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space)));
        var recording = rig.Player.StartRecording(new string('n', (int)SavedJsonFormats.Recording.MaxBytes - 100_000));
        rig.Press(Key.Space).Release(Key.Space).Tick();
        for (int i = 0; i < 10_000 && !rig.Player.RecordingFull; i++) rig.Press(Key.Space).Release(Key.Space);
        rig.Player.RecordingFull.Should().BeTrue($"10,000 entries do not fit in the 100 kB left, and the frame has not ended (counted {rig.Player.RecordingBytesBound} of {SavedJsonFormats.Recording.MaxBytes}, ticks {recording.Ticks.Count}, recording {rig.Player.IsRecording})");
        rig.Tick();
        recording.Ticks.Count.Should().Be(1, "the flooded frame is not kept in part");
        recording.Ticks[0].Inputs.Count.Should().Be(2);
    }

    [Fact]
    public void TheRecordingsBudgetCount_IsAnUpperBoundOfWhatItSaves()
    {
        // A mix of entry kinds, with event times on (so entries get their place in the tick): the saved size never passes
        // the count kept against the budget, and the count is not far above it.
        var move = Make.Action("move", ActionValueKind.Axis2D);
        var jump = Make.Action("jump");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space), Make.Bind(move, InputSource.ForVirtual("stick"))));
        ulong now = 1_000_000;
        rig.Player.Clock = () => now;
        rig.Player.UseEventTimes = true;
        var recording = rig.Player.StartRecording("notes");
        var random = new System.Random(5);
        for (int t = 0; t < 2_000; t++)
        {
            int n = random.Next(6);
            for (int i = 0; i < n; i++)
            {
                now += (ulong)random.Next(1, 4_000);
                switch (random.Next(4))
                {
                    case 0: rig.Press(Key.Space); break;
                    case 1: rig.Release(Key.Space); break;
                    case 2: rig.Player.SetVirtualControl("stick", (float)random.NextDouble()); break;
                    default: rig.Player.InjectInput(move, new Vector2((float)random.NextDouble(), -1f)); break;
                }
            }
            now += 16_667;
            rig.Tick();
        }
        long bound = rig.Player.RecordingBytesBound;
        rig.Player.StopRecording();
        long saved = Encoding.UTF8.GetByteCount(recording.ToJson());
        saved.Should().BeLessThanOrEqualTo(bound);
        bound.Should().BeLessThan(saved * 2 + 8_192, "an upper bound, not a guess far above it");
    }

    // ------------------------------------------------------------------
    //  Step 6 follow-ups, owner decision 8: each budget requirement checked on its own
    // ------------------------------------------------------------------

    /// <summary>
    /// A file that grows while it is read (another process appending to it) is never read past its budget: whatever
    /// the timing, the read either gets at most the budget or is refused, and never holds the whole file.
    /// </summary>
    [Fact]
    public void AFileGrowingWhileItIsRead_IsNeverReadPastItsBudget()
    {
        long budget = SavedJsonFormats.Profile.MaxBytes;
        var chunk = new byte[1 << 20];
        System.Array.Fill(chunk, (byte)'x');
        for (int attempt = 0; attempt < 3; attempt++)
        {
            string path = PathOf($"growing-{attempt}.json");
            using (var start = System.IO.File.Create(path))
                for (long left = budget - (1 << 19); left > 0; left -= chunk.Length) start.Write(chunk, 0, (int)System.Math.Min(left, chunk.Length));
            using var stop = new System.Threading.CancellationTokenSource();
            var writer = new System.Threading.Thread(() =>
            {
                using var stream = new System.IO.FileStream(path, System.IO.FileMode.Append, System.IO.FileAccess.Write, System.IO.FileShare.ReadWrite);
                for (int n = 0; n < 48 && !stop.IsCancellationRequested; n++)
                {
                    stream.Write(chunk);
                    stream.Flush();
                }
            });
            writer.Start();
            long before = System.GC.GetAllocatedBytesForCurrentThread();
            var read = TextFiles.ReadBytes(path, budget, out var bytes);
            long allocated = System.GC.GetAllocatedBytesForCurrentThread() - before;
            stop.Cancel();
            writer.Join();
            if (read == Error.Ok) bytes.LongLength.Should().BeLessThanOrEqualTo(budget);
            else read.Should().Be(Error.ParameterRangeError);
            allocated.Should().BeLessThan(3 * budget, "at most the budget and one more byte are read, in pieces, then copied once");
            // Once it has grown, it is refused.
            TextFiles.ReadBytes(path, budget, out _).Should().Be(Error.ParameterRangeError);
        }
    }

    /// <summary>
    /// A save over the budget, of every format, over a file already there: refused before anything is written, so the
    /// file stays byte for byte, and no backup, temporary or moved-aside file is left beside it.
    /// </summary>
    [Fact]
    public void ASaveOverTheBudget_OfEveryFormat_LeavesTheFolderAsItWas()
    {
        new InputProfile { Name = "previous" }.Save(PathOf("a.profile.json")).Should().Be(Error.Ok);
        new InputRecording { Notes = "previous" }.Save(PathOf("a.recording.json")).Should().Be(Error.Ok);
        new TouchLayout().SaveJson(PathOf("a.touch.json")).Should().Be(Error.Ok);
        SavedFileBackups.Save(SavedJsonFormats.ProfilerTrace, PathOf("a.trace.json"), new InputProfiler(4).ToJson()).Should().Be(Error.Ok);
        var before = System.IO.Directory.GetFiles(_folder).Order().Select(f => (f, System.IO.File.ReadAllBytes(f))).ToList();

        new InputProfile { Name = new string('p', (int)SavedJsonFormats.Profile.MaxBytes) }.Save(PathOf("a.profile.json")).Should().Be(Error.ParameterRangeError);
        new InputRecording { Notes = new string('n', (int)SavedJsonFormats.Recording.MaxBytes) }.Save(PathOf("a.recording.json")).Should().Be(Error.ParameterRangeError);
        var touch = new TouchLayout();
        touch.Rects[new string('t', (int)SavedJsonFormats.TouchLayout.MaxBytes)] = new Rect2(0, 0, 1, 1);
        touch.SaveJson(PathOf("a.touch.json")).Should().Be(Error.ParameterRangeError);
        SavedFileBackups.Save(SavedJsonFormats.ProfilerTrace, PathOf("a.trace.json"), "{\"format\":2,\"frames\":[],\"x\":\"" + new string('t', (int)SavedJsonFormats.ProfilerTrace.MaxBytes) + "\"}")
            .Should().Be(Error.ParameterRangeError);

        var after = System.IO.Directory.GetFiles(_folder).Order().Select(f => (f, System.IO.File.ReadAllBytes(f))).ToList();
        after.Select(e => e.f).Should().Equal(before.Select(e => e.f), "no backup or temporary file");
        for (int n = 0; n < before.Count; n++) after[n].Item2.Should().Equal(before[n].Item2, $"{before[n].f} is as it was");
    }

    // A device's own record, as large as a backend may make it: 64 KiB of text.
    private sealed class BigPayload(string text) : ICustomInputPayload
    {
        public const string Type = "gei.tests.big/v1";
        public string Text { get; } = text;
        public string TypeId => Type;
        public System.Text.Json.Nodes.JsonNode ToJson() => new System.Text.Json.Nodes.JsonObject { ["text"] = Text };
        public Variant ToVariant() => Text;
    }

    /// <summary>
    /// Skeletons (the largest built-in samples: a body is 70 joints) and custom samples with large records: the recording's count
    /// stays an upper bound of what it saves, it stops at its budget with whole ticks, and what it kept is a valid prefix:
    /// saved, it reads back, every tick as it was recorded.
    /// </summary>
    [Fact]
    public void ARecordingOfSkeletonsAndCustomSamples_StaysWithinItsCount_StopsWithWholeTicks_AndReadsBack()
    {
        var jump = Make.Action("jump");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space)));
        var body = new InputSkeleton.Builder(SkeletonLayout.XRBody);
        const TrackingFlags all = TrackingFlags.Position | TrackingFlags.Rotation | TrackingFlags.LinearVelocity | TrackingFlags.AngularVelocity;
        CustomPayloads.Register(BigPayload.Type, node => new BigPayload(node["text"]!.GetValue<string>()));
        var recording = rig.Player.StartRecording(new string('n', (int)SavedJsonFormats.Recording.MaxBytes - 3_000_000));
        int tick = 0;
        while (!rig.Player.RecordingFull && tick < 20_000)
        {
            for (int j = 0; j < body.Layout.JointCount; j++) body.SetJoint(j, new Vector3(j * 0.123456f, tick * 0.987654f, -j), new Quaternion(0.1f, 0.2f, 0.3f, 0.9f).Normalized(), all, 0.0123f);
            rig.Player.ReceiveSkeleton("bench", 0, "body", body.Build());
            rig.Player.ReceiveCustom("bench", 0, "glove", ActionValue.FromCustom(new BigPayload(new string((char)('a' + tick % 26), 64 * 1024) + "\"\\\u0001é"),
                ActionValueFlags.Present | ActionValueFlags.Actuated, new Vector4(tick, -tick, 1e-7f, 3.4e38f)));
            rig.Press(Key.Space).Release(Key.Space).Tick();
            tick++;
        }
        rig.Player.RecordingFull.Should().BeTrue();
        long bound = rig.Player.RecordingBytesBound;
        rig.Player.StopRecording();
        recording.Ticks.Count.Should().BeGreaterThan(10);
        recording.Ticks.Should().OnlyContain(t => t.Inputs.Count == 4, "every tick whole: a skeleton, a custom sample, a press and a release");
        string json = recording.ToJson();
        long saved = Encoding.UTF8.GetByteCount(json);
        saved.Should().BeLessThanOrEqualTo(bound, "the count is an upper bound of what is saved");
        saved.Should().BeLessThanOrEqualTo(SavedJsonFormats.Recording.MaxBytes, "what it writes, its reader reads");
        var path = PathOf("skeletons.recording.json");
        recording.Save(path).Should().Be(Error.Ok);
        var loaded = InputRecording.Load(path);
        loaded.Should().NotBeNull();
        loaded.ToJson().Should().Be(json, "the kept ticks read back exactly");
        CustomPayloads.Unregister(BigPayload.Type);
    }

    /// <summary>
    /// The profiler at the largest capacity the plugin uses (the editor's debugger keeps 3,000 ticks). Whatever it
    /// holds, what a save writes the reader reads back, and a trace over the 32 MiB budget is refused visibly (an
    /// error, nothing written) instead of being written and then unreadable. Measured sizes go to the test output.
    /// </summary>
    [Theory]
    [InlineData(8)]
    [InlineData(64)]
    public void TheProfilerAtTheEditorsCapacity_SavesOnlyWhatItsReaderReads(int actions)
    {
        const int Capacity = 3_000;
        var context = Make.Context("C");
        var list = new System.Collections.Generic.List<EnhancedInputAction>();
        var keys = new[] { Key.A, Key.S, Key.D, Key.W };
        for (int a = 0; a < actions; a++)
        {
            var action = Make.Action($"action number {a}");
            context.Add(action, InputSource.ForKey(keys[a % keys.Length]), new HoldTrigger { HoldSeconds = 0.1f });
            list.Add(action);
        }
        using var rig = new Rig().Add(context);
        var profiler = rig.Player.StartProfiling(Capacity);
        for (int t = 0; t < Capacity; t++)
        {
            if (t % 7 == 0) rig.Press(keys[t % keys.Length]);
            if (t % 7 == 3) rig.Release(keys[t % keys.Length]);
            rig.Tick();
        }
        profiler.Frames.Count.Should().Be(Capacity);
        string json = profiler.ToJson();
        long size = Encoding.UTF8.GetByteCount(json);
        TestContext.Current.TestOutputHelper?.WriteLine($"profiler: {Capacity} ticks x {actions} actions = {size / 1024} KiB ({(double)size / Capacity / actions:F0} B per action and tick); budget {SavedJsonFormats.ProfilerTrace.MaxBytes / 1024} KiB");
        var path = PathOf($"trace-{actions}.json");
        var saved = SavedFileBackups.Save(SavedJsonFormats.ProfilerTrace, path, json);
        if (size <= SavedJsonFormats.ProfilerTrace.MaxBytes)
        {
            saved.Should().Be(Error.Ok);
            TextFiles.Read(path, SavedJsonFormats.ProfilerTrace.MaxBytes, out var text).Should().Be(Error.Ok);
            InputProfiler.FromJson(text).Should().NotBeNull().And.Subject.As<InputProfiler>().Frames.Count.Should().Be(Capacity);
        }
        else
        {
            saved.Should().Be(Error.ParameterRangeError, "a trace the reader would refuse is not written");
            System.IO.File.Exists(path).Should().BeFalse();
        }
    }
}
