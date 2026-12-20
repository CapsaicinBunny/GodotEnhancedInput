using System.Text.Json.Nodes;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// The optional "seq" of a recording's "cancel" entries (RecordedInput.Sequence): the cut-offs of one loss share a number
/// and a replay cuts them in one input event. Compatibility checks of the owner's Step 6 approval (decision 3): format 3
/// stays, recordings without it read and replay as before, independent cut-offs are never joined, the number leaks
/// nowhere, a malformed one is a malformed entry, and the size budget counts it.
/// </summary>
[Collection("Godot")]
public class RecordingLossGroupTests
{
    private static List<string> Record(InputPlayer player, params EnhancedInputAction[] actions)
    {
        var log = new List<string>();
        foreach (var action in actions)
            player.Bind(action, ActionEvents.Started | ActionEvents.Completed | ActionEvents.Canceled,
                e => log.Add($"{e.Action.Name}:{e.Event}{(e.Event == ActionEvents.Started ? "" : "/" + e.EndReason)}"));
        return log;
    }

    private static List<string> Replay(Func<Rig> build, InputRecording recording, params EnhancedInputAction[] actions)
    {
        using var rig = build();
        var log = Record(rig.Player, actions);
        rig.Player.StartReplay(recording);
        while (rig.Player.IsReplaying) rig.Player.Tick(Rig.Dt);
        return log;
    }

    // Ctrl+S held for the chord above; s and ctrl below. The keyboard is then given away (one loss).
    private static (Func<Rig> Build, InputRecording Recording, List<string> Live, EnhancedInputAction[] Actions) KeyboardLoss()
    {
        var ctrl = Make.Action("ctrl");
        var s = Make.Action("s");
        var save = Make.Action("save");
        Rig Build() => new Rig()
            .Add(Make.Context("Lower", Make.Bind(ctrl, InputSource.ForKey(Key.Ctrl)), Make.Bind(s, InputSource.ForKey(Key.S))), 0)
            .Add(Make.Context("Upper", Make.Bind(save, InputSource.WithModifiers(Key.S, Key.Ctrl))), 10);
        using var rig = Build();
        var actions = new[] { ctrl, s, save };
        var live = Record(rig.Player, actions);
        rig.Player.StartRecording("loss");
        rig.Press(Key.Ctrl).Tick();
        rig.Press(Key.S).Tick(2);
        rig.Player.Raw.ClearKeyboardMouse();
        rig.Tick(2);
        return (Build, rig.Player.StopRecording(), live, actions);
    }

    [Fact]
    public void ARecordingWithoutTheNumber_StillReads_AndCutsChannelByChannelAsBefore()
    {
        var (build, recording, live, actions) = KeyboardLoss();
        var root = JsonNode.Parse(recording.ToJson())!.AsObject();
        root["format"]!.GetValue<int>().Should().Be(3, "the field is optional: the format stays 3");
        int stripped = 0;
        foreach (var tick in root["ticks"]!.AsArray())
            if (tick?["in"] is JsonArray entries)
                foreach (var entry in entries)
                    if ((string)entry!["t"] == "cancel" && entry.AsObject().Remove("seq")) stripped++;
        stripped.Should().Be(2);

        var old = InputRecording.FromJson(root.ToJsonString());
        old.Should().NotBeNull();
        old.Ticks.SelectMany(t => t.Inputs).Where(i => i.Kind == RecordedInputKind.Cancel).Select(i => i.Sequence).Should().Equal(0u, 0u);

        // As before the number existed: each cut-off is its own input event, so the chord lets go of one key first
        // and the key it still holds starts its action below for an instant.
        var replayed = Replay(build, old, actions);
        replayed.Should().NotEqual(live);
        replayed.Should().Contain(e => e.EndsWith(":Started") && !e.StartsWith("save") && replayed.IndexOf(e) > replayed.IndexOf("save:Started"));
        replayed.Should().Contain("save:Canceled/DeviceReassigned");
    }

    [Fact]
    public void TwoLossesInOneTick_GetTwoNumbers_AndReplayAsTwoEvents()
    {
        // Pad 0 and pad 1 each hold A; the chord above needs both, each pad also has an action below. Pad 0 is lost,
        // then pad 1, in the same tick and at the same moment: two losses, never one.
        var a0 = Make.Action("a0");
        var a1 = Make.Action("a1");
        var both = Make.Action("both");
        var actions = new[] { a0, a1, both };
        Rig Build() => new Rig()
            .Add(Make.Context("Lower", Make.Bind(a0, InputSource.ForJoyButton(JoyButton.A, 0)), Make.Bind(a1, InputSource.ForJoyButton(JoyButton.B, 1))), 0)
            .Add(Make.Context("Upper", Make.Bind(both, InputSource.Composite(CompositeMode.WithModifiers,
                InputSource.ForJoyButton(JoyButton.A, 0), InputSource.ForJoyButton(JoyButton.B, 1)))), 10);
        List<string> live;
        InputRecording recording;
        using (var rig = Build())
        {
            live = Record(rig.Player, actions);
            rig.Player.StartRecording("two losses");
            rig.Player.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true, Device = 0 });
            rig.Tick();
            rig.Player.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.B, Pressed = true, Device = 1 });
            rig.Tick(2);
            rig.Player.Raw.ClearDevice(0);
            rig.Player.Raw.ClearDevice(1);
            rig.Tick(2);
            recording = rig.Player.StopRecording();
        }
        var cuts = recording.Ticks.SelectMany(t => t.Inputs).Where(i => i.Kind == RecordedInputKind.Cancel).ToList();
        cuts.Should().HaveCount(2);
        cuts.Select(c => c.Sequence).Should().OnlyContain(n => n != 0u).And.OnlyHaveUniqueItems("two losses are two numbers");

        Replay(Build, recording, actions).Should().Equal(live);
        Replay(Build, InputRecording.FromJson(recording.ToJson()), actions).Should().Equal(live);
    }

    [Fact]
    public void ACutOffOnItsOwn_HasNoNumber_AndNumbersNeverRepeatAcrossTicks()
    {
        // A virtual control cut on its own is no group: no number. Two pad losses in two ticks: two numbers.
        using var rig = new Rig().Add(Make.Context("C",
            Make.Bind(Make.Action("v"), InputSource.ForVirtual("v")),
            Make.Bind(Make.Action("p"), InputSource.ForJoyButton(JoyButton.A))), 0);
        rig.Player.StartRecording("numbers");
        rig.Player.SetVirtualControl("v", 1f);
        rig.Player.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true, Device = 0 });
        rig.Tick();
        rig.Player.Raw.Cancel(SourceKey.ForVirtual("v"), InputEndReason.Cleared);
        rig.Player.Raw.ClearDevice(0);
        rig.Tick();
        rig.Player.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true, Device = 0 });
        rig.Tick();
        rig.Player.Raw.ClearDevice(0);
        rig.Tick();
        var cuts = rig.Player.StopRecording().Ticks.SelectMany(t => t.Inputs).Where(i => i.Kind == RecordedInputKind.Cancel).ToList();

        cuts.Select(c => (c.ChannelKind, c.Sequence == 0)).Should().Equal((RawKind.Virtual, true), (RawKind.JoyButton, false), (RawKind.JoyButton, false));
        cuts[1].Sequence.Should().NotBe(cuts[2].Sequence);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("4294967296")]
    [InlineData("1.5")]
    [InlineData("\"7\"")]
    public void AMalformedNumber_IsAMalformedEntry_SkippedWithAWarning(string seq)
    {
        // As a malformed "seq" of any other entry: the entry is skipped with a warning and the rest loads.
        string text = "{\"format\":3,\"notes\":\"\",\"ticks\":[{\"dt\":0.02,\"in\":["
            + "{\"t\":\"cancel\",\"kind\":\"JoyButton\",\"code\":0,\"dev\":0,\"name\":null,\"why\":\"DeviceDisconnected\",\"seq\":" + seq + "},"
            + "{\"t\":\"cancel\",\"kind\":\"JoyButton\",\"code\":1,\"dev\":0,\"name\":null,\"why\":\"DeviceDisconnected\",\"seq\":3}]}]}";
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        InputRecording recording;
        try { recording = InputRecording.FromJson(text); }
        finally { OS.RemoveLogger(log); }

        recording.Should().NotBeNull();
        recording.Ticks.Single().Inputs.Select(i => (i.Code, i.Sequence)).Should().Equal((1L, 3u));
        log.Entries.Select(e => e.Message).Should().Contain(m => m.Contains("malformed recording entry was skipped"));
    }

    [Fact]
    public void TheSizeBudget_CountsTheNumber()
    {
        var cut = new RecordedInput
        {
            Kind = RecordedInputKind.Cancel, ChannelKind = RawKind.JoyAxis, Code = 5, Device = 3, Name = "n",
            Reason = InputEndReason.DeviceDisconnected, Sequence = uint.MaxValue,
        };
        var recording = new InputRecording();
        recording.Ticks.Add(new RecordedTick { Delta = 0.02, Inputs = { cut } });
        var entry = JsonNode.Parse(recording.ToJson())!["ticks"]![0]!["in"]![0]!.ToJsonString();
        entry.Should().Contain("\"seq\":4294967295");
        InputRecording.EntryBytesBound(cut).Should().BeGreaterThanOrEqualTo(System.Text.Encoding.UTF8.GetByteCount(entry));
        InputRecording.EntryBytesBound(cut).Should().BeGreaterThan(InputRecording.EntryBytesBound(new RecordedInput
        {
            Kind = RecordedInputKind.Cancel, ChannelKind = RawKind.JoyAxis, Code = 5, Device = 3, Name = "n", Reason = InputEndReason.DeviceDisconnected,
        }));
    }
}
