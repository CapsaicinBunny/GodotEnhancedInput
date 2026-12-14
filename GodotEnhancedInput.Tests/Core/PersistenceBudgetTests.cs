using System.Text;
using FluentAssertions;
using Godot;
using Xunit;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// Step 6 D9 (#121): every saved format the plugin reads back has a size budget (profiles and touch layouts 4 MiB,
/// recordings and profiler traces 32 MiB). Readers refuse more without reading it into memory, saves refuse to write more
/// and leave the file there as it was, and a recording stops growing at its budget with whole ticks, so it can always
/// be saved and read back.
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
}
