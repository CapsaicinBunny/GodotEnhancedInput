using System.Text.Json.Nodes;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Diagnostics;

/// <summary>
/// The debugger's live profiler stream and a custom payload that cannot write itself (#158). This was the known-defect
/// reproduction from Step 7's probe (TmpStreamProbe), promoted unchanged once the defect was fixed: the failing frame is
/// refused and logged, the rest are sent, and the host's processing never throws.
/// </summary>
[Collection("Godot")]
public sealed class DebuggerStreamFaultTests
{
    private sealed class Flaky : ICustomInputPayload
    {
        public bool Fail;
        public string TypeId => "test.known_defect_flaky/v1";
        public JsonNode ToJson() => Fail ? throw new HostileExtensionException(nameof(ToJson)) : new JsonObject { ["ok"] = true };
        public Variant ToVariant() => Fail ? throw new HostileExtensionException(nameof(ToVariant)) : new Godot.Collections.Dictionary { ["ok"] = true };
    }

    // Step 7 owner decision 3: a project's payload that cannot give itself must not interrupt the runtime's processing;
    // a failed diagnostic frame may be refused by an existing diagnostic convention. While the debugger's live profiler
    // stream is on, a custom payload that cannot write itself (the stream writes frames as JSON, so its ToJson throws)
    // used to make the host's _Process throw each time a message was due, with the failing frame left queued so nothing
    // was sent until the payload recovered. Now the frame is refused (logged once, counted as dropped) and the rest go.
    [Fact]
    public void APayloadThatCannotGiveItself_DoesNotMakeTheLiveStreamThrowOutOfProcess()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Process };
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var glove = Make.Action("known_defect_glove", ActionValueKind.Custom);
            user.PushContext(Make.Context("C"));
            var payload = new Flaky();
            host.OnDebuggerMessage("profile_start", new Godot.Collections.Array { 60 });
            const ActionValueFlags Held = ActionValueFlags.Present | ActionValueFlags.Valid | ActionValueFlags.Actuated;
            user.Inject(glove, ActionValue.FromCustom(payload, Held));
            host._Process(0.2);
            payload.Fail = true;
            for (int i = 0; i < 3; i++)
            {
                user.Inject(glove, ActionValue.FromCustom(payload, Held));
                FluentActions.Invoking(() => host._Process(0.2)).Should().NotThrow("the stream's failure is the payload's, not the host's processing");
            }
            host.OnDebuggerMessage("profile_stop", new Godot.Collections.Array());
        }
        finally { OS.RemoveLogger(log); host.Free(); }
    }

    // The failing payload is logged once for its run of failures and once when it works again, as every failure outside
    // binding evaluation is (FaultRuns), not once per message.
    [Fact]
    public void APayloadThatCannotGiveItself_IsLoggedOnceWhileItFails_AndOnceWhenItWorksAgain()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Process };
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var glove = Make.Action("stream_fault_glove", ActionValueKind.Custom);
            user.PushContext(Make.Context("C"));
            var payload = new Flaky();
            host.OnDebuggerMessage("profile_start", new Godot.Collections.Array { 60 });
            const ActionValueFlags Held = ActionValueFlags.Present | ActionValueFlags.Valid | ActionValueFlags.Actuated;
            payload.Fail = true;
            for (int i = 0; i < 4; i++)
            {
                user.Inject(glove, ActionValue.FromCustom(payload, Held));
                host._Process(0.2);
            }
            host.StreamFaults.Logged.Should().Be(1, "a run of failures is logged once");
            payload.Fail = false;
            user.Inject(glove, ActionValue.FromCustom(payload, Held));
            host._Process(0.2);
            host.StreamFaults.Recoveries.Should().Be(1, "the frame is written again");
            host.OnDebuggerMessage("profile_stop", new Godot.Collections.Array());
        }
        finally { OS.RemoveLogger(log); host.Free(); }
    }
}
