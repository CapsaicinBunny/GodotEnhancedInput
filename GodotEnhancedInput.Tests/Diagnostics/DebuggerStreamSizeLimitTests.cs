using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Godot;
using Xunit;

namespace GodotEnhancedInput.Tests.Diagnostics;

/// <summary>
/// The debugger's live profiler stream and its message size limit (owner decision (g), 2026-12-19). Each message the
/// game hands to Godot's debugger is whole JSON under <see cref="EnhancedInput.MaxMessageChars"/>: the ticks due go in as
/// many messages as they need, a tick whose frame alone is larger is dropped whole (never cut), counted and logged once
/// while the profiler runs, and the ticks after it, the other users' ticks and live input go on. Most tests give the
/// host a small limit so the frames can stay small; one uses the real limit.
/// </summary>
[Collection("Godot")]
public sealed class DebuggerStreamSizeLimitTests
{
    // A custom value whose JSON is a string of Chars characters, counting its writes.
    private sealed class Sized : ICustomInputPayload
    {
        public int Chars;
        public int Calls;
        public string TypeId => "test.stream_size/v1";
        public JsonNode ToJson() { Calls++; return new string('s', Chars); }
        public Variant ToVariant() => 1;
    }

    private const ActionValueFlags Held = ActionValueFlags.Present | ActionValueFlags.Valid | ActionValueFlags.Actuated;

    private sealed class Stream : System.IDisposable
    {
        public readonly EnhancedInput Host = new() { IsMainHost = false, TickMode = TickMode.Manual };
        public readonly EngineErrorLog Log = new();
        public readonly List<string> Messages = new();
        public InputUser A, B;
        public EnhancedInputAction Glove, Jump;
        public readonly Sized Payload = new();
        public readonly List<string> Transcript = new();

        public Stream(int limit, bool stream = true)
        {
            OS.AddLogger(Log);
            Host.StreamMessageLimit = limit;
            Host.StreamMessageSent = Messages.Add;
            A = Host.CreateUser(InputRoute.Manual());
            B = Host.CreateUser(InputRoute.Manual());
            Glove = Make.Action("size_glove", ActionValueKind.Custom);
            Jump = Make.Action("size_jump");
            A.PushContext(Make.Context("A", Make.Bind(Glove, InputSource.ForVirtual("glove")), Make.Bind(Jump, InputSource.ForVirtual("jump"))));
            B.PushContext(Make.Context("B", Make.Bind(Jump, InputSource.ForVirtual("jump"))));
            A.ActionEvent += e => Transcript.Add($"A {e.Action.Name} {e.Event} {e.Phase} {e.Value.Raw}");
            B.ActionEvent += e => Transcript.Add($"B {e.Action.Name} {e.Event} {e.Phase} {e.Value.Raw}");
            if (stream) Start();
        }

        // Starts the profiler stream with both actions in the editor's filter, so every tick has a frame for each user; the
        // _Process attaches it to both users (no tick is queued yet: nothing is sent).
        public void Start()
        {
            Host.OnDebuggerMessage("profile_start", new Godot.Collections.Array { 600, "size_glove,size_jump" });
            Host._Process(0.2);
        }

        public string IdA => A.Id.ToString();

        // One tick: A holds the glove (payload of the current size) and both users press or release jump by turns.
        public void Tick(int i)
        {
            A.Inject(Glove, ActionValue.FromCustom(Payload, Held, new Vector4(i, 0, 0, 0)));
            A.SetVirtualControl("jump", new Vector4(i % 2, 0, 0, 0));
            B.SetVirtualControl("jump", new Vector4((i + 1) % 2, 0, 0, 0));
            Host.Tick(1.0 / 60);
        }

        public void Send() => Host._Process(0.2);

        public List<JsonObject> Parsed => Messages.Select(m => (JsonObject)JsonNode.Parse(m)).ToList();

        // Every frame sent, in order, as (user id, tick).
        public List<(string User, ulong Tick)> FramesSent => Parsed.SelectMany(m => ((JsonArray)m["frames"]).Select(f => ((string)f["user"], (ulong)f["tick"]))).ToList();

        public int Count(string field) => Parsed.Sum(m => (int?)m[field] ?? 0);

        public int Warnings => Log.Entries.Count(e => e.ErrorType == 1 && e.Message.Contains("The live profiler did not send tick", System.StringComparison.Ordinal));

        public void Dispose()
        {
            OS.RemoveLogger(Log);
            Host.OnDebuggerMessage("profile_stop", new Godot.Collections.Array());
            Host.Free();
        }
    }

    private static void AssertEveryMessageIsWholeAndUnder(Stream s, int limit)
    {
        Assert.NotEmpty(s.Messages);
        foreach (var m in s.Messages)
        {
            Assert.True(m.Length <= limit, $"a message of {m.Length} characters, over the limit of {limit}");
            var parsed = JsonNode.Parse(m) as JsonObject;   // whole JSON: never cut
            Assert.NotNull(parsed);
            Assert.IsType<JsonArray>(parsed["frames"]);
            Assert.IsType<JsonArray>(parsed["arrivals"]);
        }
    }

    // Positive control: frames well under the limit are all sent, one message a send, nothing dropped, nothing logged, in
    // the same layout as before the limit ("too_large" only when something was too large).
    [Fact]
    public void FramesUnderTheLimit_AreAllSent_InOneMessageASend_AsBefore()
    {
        using var s = new Stream(limit: 1_000_000);
        s.Payload.Chars = 100;
        for (int send = 0; send < 3; send++)
        {
            for (int i = 0; i < 4; i++) s.Tick(send * 4 + i);
            s.Send();
        }
        Assert.Equal(3, s.Messages.Count);
        AssertEveryMessageIsWholeAndUnder(s, 1_000_000);
        Assert.Equal(3 * 4 * 2, s.FramesSent.Count);   // both users, every tick
        Assert.Equal(0, s.Count("dropped"));
        Assert.All(s.Parsed, m => Assert.Equal(new[] { "frames", "dropped", "arrivals" }, m.Select(p => p.Key)));
        Assert.All(s.Messages, m => Assert.Equal(JsonNode.Parse(m)!.ToJsonString(), m));   // as System.Text.Json writes the same node
        Assert.Equal(0, s.Warnings);
        Assert.Equal(0, s.Host.StreamTooLargeTotal);
    }

    // Frames that fit alone but not together go in several messages in the same send, in order, none dropped.
    [Fact]
    public void FramesThatFitAloneButNotTogether_GoInSeveralWholeMessages_InOrder_NoneDropped()
    {
        const int limit = 20_000;
        using var s = new Stream(limit);
        s.Payload.Chars = 1_500;   // A's frame writes it a few times: a few thousand characters, several frames a message
        for (int i = 0; i < 24; i++) s.Tick(i);
        s.Send();
        Assert.True(s.Messages.Count > 1, $"{s.Messages.Count} message(s)");
        AssertEveryMessageIsWholeAndUnder(s, limit);
        var sent = s.FramesSent;
        Assert.Equal(48, sent.Count);
        var aTicks = sent.Where(f => f.User == s.IdA).Select(f => f.Tick).ToList();
        Assert.Equal(24, aTicks.Count);
        Assert.Equal(aTicks.OrderBy(t => t), aTicks);
        Assert.Equal(0, s.Count("dropped"));
        // The arrivals and drop counts go with the last message of the send.
        Assert.All(s.Parsed.SkipLast(1), m => Assert.Empty((JsonArray)m["arrivals"]));
        Assert.Equal(0, s.Warnings);
    }

    // Negative case: a tick whose frame alone is over the limit is dropped whole and counted; the other user's ticks of
    // the same send, and the user's own ticks once its value is small again, are sent; it is logged once while the
    // profiler runs, whatever the number of such ticks, and once more after profiling starts again.
    [Fact]
    public void AFrameOverTheLimit_IsDroppedWhole_Counted_LoggedOnce_AndEverythingElseGoesOn()
    {
        const int limit = 20_000;
        using var s = new Stream(limit);
        s.Payload.Chars = 100;
        for (int i = 0; i < 4; i++) s.Tick(i);
        s.Send();
        s.Payload.Chars = limit;   // A's frame is now over the limit on its own
        for (int send = 0; send < 3; send++)
        {
            for (int i = 0; i < 4; i++) s.Tick(4 + send * 4 + i);
            s.Send();
        }
        s.Payload.Chars = 100;   // and small again
        for (int i = 0; i < 4; i++) s.Tick(16 + i);
        s.Send();

        AssertEveryMessageIsWholeAndUnder(s, limit);
        var sent = s.FramesSent;
        var aTicks = sent.Where(f => f.User == s.IdA).Select(f => f.Tick).ToList();
        var bTicks = sent.Where(f => f.User != s.IdA).Select(f => f.Tick).ToList();
        Assert.Equal(20, bTicks.Count);   // the other user: every tick
        Assert.Equal(8, aTicks.Count);    // A: the 4 ticks before and the 4 after
        Assert.Equal(12, s.Count("too_large"));
        Assert.Equal(12, s.Count("dropped"));
        Assert.Equal(12, s.Host.StreamTooLargeTotal);
        Assert.Equal(1, s.Warnings);

        s.Host.OnDebuggerMessage("profile_stop", new Godot.Collections.Array());
        s.Start();
        s.Payload.Chars = limit;
        for (int i = 0; i < 4; i++) s.Tick(20 + i);
        s.Send();
        Assert.Equal(2, s.Warnings);
    }

    // The dropped frame's payload is written once, as a sent one is: the limit asks no project code for JSON again.
    [Fact]
    public void AFrameOverTheLimit_AsksItsPayloadForJsonNoMoreThanAFrameThatIsSent()
    {
        int Calls(int chars)
        {
            using var s = new Stream(limit: 20_000);
            s.Payload.Chars = chars;
            s.Tick(0);
            int before = s.Payload.Calls;
            s.Send();
            return s.Payload.Calls - before;
        }
        int sent = Calls(100), dropped = Calls(20_000);
        Assert.True(sent > 0);
        Assert.Equal(sent, dropped);
    }

    // Live input is the same with the stream dropping frames as with no stream at all.
    [Fact]
    public void WhileFramesAreDroppedForTheirSize_LiveInputIsTheSameAsWithoutTheStream()
    {
        List<string> Run(bool stream)
        {
            using var s = new Stream(limit: 20_000, stream);
            for (int i = 0; i < 12; i++)
            {
                s.Payload.Chars = i % 3 == 0 ? 20_000 : 100;
                s.Tick(i);
                if (i % 2 == 1) s.Send();
            }
            if (stream) Assert.True(s.Host.StreamTooLargeTotal > 0);
            return s.Transcript;
        }
        var off = Run(false);
        Assert.NotEmpty(off);
        Assert.Equal(off, Run(true));
    }

    // The editor reads every message and says how many ticks were too large to send.
    [Fact]
    public void TheDebuggerTab_ReadsEveryMessage_AndSaysHowManyTicksWereTooLarge()
    {
        const int limit = 20_000;
        using var s = new Stream(limit);
        s.Payload.Chars = limit;
        for (int i = 0; i < 4; i++) s.Tick(i);
        s.Send();
        var tab = new EnhancedInputDebuggerTab();
        try
        {
            tab.Setup(null, 0);
            foreach (var m in s.Messages) Assert.True(tab.Receive(EnhancedInput.DebuggerCapture + ":frames", m));
            Assert.Equal(4, tab.Profiler.FrameCount);   // B's ticks
            Assert.Contains("4 dropped since profiling started, 4 of them too large to send", tab.StatusText, System.StringComparison.Ordinal);
        }
        finally { tab.Free(); }
    }

    private static string TabMessage(int dropped, int? tooLarge = null) =>
        "{\"frames\":[],\"dropped\":" + dropped + (tooLarge is { } t ? ",\"too_large\":" + t : "") + ",\"arrivals\":[]}";

    private static EnhancedInputDebuggerTab NewTab()
    {
        var tab = new EnhancedInputDebuggerTab();
        tab.Setup(null, 0);
        return tab;
    }

    // A send split into several messages: the drops go with its first message, and the later ones report none. The tab
    // still shows them (owner decision (k)).
    [Fact]
    public void TheDebuggerTab_KeepsTheDropsOfASplitSend_WhenItsLaterMessagesReportNone()
    {
        const int limit = 20_000;
        using var s = new Stream(limit);
        s.Payload.Chars = 1_500;   // a few frames a message: the send is split
        int ticks = EnhancedInput.MaxFramesPerMessage / 2 + 10;   // two frames a tick: 20 more than one send takes
        for (int i = 0; i < ticks; i++) s.Tick(i);
        s.Send();
        Assert.True(s.Messages.Count > 1, $"{s.Messages.Count} message(s)");
        var parsed = s.Parsed;
        Assert.Equal(20, (int)parsed[0]["dropped"]);
        Assert.All(parsed.Skip(1), m => Assert.Equal(0, (int)m["dropped"]));

        var tab = NewTab();
        try
        {
            foreach (var m in s.Messages) Assert.True(tab.Receive(EnhancedInput.DebuggerCapture + ":frames", m));
            Assert.Equal(EnhancedInput.MaxFramesPerMessage, tab.Profiler.FrameCount);
            Assert.Contains("(20 dropped since profiling started)", tab.StatusText, System.StringComparison.Ordinal);
        }
        finally { tab.Free(); }
    }

    // Several sends: their drops, and the ticks too large to send, add up, whatever message carried them.
    [Fact]
    public void TheDebuggerTab_AddsUpTheDropsOfEverySend()
    {
        var tab = NewTab();
        try
        {
            foreach (var m in new[] { TabMessage(3, 1), TabMessage(0), TabMessage(2), TabMessage(0), TabMessage(5, 4), TabMessage(0) })
                Assert.True(tab.Receive(EnhancedInput.DebuggerCapture + ":frames", m));
            Assert.Contains("(10 dropped since profiling started, 5 of them too large to send)", tab.StatusText, System.StringComparison.Ordinal);
        }
        finally { tab.Free(); }
    }

    // Profiling starting again, or a new run of the game, starts the counts from zero; until something is dropped again,
    // the status says nothing about drops.
    [Fact]
    public void TheDebuggerTab_StartsTheDropCountsAgain_WhenProfilingStartsAgain_OrTheGameRunsAgain()
    {
        var tab = NewTab();
        try
        {
            string Frames(string message)
            {
                Assert.True(tab.Receive(EnhancedInput.DebuggerCapture + ":frames", message));
                return tab.StatusText;
            }
            Assert.Contains("(7 dropped since profiling started, 2 of them too large to send)", Frames(TabMessage(7, 2)), System.StringComparison.Ordinal);

            tab.OnProfilingStarted();
            Assert.DoesNotContain("dropped", Frames(TabMessage(0)), System.StringComparison.Ordinal);
            Assert.Contains("(1 dropped since profiling started)", Frames(TabMessage(1)), System.StringComparison.Ordinal);

            tab.OnSessionStarted();
            Assert.DoesNotContain("dropped", Frames(TabMessage(0)), System.StringComparison.Ordinal);
        }
        finally { tab.Free(); }
    }

    // The real limit: a tick whose custom value makes its frame a little over it is not sent; one a little under it is,
    // and every message stays under the limit.
    [Fact]
    public void TheRealLimit_DropsAFrameOverIt_AndSendsOneUnderIt()
    {
        using var s = new Stream(EnhancedInput.MaxMessageChars);
        int FrameOfA(int chars)
        {
            s.Messages.Clear();
            s.Payload.Chars = chars;
            s.Tick(0);
            s.Send();
            var frame = s.Parsed.SelectMany(m => (JsonArray)m["frames"]).FirstOrDefault(f => (string)f["user"] == s.IdA);
            return frame?.ToJsonString().Length ?? -1;
        }
        // How many characters A's frame has for a value of n characters: fixed + n * writes (the frame writes the value
        // once for each place that shows it).
        int at1000 = FrameOfA(1_000), at2000 = FrameOfA(2_000);
        Assert.True(at1000 > 0 && at2000 > at1000);
        int writes = (at2000 - at1000) / 1_000, fixedPart = at1000 - 1_000 * writes;
        int budget = EnhancedInput.MaxMessageChars - 80;
        int under = FrameOfA((budget - fixedPart - 2_000) / writes);
        Assert.True(under > 0 && under <= budget, $"a frame of {under} characters is sent");
        AssertEveryMessageIsWholeAndUnder(s, EnhancedInput.MaxMessageChars);
        Assert.Equal(-1, FrameOfA((budget - fixedPart + 2_000) / writes + 1));
        Assert.Equal(1, s.Count("too_large"));
        AssertEveryMessageIsWholeAndUnder(s, EnhancedInput.MaxMessageChars);
    }
}
