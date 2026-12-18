using System.Text.Json.Nodes;
using Godot;

namespace GodotEnhancedInput.Tests.Diagnostics;

/// <summary>
/// Showing a value never runs into its custom payload's failure: a payload whose <see cref="ICustomInputPayload.TypeId"/>
/// throws is shown by its class name and what was thrown, in <see cref="ActionValue.ToString"/>, the profiler's
/// <see cref="InputProfiler.FormatSample"/> and <see cref="InputProfiler.Describe"/>, the user's state description and
/// the debug overlay's event history, and the events the overlay watches reach every other subscriber.
/// </summary>
[Collection("Godot")]
public sealed class PayloadDisplayTests
{
    private sealed class ThrowingTypeId : ICustomInputPayload
    {
        public string TypeId => throw new HostileExtensionException(nameof(TypeId));
        public JsonNode ToJson() => new JsonObject();
        public Variant ToVariant() => 1;
    }

    private sealed class Named : ICustomInputPayload
    {
        public string TypeId => "test.display/v1";
        public JsonNode ToJson() => new JsonObject();
        public Variant ToVariant() => 1;
    }

    private const ActionValueFlags Held = ActionValueFlags.Present | ActionValueFlags.Valid | ActionValueFlags.Actuated;
    private const string Shown = "ThrowingTypeId (its TypeId threw HostileExtensionException)";

    [Fact]
    public void AValueAndASample_AreShown_WhenTheirPayloadsTypeIdThrows()
    {
        var value = ActionValue.FromCustom(new ThrowingTypeId(), Held, new Vector4(0.5f, 0, 0, 0));
        string text = null;
        Assert.Null(Record.Exception(() => text = value.ToString()));
        Assert.Equal($"custom {Shown} (0.5, 0, 0, 0)", text);
        string sample = null;
        Assert.Null(Record.Exception(() => sample = InputProfiler.FormatSample(value)));
        Assert.Contains($"type={Shown}", sample, System.StringComparison.Ordinal);
        // Unchanged for a payload that names itself.
        Assert.Equal("custom test.display/v1 (0.5, 0, 0, 0)", ActionValue.FromCustom(new Named(), Held, new Vector4(0.5f, 0, 0, 0)).ToString());
        Assert.Contains("type=test.display/v1 ", InputProfiler.FormatSample(ActionValue.FromCustom(new Named(), Held)), System.StringComparison.Ordinal);
    }

    [Fact]
    public void TheProfilerTheStateAndTheOverlay_ShowAValue_WhosePayloadsTypeIdThrows_AndOtherSubscribersGetEveryEvent()
    {
        var held = Make.Action("display_held", ActionValueKind.Custom);
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(held, InputSource.ForVirtual("held"))));
        var overlay = new InputDebugOverlay { User = rig.User, OnlyActiveActions = false };
        try
        {
            var seen = new List<ActionEvents>();
            overlay.Refresh();   // the overlay watches the user's events from here
            rig.User.ActionEvent += e => seen.Add(e.Event);
            rig.User.Diagnostics.StartProfiling().IncludeIdle = true;
            var value = ActionValue.FromCustom(new ThrowingTypeId(), Held);
            rig.User.Inject(held, value);
            Assert.Null(Record.Exception(() => rig.Tick()));
            Assert.Contains(ActionEvents.Started, seen);
            Assert.Contains(ActionEvents.Triggered, seen);

            var action = rig.User.Diagnostics.Profiler.Frames.Last().Actions.Single(a => a.Action == "display_held");
            string described = null;
            Assert.Null(Record.Exception(() => described = InputProfiler.Describe(action)));
            Assert.Contains(Shown, described, System.StringComparison.Ordinal);

            Assert.Null(Record.Exception(() => overlay.Refresh()));
            Assert.Contains(overlay.History, l => l.Contains("display_held", System.StringComparison.Ordinal) && l.Contains(Shown, System.StringComparison.Ordinal));
            Assert.Null(Record.Exception(() => rig.User.Diagnostics.DescribeState(false)));
        }
        finally { overlay.Free(); }
    }
}
