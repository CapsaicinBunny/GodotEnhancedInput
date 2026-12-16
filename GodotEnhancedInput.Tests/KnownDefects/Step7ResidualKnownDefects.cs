using System.Text.Json.Nodes;
using FluentAssertions;
using Godot;
using static GodotEnhancedInput.Tests.Pipeline.ExtensionFaultRecoveryTests;

namespace GodotEnhancedInput.Tests.KnownDefects;

/// <summary>
/// The two limitations Step 7 reproduced and left for Beta 1 (Step 7 final checks, sections 1 and 2; owner decision to
/// file them). The reproductions follow the Step 7 probes (TmpScheduleProbe, TmpStreamProbe), made deterministic.
/// See KnownDefects/README.md.
/// </summary>
[Collection("Godot")]
public sealed class Step7ResidualKnownDefects
{
    // Step 7 owner decision 1 (consumption ownership): a binding whose evaluation is refused keeps only the claims it held
    // before the failure and takes no new ones, so a fresh press is the lower action's own
    // (ExtensionFaultRecoveryTests.APolledPressWhileTheBindingAboveFails_IsTheLowerActionsOwn_WhicheverIsEvaluatedFirst).
    // It is not when all three hold: the input is a polled InputMap action, the upper binding fails from that press
    // itself, and the lower action also has a binding in the upper context placed before the failing one in the plan.
    // The lower action is evaluated before the claimant refuses and sees the press as claimed for that step; from then on
    // it reads as held all along, so a Pressed trigger misses the press (a Down trigger starts one tick late).
    [Fact(Explicit = true)]
    [Trait("KnownDefect", "#157")]
    public void APolledPress_TheBindingAboveFailsFrom_IsTheLowerActionsOwn_WhenTheLowerActionIsEvaluatedFirst()
    {
        const string polled = "known_defect_polled";
        if (!InputMap.HasAction(polled)) InputMap.AddAction(polled);
        var fire = Make.Action("fire");
        var menu = Make.Action("menu");
        using var rig = new Rig()
            .Add(Make.Context("game", Make.Bind(fire, InputSource.ForInputMapAction(polled), new PressedTrigger())), 0)
            .Add(Make.Context("menu", Make.Bind(fire, Key.K), Make.Bind(menu, InputSource.ForInputMapAction(polled), new FailingOnInput())), 10);
        rig.Player.PollInputMap = true;
        try
        {
            rig.Tick(4);
            Input.ActionPress(polled);
            rig.Tick();
            rig.Player.WasPressed(fire).Should().BeTrue("the press is fresh and the binding above, failing from it, takes no claim");
            rig.Player.WasTriggered(fire).Should().BeTrue("a Pressed trigger fires on the press");
        }
        finally { Input.ActionRelease(polled); }
    }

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
    // makes the host's _Process throw each time a message is due (every tick still runs first), and the failing frame
    // stays queued, so nothing is sent until the payload recovers.
    [Fact(Explicit = true)]
    [Trait("KnownDefect", "#158")]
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
}
