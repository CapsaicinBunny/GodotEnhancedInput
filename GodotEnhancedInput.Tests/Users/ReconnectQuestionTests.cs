using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// The question about a doubtful pad (api-proposal.md §2.1, §2.2 rule 5), as things change while it is open. Its
/// candidates are the open users whose routes claim, now, a missing pad of its model: a candidate that closes, drops the
/// claim or has it transferred away is no candidate any more, and the user the claim went to is. Resolving a waiting pad
/// (Ask) and correcting where a pad went on its own (Automatic) are two cases; answering closes the question.
/// </summary>
[Collection("Godot")]
public sealed class ReconnectQuestionTests
{
    private const string SameModel = "030000005e040000120b000000000000";

    private sealed class Pads : IDisposable
    {
        public readonly EnhancedInput Host = new() { TickMode = TickMode.Manual };
        public readonly InputDeviceInfo First, Second;
        public readonly InputUser A, B;

        public Pads(ReconnectPolicy policy)
        {
            Host.ReconnectWithoutSerial = policy;
            Host.NotifyJoypadConnection(0, true, SameModel, "", "Pad");
            Host.NotifyJoypadConnection(1, true, SameModel, "", "Pad");
            First = Host.GetJoypadDevice(0);
            Second = Host.GetJoypadDevice(1);
            A = Host.CreateUser(InputRoute.ForDevices(First), new InputUserOptions { Name = "a" });
            B = Host.CreateUser(InputRoute.ForDevices(Second), new InputUserOptions { Name = "b" });
            Host.NotifyJoypadConnection(0, false);   // a's pad is lost first
            Host.NotifyJoypadConnection(1, false);
        }

        public InputDeviceInfo Arrive(int index)
        {
            Host.NotifyJoypadConnection(index, true, SameModel, "", "Pad");
            return Host.GetJoypadDevice(index);
        }

        public void Dispose() => Host.Free();
    }

    [Fact]
    public void ACandidateThatCloses_IsNoCandidate()
    {
        using var p = new Pads(ReconnectPolicy.Ask);
        var arriving = p.Arrive(5);
        Assert.Equal(new[] { p.A, p.B }, p.Host.GetReconnectCandidates(arriving));
        p.A.Close();
        Assert.Equal(new[] { p.B }, p.Host.GetReconnectCandidates(arriving));
        Assert.False(p.Host.ResolveJoypadReconnect(arriving, p.A));
        Assert.True(p.Host.ResolveJoypadReconnect(arriving, p.B));
        Assert.Same(p.Second, p.Host.GetJoypadDevice(5));
        Assert.Empty(p.Host.GetReconnectCandidates(p.Second));   // answered: the question is closed
        Assert.False(p.Host.IsJoypadReconnectPending(p.Second));
        Assert.False(p.Host.IsJoypadReconnectCorrectable(p.Second));
    }

    [Fact]
    public void ACandidateThatDropsItsClaim_IsNoCandidate()
    {
        using var p = new Pads(ReconnectPolicy.Ask);
        var arriving = p.Arrive(5);
        p.A.SetRoute(InputRoute.Manual());
        Assert.Equal(new[] { p.B }, p.Host.GetReconnectCandidates(arriving));
        Assert.False(p.Host.ResolveJoypadReconnect(arriving, p.A), "its route claims no missing pad any more");
        Assert.True(p.Host.IsJoypadReconnectPending(arriving));
    }

    [Fact]
    public void AMissingPadsClaimTransferred_MakesItsNewHolderTheCandidate()
    {
        using var p = new Pads(ReconnectPolicy.Ask);
        var c = p.Host.CreateUser(InputRoute.ForDevices(DeviceFilter.UnclaimedJoypads), new InputUserOptions { Name = "c" });
        var arriving = p.Arrive(5);
        p.Host.TransferDevice(p.First, c);   // a's missing pad is c's now
        Assert.Equal(new[] { c, p.B }, p.Host.GetReconnectCandidates(arriving));
        Assert.False(p.Host.ResolveJoypadReconnect(arriving, p.A));
        Assert.True(p.Host.ResolveJoypadReconnect(arriving, c));
        Assert.Same(p.First, p.Host.GetJoypadDevice(5));
        Assert.Equal(new[] { c }, p.Host.GetDeviceUsers(p.First));
    }

    [Fact]
    public void ASecondIdenticalPad_WhileTheFirstQuestionIsOpen_OnlyOffersWhatIsStillMissing()
    {
        using var p = new Pads(ReconnectPolicy.Ask);
        var first = p.Arrive(5);
        var second = p.Arrive(6);
        Assert.Equal(new[] { p.A, p.B }, p.Host.GetReconnectCandidates(first));
        Assert.Equal(new[] { p.A, p.B }, p.Host.GetReconnectCandidates(second));
        Assert.True(p.Host.ResolveJoypadReconnect(first, p.A));
        // a's pad is back: the other question is about b's only.
        Assert.Equal(new[] { p.B }, p.Host.GetReconnectCandidates(second));
        Assert.False(p.Host.ResolveJoypadReconnect(second, p.A));
        Assert.True(p.Host.ResolveJoypadReconnect(second, p.B));
        Assert.Same(p.Second, p.Host.GetJoypadDevice(6));
        Assert.True(p.A.HasDevices);
        Assert.True(p.B.HasDevices);
    }

    [Fact]
    public void Ask_WithNoHandler_ThePadWaits_AndCanStillBeResolved()
    {
        using var p = new Pads(ReconnectPolicy.Ask);   // nothing connected to JoypadReconnectAmbiguous: the host warns
        var arriving = p.Arrive(5);
        Assert.True(p.Host.IsJoypadReconnectPending(arriving));
        Assert.False(p.Host.IsJoypadReconnectCorrectable(arriving), "waiting is the other case");
        Assert.False(p.A.HasDevices);
        Assert.False(p.B.HasDevices);
        Assert.True(p.Host.ResolveJoypadReconnect(arriving, p.A));
        Assert.True(p.A.HasDevices);
    }

    [Fact]
    public void Automatic_WithNoOtherCandidateLeft_IsNotCorrectable()
    {
        using var p = new Pads(ReconnectPolicy.Automatic);
        var back = p.Arrive(5);
        Assert.True(p.Host.IsJoypadReconnectCorrectable(back));
        p.B.Close();
        Assert.Equal(new[] { p.A }, p.Host.GetReconnectCandidates(back));
        Assert.False(p.Host.IsJoypadReconnectCorrectable(back), "the only candidate left already has it");
    }

    private const string ListenerSource = """
        extends RefCounted
        func on_question(_device, _candidates, _chosen) -> void:
            pass
        """;

    [Fact]
    public void TheAskWarning_KnowsWhoListens()
    {
        using var p = new Pads(ReconnectPolicy.Ask);
        Assert.False(p.Host.HasReconnectListener());
        EnhancedInput.JoypadReconnectAmbiguousEventHandler handler = (_, _, _) => { };
        p.Host.JoypadReconnectAmbiguous += handler;
        Assert.True(p.Host.HasReconnectListener(), "a C# handler");
        p.Host.JoypadReconnectAmbiguous -= handler;
        Assert.False(p.Host.HasReconnectListener());
        var script = new GDScript { SourceCode = ListenerSource };
        Assert.Equal(Error.Ok, script.Reload());
        var runner = new RefCounted();
        runner.SetScript(script);
        var callable = new Callable(runner, "on_question");
        p.Host.Connect(EnhancedInput.SignalName.JoypadReconnectAmbiguous, callable);
        Assert.True(p.Host.HasReconnectListener(), "a script connection");
        p.Host.Disconnect(EnhancedInput.SignalName.JoypadReconnectAmbiguous, callable);
        Assert.False(p.Host.HasReconnectListener());
        runner.Dispose();
    }

    [Fact]
    public void Automatic_GoesToTheFirstLost_AndCanBeCorrectedOnce()
    {
        using var p = new Pads(ReconnectPolicy.Automatic);
        var back = p.Arrive(5);
        Assert.Same(p.First, back);
        Assert.False(p.Host.IsJoypadReconnectPending(back));
        Assert.True(p.Host.IsJoypadReconnectCorrectable(back));
        Assert.Equal(new[] { p.A, p.B }, p.Host.GetReconnectCandidates(back));
        Assert.True(p.Host.ResolveJoypadReconnect(back, p.B));
        Assert.Same(p.Second, p.Host.GetJoypadDevice(5));
        Assert.False(p.Host.IsJoypadReconnectCorrectable(p.Second), "corrected once: the question is closed");
        Assert.Empty(p.Host.GetReconnectCandidates(p.Second));
        Assert.False(p.Host.ResolveJoypadReconnect(p.Second, p.A));
    }
}
