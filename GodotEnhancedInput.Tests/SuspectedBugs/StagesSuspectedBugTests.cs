using FluentAssertions;
using Godot;
using static GodotEnhancedInput.Tests.Core.CustomStageSafetyTests;

namespace GodotEnhancedInput.Tests.SuspectedBugs;

/// <summary>
/// Behaviour the custom-stage and source-path audit believes is wrong. Each test asserts what should happen and is
/// opt-in (<c>Explicit</c>), so the default suite stays green while the bug stands; run them with
/// <c>-- --explicit only --filter-class "*StagesSuspectedBugTests"</c>. Each comment says what is expected and what
/// happens instead. Remove the <c>Explicit</c> flag when the bug is fixed (or the test, if the behaviour is decided to
/// be the contract and documented).
/// </summary>
[Collection("Godot")]
public sealed class StagesSuspectedBugTests
{
    private const ActionEvents Every = ActionEvents.Started | ActionEvents.Ongoing | ActionEvents.Triggered | ActionEvents.Completed | ActionEvents.Canceled;

    // ------------------------------------------------------------------
    //  A stage that throws
    // ------------------------------------------------------------------

    /// <summary>
    /// Expected: one user's failing custom stage does not stop the host from ticking its other users (each user's input
    /// is its own; docs/api-tiers.md has no rule for a stage's exception, and nothing says one user's code may freeze
    /// another's input). Actual: <c>EnhancedInput.TickUsers</c> has no guard, so the exception leaves
    /// <c>Host.Tick</c> at the failing user and every user after it in the list is not ticked that frame (in a game,
    /// every frame the stage keeps throwing: the second player's input freezes).
    /// </summary>
    [Fact(Explicit = true)]
    public void AThrowingStage_OfOneUser_StillLetsTheOtherUsersTick()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var fire = Make.Action("sb_throw_users");
            var trigger = new ThrowingTrigger();
            var failing = host.CreateUser(InputRoute.Manual());
            var other = host.CreateUser(InputRoute.Manual());
            failing.PushContext(Make.Context("sb_throw_users", Make.Bind(fire, Key.F, trigger)));
            other.PushContext(Make.Context("sb_throw_users_other", Make.Bind(fire, Key.F)));
            host.Tick(Rig.Dt);
            failing.Feed(Rig.KeyEvent(Key.F, true));
            other.Feed(Rig.KeyEvent(Key.F, true));
            trigger.Armed = true;
            try { host.Tick(Rig.Dt); }
            catch (InvalidOperationException) { }   // reporting the failure (thrown or logged) is fine either way
            other.IsTriggered(fire).Should().BeTrue("the other user's own input was evaluated in the same frame");
        }
        finally { host.Free(); }
    }

    /// <summary>
    /// Expected: after a tick in which a custom modifier threw, the next tick raises the action's Started and Triggered
    /// once each for the one press. Actual: the next tick raises Started, Triggered, Started, Triggered, all at one
    /// timestamp and with no Completed or Canceled between: a second start of an action that never ended. (The tick
    /// that threw had counted itself, TickCount went up, but its delta never reached InputTime; nothing documents
    /// what a failing stage leaves behind.)
    /// </summary>
    [Fact(Explicit = true)]
    public void AfterAThrowingModifier_TheNextTick_StartsTheActionOnce()
    {
        var fire = Make.Action("sb_throw_modifier_events");
        var modifier = new ThrowingModifier();
        using var rig = new UserRig().Add(Make.Context("sb_throw_modifier_events", Make.Bind(fire, Key.F, modifier)));
        rig.Tick();
        var log = new List<ActionEvents>();
        rig.User.On(fire, Every, e => log.Add(e.Event));
        rig.User.Feed(Rig.KeyEvent(Key.F, true));
        modifier.Armed = true;
        try { rig.Tick(); }
        catch (InvalidOperationException) { }
        modifier.Armed = false;
        log.Clear();
        rig.Tick();
        log.Should().Equal(ActionEvents.Started, ActionEvents.Triggered);
    }

    /// <summary>The same as <see cref="AfterAThrowingModifier_TheNextTick_StartsTheActionOnce"/>, for a custom trigger.</summary>
    [Fact(Explicit = true)]
    public void AfterAThrowingTrigger_TheNextTick_StartsTheActionOnce()
    {
        var fire = Make.Action("sb_throw_trigger_events");
        var trigger = new ThrowingTrigger();
        using var rig = new UserRig().Add(Make.Context("sb_throw_trigger_events", Make.Bind(fire, Key.F, trigger)));
        rig.Tick();
        var log = new List<ActionEvents>();
        rig.User.On(fire, Every, e => log.Add(e.Event));
        rig.User.Feed(Rig.KeyEvent(Key.F, true));
        trigger.Armed = true;
        try { rig.Tick(); }
        catch (InvalidOperationException) { }
        trigger.Armed = false;
        log.Clear();
        rig.Tick();
        log.Should().Equal(ActionEvents.Started, ActionEvents.Triggered);
    }

    // ------------------------------------------------------------------
    //  Source paths: InputSourcePath.Format says it "round-trips through Parse" (Resources/InputSourcePath.cs:289)
    // ------------------------------------------------------------------

    private static InputSource RoundTrip(InputSource source) => InputSourcePath.Parse(InputSourcePath.Format(source));

    /// <summary>
    /// Expected: a key axis matched by key code or by label keeps its match through format and parse. Actual: Format
    /// writes <c>keys:a/d</c> for every match (Resources/InputSourcePath.cs:301-302; the grammar has no form for a
    /// logical or label key axis), so a <c>ForKeyAxis1D(D, A, KeyMatch.Logical)</c> comes back Physical.
    /// </summary>
    [Fact(Explicit = true)]
    public void AKeyAxis_ByKeyCodeOrLabel_RoundTripsItsMatch()
    {
        foreach (var match in new[] { KeyMatch.Logical, KeyMatch.Label })
        {
            RoundTrip(InputSource.ForKeyAxis1D(Key.D, Key.A, match)).KeyMatch.Should().Be(match);
            RoundTrip(InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D, match)).KeyMatch.Should().Be(match);
        }
    }

    /// <summary>
    /// Expected: a key Godot has no enum name for (a key code or label outside the named keys, such as 'é' 0xE9 on a
    /// French keyboard, or '€' 0x20AC) formats to a path that parses back. Actual: Format writes <c>keycode:233</c>
    /// (Resources/InputSourcePath.cs:300, the enum's ToString of an unnamed value), and Parse refuses it ("unknown Key
    /// '233'", Resources/InputSourcePath.cs:282); a key captured for rebinding by key code or label on such a keyboard
    /// has no path (the editor's path field and tools that print paths show text that cannot be typed back).
    /// </summary>
    [Fact(Explicit = true)]
    public void AKeyWithoutAnEnumName_RoundTrips()
    {
        var captured = InputSource.FromEvent(new InputEventKey { Keycode = (Key)0xE9, KeyLabel = (Key)0xE9, PhysicalKeycode = Key.Key2, Pressed = true }, KeyMatch.Logical);
        (captured.Kind, captured.Key).Should().Be((SourceKind.Key, (Key)0xE9), "capture by key code keeps the unnamed key");
        foreach (var key in new[] { (Key)0xE9, (Key)0x20AC })
            foreach (var match in new[] { KeyMatch.Logical, KeyMatch.Label })
            {
                string path = InputSourcePath.Format(InputSource.ForKey(key, match));
                var back = InputSourcePath.TryParse(path);
                back.Should().NotBeNull($"'{path}' was written by Format");
                (back.Key, back.KeyMatch).Should().Be((key, match));
            }
    }

    /// <summary>
    /// Expected: a backend device type that ends in a digit (a project's own "ps5" or "hotas2") round-trips: the path
    /// of <c>ForDeviceControl("ps5", "trigger")</c> (any device) names that type. Actual: Format writes
    /// <c>@ps5:trigger</c> (Resources/InputSourcePath.cs:331), and Parse reads the trailing digits as the device index
    /// (SplitIndex, Resources/InputSourcePath.cs:256): type "ps", device 5. Nothing documents that a type may not end
    /// in a digit, and nothing refuses one.
    /// </summary>
    [Fact(Explicit = true)]
    public void ADeviceTypeEndingInADigit_RoundTrips()
    {
        var back = RoundTrip(InputSource.ForDeviceControl("ps5", "trigger"));
        (back.DeviceType, back.Device).Should().Be(("ps5", SourceKey.AnyDevice));
    }

    /// <summary>
    /// Expected: the path <c>@Pedals:gas</c> names the control a backend reports as device type "Pedals", like
    /// <c>ForDeviceControl("Pedals", "gas")</c> does. Actual: Parse lower-cases the whole head, device type included
    /// (Resources/InputSourcePath.cs:144), while the runtime matches device types case-sensitively (the key is the
    /// string "type/control", Runtime/SourceKey.cs:148-149), so the parsed binding reads nothing, and Format of the
    /// factory's source writes a path that names another device type. (Either side could change: lower-casing in the
    /// factory and the backend registry would also make this pass, as long as both bindings read the device.)
    /// </summary>
    [Fact(Explicit = true)]
    public void APathsDeviceType_NamesTheSameControlAsTheFactory()
    {
        var byPath = Make.Action("sb_case_path", ActionValueKind.Axis1D);
        var byCode = Make.Action("sb_case_code", ActionValueKind.Axis1D);
        using var tester = new InputTester();
        tester.User.PushContext(Make.Context("sb_case",
            Make.Bind(byPath, InputSourcePath.Parse("@Pedals:gas")), Make.Bind(byCode, InputSource.ForDeviceControl("Pedals", "gas"))));
        var pedals = tester.AddDevice("Pedals", "Case Pedals", "case-pedals");
        tester.SetControl(pedals, "gas", 0.5f).Tick();
        tester.User.Read<float>(byCode).Should().BeApproximately(0.5f, 1e-6f, "the factory's source reads the device");
        tester.User.Read<float>(byPath).Should().BeApproximately(0.5f, 1e-6f, "the path names the same control");
    }

    /// <summary>
    /// Expected: a held modifier on "the strongest of" two keys (Ctrl + (S or D)), which the editor and code can build,
    /// formats to a path that parses to the same tree. Actual: Format writes <c>key:ctrl + key:s | key:d</c>
    /// (Resources/InputSourcePath.cs:340, 348: parts are joined without grouping), which parses as (Ctrl + S) or D:
    /// D alone fires the binding. The grammar has no grouping for plain expressions, and Format does not refuse or
    /// flatten the tree.
    /// </summary>
    [Fact(Explicit = true)]
    public void AStrongestOf_InsideHeldModifiers_RoundTrips()
    {
        var source = InputSource.Composite(CompositeMode.WithModifiers, InputSource.ForKey(Key.Ctrl),
            InputSource.Composite(CompositeMode.AnyOf, InputSource.ForKey(Key.S), InputSource.ForKey(Key.D)));
        var back = RoundTrip(source);
        back.CompositeMode.Should().Be(CompositeMode.WithModifiers);
        back.Parts.Should().HaveCount(2);
        back.Parts[1].CompositeMode.Should().Be(CompositeMode.AnyOf);
    }

    /// <summary>
    /// Expected: a button or axis number that is not a number of one ("pad:button-1", "pad:axis-1") is refused like
    /// "pad:button" is. Actual: int.TryParse accepts the sign (Resources/InputSourcePath.cs:222-223; the device and
    /// touchpad indices use NumberStyles.None and refuse it), ForJoyButtonIndex(-1) means "no raw index", and the path
    /// silently names the default control: <c>pad:button-1</c> is the A button, <c>pad:axis-1</c> the left X axis.
    /// </summary>
    [Theory(Explicit = true)]
    [InlineData("pad:button-1")]
    [InlineData("pad:axis-1")]
    [InlineData("pad2:button-5")]
    public void ANegativeButtonOrAxisNumber_IsRefused(string path)
        => InputSourcePath.TryParse(path).Should().BeNull();

    /// <summary>
    /// Expected: a backend control path without a device type ("@:x", "@1:x") is refused, like "key:" without a
    /// control. Actual: it parses to a DeviceControl with an empty type (Resources/InputSourcePath.cs:148-152 check
    /// only that the head is not empty).
    /// </summary>
    [Theory(Explicit = true)]
    [InlineData("@:x")]
    [InlineData("@1:x")]
    public void ABackendControl_WithoutADeviceType_IsRefused(string path)
        => InputSourcePath.TryParse(path).Should().BeNull();

    /// <summary>
    /// Expected: a name in a path (device type, control, virtual control, InputMap action) holding a parenthesis is
    /// refused, or formats to a path that parses back to the same. Actual: an unbalanced parenthesis inside a name is
    /// accepted ("pose(@xr:ai()"; names are taken as written after the first ':',
    /// Resources/InputSourcePath.cs:145) and the canonical form of what it parsed to parses to something else (found
    /// by the seeded fuzz in InputSourcePathGrammarTests). A name with a balanced or trailing parenthesis ("virtual:a)",
    /// "@x):aim") is accepted too but does round-trip.
    /// </summary>
    [Theory(Explicit = true)]
    [InlineData("pose(@xr:ai()")]
    [InlineData("pose(@xaxis1d(r:aim)")]
    public void ANameWithAParenthesis_IsRefusedOrRoundTrips(string path)
    {
        var source = InputSourcePath.TryParse(path);
        if (source == null) return;   // refused: the fix this test accepts
        string canonical = InputSourcePath.Format(source);
        var again = InputSourcePath.TryParse(canonical);
        again.Should().NotBeNull($"'{path}' was accepted, so its canonical form '{canonical}' must parse");
        InputSourcePath.Format(again).Should().Be(canonical);
    }

    /// <summary>
    /// Expected: a virtual control or InputMap action whose name holds a spaced operator (" | ", " + ") or outer spaces
    /// round-trips, or the factory refuses the name. Actual: Format writes the name as it is
    /// (Resources/InputSourcePath.cs:329-330), so <c>virtual:a | b</c> does not parse ("'b' is not a source path"), and
    /// <c>virtual: pad </c> parses back as "pad" (the control is trimmed, Resources/InputSourcePath.cs:145).
    /// </summary>
    [Theory(Explicit = true)]
    [InlineData("a | b")]
    [InlineData("a + b")]
    [InlineData(" pad ")]
    public void ANameWithOperatorsOrOuterSpaces_RoundTrips(string name)
    {
        var byVirtual = InputSourcePath.TryParse(InputSourcePath.Format(InputSource.ForVirtual(name)));
        byVirtual.Should().NotBeNull();
        (byVirtual.Kind, byVirtual.VirtualName).Should().Be((SourceKind.Virtual, name));
        var byInputMap = InputSourcePath.TryParse(InputSourcePath.Format(InputSource.ForInputMapAction(name)));
        byInputMap.Should().NotBeNull();
        (byInputMap.Kind, byInputMap.InputMapAction).Should().Be((SourceKind.InputMapAction, name));
    }
}
