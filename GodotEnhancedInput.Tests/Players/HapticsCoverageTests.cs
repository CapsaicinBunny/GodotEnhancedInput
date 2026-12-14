using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Players;

/// <summary>
/// HAP-1, HAP-2, HAP-3, DEV-4: effect sampling at its edges, the ready-made patterns, argument clamping, blending,
/// per-device stops, the strength settings, handheld vibration, trigger motors, adaptive trigger resistance and force
/// feedback, and a failing driver's stop retried.
/// </summary>
[Collection("Godot")]
public class HapticsCoverageTests
{
    private sealed class Output : IHapticsOutput, IAdaptiveTriggerOutput, IForceFeedbackOutput
    {
        public readonly List<string> Log = new();
        public float LastSeconds;
        public int FailStops;
        public void StartJoypad(int device, float weak, float strong, float seconds)
        {
            LastSeconds = seconds;
            Log.Add($"start {device} {weak:0.###} {strong:0.###}");
        }
        public void StopJoypad(int device)
        {
            if (FailStops > 0) { FailStops--; throw new System.InvalidOperationException("driver busy"); }
            Log.Add($"stop {device}");
        }
        public void SetJoypadLight(int device, Color color) => Log.Add($"light {device} {color.ToHtml(false)}");
        public void VibrateHandheld(int milliseconds, float amplitude) => Log.Add($"handheld {milliseconds} {amplitude:0.###}");
        public void StartTriggers(int device, float left, float right, float seconds) => Log.Add($"triggers {device} {left:0.###} {right:0.###}");
        public void SetTriggerResistance(int device, TriggerSide side, TriggerResistance r) => Log.Add($"resist {device} {side} {r.Mode} {r.Strength:0.###}");
        public void SetForceFeedback(int device, ForceFeedback f) => Log.Add($"force {device} {f.Constant:0.###} {f.Spring:0.###} {f.Center:0.###}");
    }

    private static (Rig Rig, Output Out) Pads(params int[] pads)
    {
        var rig = new Rig();
        var output = new Output();
        rig.Player.HapticsOutput = output;
        rig.Player.AcceptTouch = false;
        foreach (var pad in pads) rig.Player.JoypadDevices.Add(pad);
        return (rig, output);
    }

    // An open-ended effect at full strength from its first moment (Engine fades in, so it commands nothing at once).
    private static HapticEffect Hum(float strength = 0.5f) => new() { Weak = strength, Strong = strength, Duration = 0f, Handheld = false };

    // ------------------------------------------------------------------
    //  Sampling
    // ------------------------------------------------------------------

    [Fact]
    public void Sample_BeforeTheStart_IsSilent_AndNotDone()
    {
        var effect = new HapticEffect { Duration = 0.2f };
        effect.Sample(-0.01, out bool done).Should().Be(0f);
        done.Should().BeFalse();
        effect.Sample(0, out done).Should().Be(1f);
        done.Should().BeFalse();
    }

    [Fact]
    public void Sample_ASinglePulse_EndsExactlyAtItsDuration()
    {
        var effect = new HapticEffect { Duration = 0.25f, Gap = 0.125f };
        effect.Sample(0.249, out bool done).Should().Be(1f);
        done.Should().BeFalse();
        effect.Sample(0.25, out done).Should().Be(0f);
        done.Should().BeTrue("the last pulse is over; its gap is not waited for");
        effect.TotalSeconds.Should().Be(0.25, "no gap after the last pulse");
    }

    [Fact]
    public void Sample_AttackRampsUp_AndReleaseRampsDown()
    {
        var effect = new HapticEffect { Duration = 1f, Attack = 0.2f, Release = 0.4f };
        effect.Sample(0.1, out _).Should().BeApproximately(0.5f, 1e-5f);
        effect.Sample(0.2, out _).Should().Be(1f);
        effect.Sample(0.6, out _).Should().BeApproximately(1f, 1e-5f, "the release starts at duration minus release");
        effect.Sample(0.8, out _).Should().BeApproximately(0.5f, 1e-5f);
        effect.Sample(0.9, out _).Should().BeApproximately(0.25f, 1e-5f);
    }

    [Fact]
    public void Sample_AnOpenEndedEffect_NeverEnds_AndOnlyItsAttackShapesIt()
    {
        var effect = new HapticEffect { Duration = 0f, Attack = 0.5f, Release = 0.3f, Repeats = 3 };
        effect.TotalSeconds.Should().Be(0.0, "0: until stopped");
        effect.Sample(0.25, out bool done).Should().BeApproximately(0.5f, 1e-5f);
        effect.Sample(1000, out done).Should().Be(1f, "no release without an end");
        done.Should().BeFalse();
        effect.Envelope = new Curve();
        effect.Envelope.AddPoint(new Vector2(0, 0));
        effect.Sample(1000, out _).Should().Be(1f, "an envelope spans a duration: an open-ended effect has none");
    }

    [Fact]
    public void Sample_TheEnvelope_MultipliesIn_ClampedToZeroToOne()
    {
        var curve = new Curve { MinValue = -1f, MaxValue = 2f };
        curve.AddPoint(new Vector2(0f, 0f));
        curve.AddPoint(new Vector2(0.5f, 2f));
        curve.AddPoint(new Vector2(1f, -1f));
        var effect = new HapticEffect { Duration = 1f, Envelope = curve };
        effect.Sample(0.0, out _).Should().Be(0f);
        effect.Sample(0.5, out _).Should().Be(1f, "over 1 is clamped");
        effect.Sample(0.999, out _).Should().Be(0f, "under 0 is clamped");
    }

    [Fact]
    public void Sample_RepeatsAndLoop_FollowPulsesAndGaps()
    {
        var effect = new HapticEffect { Duration = 0.1f, Gap = 0.05f, Repeats = 2 };
        effect.TotalSeconds.Should().BeApproximately(0.4, 1e-6);
        effect.Sample(0.12, out bool done).Should().Be(0f, "the first gap");
        done.Should().BeFalse();
        effect.Sample(0.16, out _).Should().Be(1f, "the second pulse");
        effect.Sample(0.32, out _).Should().Be(1f, "the third pulse");
        effect.Sample(0.41, out done).Should().Be(0f);
        done.Should().BeTrue();

        effect.Sample(10.17, loop: true, out done).Should().Be(0f, "a loop has its gaps");
        done.Should().BeFalse();
        effect.Sample(10.08, loop: true, out done).Should().Be(1f);
        done.Should().BeFalse("a loop never ends");
        effect.Loop = true;
        effect.Sample(10.08, out done).Should().Be(1f, "Loop on the effect itself");
        done.Should().BeFalse();
    }

    [Fact]
    public void ReadyMadePatterns_HaveTheirDocumentedShape()
    {
        var tap = HapticEffect.Tap();
        (tap.Weak, tap.Strong, tap.Duration, tap.Handheld).Should().Be((0.25f, 0f, 0.03f, false));
        var heartbeat = HapticEffect.Heartbeat();
        heartbeat.Repeats.Should().Be(1, "two beats");
        heartbeat.TotalSeconds.Should().BeApproximately(0.32, 1e-6);
        var engine = HapticEffect.Engine(0.5f);
        (engine.Weak, engine.Strong, engine.Duration).Should().Be((0.3f, 0.5f, 0f));
        engine.TotalSeconds.Should().Be(0.0, "an engine runs until stopped");
        var constant = HapticEffect.Constant(0.2f, 0.7f, 1.5f);
        (constant.Weak, constant.Strong, constant.Duration, constant.Attack, constant.Release, constant.Handheld).Should().Be((0.2f, 0.7f, 1.5f, 0f, 0f, false));
        constant.Sample(1.49, out _).Should().Be(1f, "constant: no ramps");
        HapticEffect.Explosion().Sample(0.79, out _).Should().BeLessThan(0.05f, "an explosion fades out");
        HapticEffect.Thud().Strong.Should().Be(1f);
    }

    // ------------------------------------------------------------------
    //  Strengths and their limits
    // ------------------------------------------------------------------

    [Fact]
    public void ResistanceAndForceScaling_KeepWhatIsNotAStrength()
    {
        var weapon = TriggerResistance.Weapon(0.2f, 0.6f, 0.8f);
        var half = weapon.Scaled(0.5f);
        (half.Mode, half.Start, half.End, half.Strength).Should().Be((TriggerResistanceMode.Weapon, 0.2f, 0.6f, 0.4f));
        weapon.Scaled(0f).Mode.Should().Be(TriggerResistanceMode.Off, "no strength left: off");
        TriggerResistance.Feedback(0.3f, 0.5f).End.Should().Be(1f);
        var vibration = TriggerResistance.Vibration(0.1f, 0.5f, 40f);
        (vibration.Mode, vibration.Frequency).Should().Be((TriggerResistanceMode.Vibration, 40f));
        TriggerResistance.Off.Mode.Should().Be(TriggerResistanceMode.Off);

        var force = new ForceFeedback { Constant = 0.5f, Spring = 0.4f, Damper = 0.2f, Friction = 0.1f, Center = -0.3f, Jolt = 0.6f };
        var scaled = force.Scaled(0.5f);
        (scaled.Constant, scaled.Spring, scaled.Damper, scaled.Friction, scaled.Jolt).Should().Be((0.25f, 0.2f, 0.1f, 0.05f, 0.3f));
        scaled.Center.Should().Be(-0.3f, "where the spring pulls to is a place, not a strength");
        var centering = ForceFeedback.Centering();
        (centering.Spring, centering.Damper, centering.Constant).Should().Be((0.5f, 0.2f, 0f));
        ForceFeedback.None.Should().Be(default(ForceFeedback));
    }

    [Fact]
    public void Rumble_ClampsItsMotorStrengths()
    {
        var (rig, output) = Pads(1);
        using (rig)
        {
            var handle = rig.Player.Rumble(2f, -1f, 0.5f);
            output.Log.Should().Equal("start 1 1 0");
            handle.Effect.Weak.Should().Be(1f);
            handle.Effect.Strong.Should().Be(0f);
        }
    }

    [Fact]
    public void PlayHaptic_ClampsItsStrength_AndANullEffectPlaysNothing()
    {
        var (rig, output) = Pads(1);
        using (rig)
        {
            rig.Player.PlayHaptic(null).Should().BeNull();
            rig.Player.PlayingHaptics.Should().BeEmpty();

            var loud = rig.Player.PlayHaptic(HapticEffect.Constant(0.5f, 0.5f, 1f), strength: 3f);
            loud.Strength.Should().Be(1f);
            output.Log.Should().Equal("start 1 0.5 0.5");
            rig.Player.StopAllHaptics();

            output.Log.Clear();
            var silent = rig.Player.PlayHaptic(HapticEffect.Constant(0.5f, 0.5f, 1f), strength: -1f);
            silent.Strength.Should().Be(0f);
            silent.IsPlaying.Should().BeTrue("it plays, at nothing");
            output.Log.Should().BeEmpty("a strength of 0 commands no motor");

            silent.Strength = 0.4f;
            rig.Tick();
            output.Log.Should().Equal(new[] { "start 1 0.2 0.2" }, "the strength can change while it plays");
        }
    }

    [Fact]
    public void Haptics_PlayOn_NeedsAnOwnedBackendDevice()
    {
        var (rig, _) = Pads(1);
        using (rig)
        {
            rig.Player.PlayHapticOn(null, HapticEffect.Click()).Should().BeNull();
            rig.Player.PlayHapticOn("", HapticEffect.Click()).Should().BeNull();
            rig.Player.OwnedCustomDevices.Add("xr:1");
            rig.Player.PlayHapticOn("xr:1", null).Should().BeNull();
            var handle = rig.Player.PlayHapticOn("xr:1", HapticEffect.Click(), strength: 7f);
            handle.Should().NotBeNull();
            (handle.DeviceId, handle.Pad, handle.Strength).Should().Be(("xr:1", SourceKey.AnyDevice, 1f));
        }
    }

    [Fact]
    public void VibrationStrength_IsLimitedToZeroToOne()
    {
        var (rig, output) = Pads(1);
        using (rig)
        {
            rig.Player.Profile.SetSetting("vibration_strength", 5.0);
            rig.Player.Rumble(0.5f, 0.4f, 1f);
            output.Log.Should().Equal(new[] { "start 1 0.5 0.4" }, "over 1 does not amplify");

            output.Log.Clear();
            rig.Player.Profile.SetSetting("vibration_strength", -2.0);
            rig.Tick();
            output.Log.Should().Equal("stop 1");
        }
    }

    [Fact]
    public void Blend_Add_SumsPerMotor_ClampedToOne()
    {
        var (rig, output) = Pads(1);
        using (rig)
        {
            rig.Player.PlayHaptic(new HapticEffect { Weak = 0.3f, Strong = 0.7f, Duration = 0f, Blend = HapticBlend.Add });
            rig.Player.PlayHaptic(new HapticEffect { Weak = 0.2f, Strong = 0.6f, Duration = 0f, Blend = HapticBlend.Add });
            output.Log.Should().EndWith("start 1 0.5 1");
        }
    }

    [Fact]
    public void Blend_Override_OnlySilencesLowerPriorities_AndEqualPrioritiesStillMix()
    {
        var (rig, output) = Pads(1);
        using (rig)
        {
            rig.Player.PlayHaptic(new HapticEffect { Weak = 0.9f, Strong = 0.9f, Duration = 0f, Priority = 5 });
            rig.Player.PlayHaptic(new HapticEffect { Weak = 0.1f, Strong = 0.2f, Duration = 0f, Priority = 5, Blend = HapticBlend.Override });
            output.Log.Should().EndWith("start 1 0.9 0.9", "an override does not silence its own priority");

            output.Log.Clear();
            rig.Player.PlayHaptic(new HapticEffect { Weak = 0.3f, Strong = 0.3f, Duration = 0f, Priority = 6, Blend = HapticBlend.Override });
            output.Log.Should().Equal("start 1 0.3 0.3");
        }
    }

    [Fact]
    public void StopRumble_ForOnePad_LeavesItOutOfEffectsForAll_AndTheyGoOnElsewhere()
    {
        var (rig, output) = Pads(1, 2);
        using (rig)
        {
            var everywhere = rig.Player.PlayHaptic(Hum());
            var onTwo = rig.Player.Rumble(0.1f, 0.1f, 0f, device: 2);
            output.Log.Clear();

            rig.Player.StopRumble(2);
            onTwo.IsPlaying.Should().BeFalse("aimed at pad 2");
            everywhere.IsPlaying.Should().BeTrue("still playing on pad 1");
            output.Log.Should().NotBeEmpty().And.OnlyContain(s => s == "stop 2", "only pad 2 stops");

            output.Log.Clear();
            rig.TickFor(0.5);
            output.Log.Should().NotContain(s => s.StartsWith("start 2"), "pad 2 is left out from now on");
            output.Log.Should().Contain(s => s.StartsWith("start 1"));

            output.Log.Clear();
            rig.Player.StopRumble();
            everywhere.IsPlaying.Should().BeFalse();
            output.Log.Should().Contain("stop 1");
        }
    }

    [Fact]
    public void StopRumble_OnAPadThatIsNotThePlayers_DoesNothing()
    {
        var (rig, output) = Pads(1);
        using (rig)
        {
            var handle = rig.Player.PlayHaptic(Hum());
            output.Log.Clear();
            rig.Player.StopRumble(9);
            output.Log.Should().BeEmpty();
            handle.IsPlaying.Should().BeTrue();
        }
    }

    [Fact]
    public void StopHaptic_ByEffect_StopsEveryInstance_AndUnknownHandlesAreIgnored()
    {
        var (rig, output) = Pads(1);
        using (rig)
        {
            var effect = HapticEffect.Engine(0.4f);
            var first = rig.Player.PlayHaptic(effect);
            var second = rig.Player.PlayHaptic(effect, device: 1);
            var other = rig.Player.PlayHaptic(HapticEffect.Engine(0.2f));
            rig.Player.StopHaptic(effect);
            (first.IsPlaying, second.IsPlaying, other.IsPlaying).Should().Be((false, false, true));
            rig.Player.PlayingHaptics.Should().Equal(other);

            rig.Player.StopHaptic((HapticHandle)null);
            rig.Player.StopHaptic(first);   // already stopped
            rig.Player.StopHaptic((HapticEffect)null);
            rig.Player.PlayingHaptics.Should().Equal(other);
        }
    }

    [Fact]
    public void MotorCommands_AreRepeated_AtTheRefreshInterval_AndLastLonger()
    {
        var (rig, output) = Pads(1);
        using (rig)
        {
            rig.Player.HapticRefreshSeconds = 0.1f;
            rig.Player.PlayHaptic(new HapticEffect { Weak = 0.5f, Strong = 0.5f, Duration = 0f });
            output.LastSeconds.Should().BeApproximately(0.25f, 1e-6f, "each command lasts 2.5 refreshes, so a stalled game stops the motors");
            output.Log.Clear();
            rig.Tick(5);   // 0.083 s: unchanged, not yet a refresh
            output.Log.Should().BeEmpty();
            rig.Tick(2);   // 0.117 s: one refresh
            output.Log.Should().Equal("start 1 0.5 0.5");

            foreach (var invalid in new[] { float.NaN, float.PositiveInfinity, 0f, -1f })
            {
                rig.Player.HapticRefreshSeconds = invalid;
                rig.Player.StopAllHaptics();
                rig.Player.PlayHaptic(new HapticEffect { Weak = 0.5f, Strong = 0.5f, Duration = 0f });
                output.LastSeconds.Should().BeApproximately(0.5f, 1e-6f, $"{invalid} uses the default 0.2 s");
            }
            rig.Player.HapticRefreshSeconds = 5f;
            rig.Player.StopAllHaptics();
            rig.Player.PlayHaptic(new HapticEffect { Weak = 0.5f, Strong = 0.5f, Duration = 0f });
            output.LastSeconds.Should().BeApproximately(2.5f, 1e-6f, "limited to 1 s");
        }
    }

    [Fact]
    public void SlowChanges_AreSentOnceTheyMoveEnough()
    {
        var (rig, output) = Pads(1);
        using (rig)
        {
            rig.Player.HapticRefreshSeconds = 1f;
            var handle = rig.Player.PlayHaptic(new HapticEffect { Weak = 1f, Strong = 1f, Duration = 0f }, strength: 0.5f);
            output.Log.Clear();
            handle.Strength = 0.51f;
            rig.Tick();
            output.Log.Should().BeEmpty("a change of 0.01 is not sent");
            handle.Strength = 0.53f;
            rig.Tick();
            output.Log.Should().Equal(new[] { "start 1 0.53 0.53" }, "compared with what was last sent, not the last tick");
        }
    }

    [Fact]
    public void TriggerMotors_AreCommanded_AndStoppedWithTheMotors()
    {
        var (rig, output) = Pads(1);
        using (rig)
        {
            var handle = rig.Player.PlayHaptic(new HapticEffect { Weak = 0f, Strong = 0f, TriggerLeft = 0.4f, TriggerRight = 1.5f, Duration = 0f });
            output.Log.Should().Equal("start 1 0 0", "triggers 1 0.4 1");
            output.Log.Clear();
            rig.Player.StopHaptic(handle);
            output.Log.Should().Equal("stop 1", "triggers 1 0 0");
        }
    }

    [Fact]
    public void Handheld_FollowsTouch_TheStrengthSetting_AndOnlyFiniteEffectsForAllDevices()
    {
        using var rig = new Rig();
        var output = new Output();
        rig.Player.HapticsOutput = output;

        rig.Player.AcceptTouch = false;
        rig.Player.VibrateHandheld(100);
        output.Log.Should().BeEmpty("the player does not use the touchscreen");

        rig.Player.AcceptTouch = true;
        rig.Player.VibrateHandheld(100);
        rig.Player.VibrateHandheld(100, 0.8f);
        rig.Player.VibrateHandheld(100, 3f);
        output.Log.Should().Equal("handheld 100 -1", "handheld 100 0.8", "handheld 100 1");

        output.Log.Clear();
        rig.Player.Profile.SetSetting("vibration_strength", 0.5);
        rig.Player.VibrateHandheld(100);
        rig.Player.VibrateHandheld(100, 0.8f);
        output.Log.Should().Equal("handheld 100 0.5", "handheld 100 0.4");

        output.Log.Clear();
        rig.Player.Profile.SetSetting("vibration_strength", 0.0);
        rig.Player.VibrateHandheld(100);
        output.Log.Should().BeEmpty("vibration is off");

        rig.Player.Profile.SetSetting("vibration_strength", 1.0);
        rig.Player.PlayHaptic(HapticEffect.Engine());
        rig.Player.PlayHaptic(HapticEffect.Bump(), loop: true);
        rig.Player.PlayHaptic(HapticEffect.Bump(), device: 0);
        rig.Player.PlayHaptic(HapticEffect.Tap());
        output.Log.Should().NotContain(s => s.StartsWith("handheld"), "open-ended, looping, one pad's, or not for handhelds");
        rig.Player.PlayHaptic(HapticEffect.Heartbeat(), strength: 0.5f);
        output.Log.Should().Contain("handheld 320 0.35", "the whole effect's length, at its strongest motor times the strength");
    }

    [Fact]
    public void Lights_GoOnlyToThePlayersPads()
    {
        var (rig, output) = Pads(1, 2);
        using (rig)
        {
            rig.Player.SetJoypadLight(Colors.Red);
            rig.Player.SetJoypadLight(Colors.Blue, 2);
            rig.Player.SetJoypadLight(Colors.Green, 3);
            output.Log.Should().Equal("light 1 ff0000", "light 2 ff0000", "light 2 0000ff");
        }
    }

    [Fact]
    public void TriggerResistance_IsScaledBySetting_AndFollowsItsChanges()
    {
        var (rig, output) = Pads(1, 2);
        using (rig)
        {
            rig.Player.SetTriggerResistance(TriggerSide.Right, TriggerResistance.Feedback(0.3f, 0.8f), device: 2);
            output.Log.Should().Equal("resist 2 Right Feedback 0.8");

            output.Log.Clear();
            rig.Player.Profile.SetSetting("vibration_strength", 0.5);
            rig.Tick();
            output.Log.Should().Equal("resist 2 Left Off 0", "resist 2 Right Feedback 0.4");

            output.Log.Clear();
            rig.Player.Profile.SetSetting("vibration_strength", 0.0);
            rig.Tick();
            output.Log.Should().Equal("resist 2 Left Off 0", "resist 2 Right Off 0");

            output.Log.Clear();
            rig.Player.Profile.SetSetting("vibration_strength", 1.0);
            rig.Tick();
            output.Log.Should().Equal(new[] { "resist 2 Left Off 0", "resist 2 Right Feedback 0.8" }, "what was asked comes back, not what was scaled to nothing");
        }
    }

    [Fact]
    public void TriggerResistance_NeedsAnOutputThatDrivesIt()
    {
        using var rig = new Rig();
        var plain = new PlainOutput();
        rig.Player.HapticsOutput = plain;
        rig.Player.JoypadDevices.Add(1);
        rig.Player.SetTriggerResistance(TriggerSide.Left, TriggerResistance.Weapon(0.1f, 0.5f, 1f));
        rig.Player.SetForceFeedback(ForceFeedback.Centering());
        plain.Calls.Should().Be(0);
    }

    private sealed class PlainOutput : IHapticsOutput
    {
        public int Calls;
        public void StartJoypad(int device, float weak, float strong, float seconds) => Calls++;
        public void StopJoypad(int device) => Calls++;
        public void SetJoypadLight(int device, Color color) => Calls++;
        public void VibrateHandheld(int milliseconds, float amplitude) => Calls++;
    }

    [Fact]
    public void ForceFeedback_IsScaledByItsOwnSetting_LimitedToTwo_AndFollowsChanges()
    {
        var (rig, output) = Pads(1);
        using (rig)
        {
            var force = new ForceFeedback { Constant = 0.25f, Spring = 0.5f, Center = 0.1f };
            rig.Player.Profile.SetSetting("vibration_strength", 0.0);
            rig.Player.SetForceFeedback(force);
            output.Log.Should().Equal(new[] { "force 1 0.25 0.5 0.1" }, "force feedback has its own setting");

            output.Log.Clear();
            rig.Player.Profile.SetSetting("force_feedback_strength", 10.0);
            rig.Tick();
            output.Log.Should().Equal(new[] { "force 1 0.5 1 0.1" }, "limited to 2");

            output.Log.Clear();
            rig.Player.Profile.SetSetting("force_feedback_strength", 0.0);
            rig.Tick();
            output.Log.Should().Equal("force 1 0 0 0.1");

            output.Log.Clear();
            rig.Player.SetForceFeedback(force, device: 7);
            output.Log.Should().BeEmpty("pad 7 is not the player's");
        }
    }

    [Fact]
    public void StrengthSettings_FollowTheControlSchemeAndConfigurationDefaults()
    {
        var (rig, output) = Pads(1);
        using (rig)
        {
            var scheme = InputControlScheme.Create("Pad", DeviceKinds.None, null);
            scheme.SettingDefaults["vibration_strength"] = 0.5;
            scheme.SettingDefaults["force_feedback_strength"] = 0.5;
            rig.Player.ActiveMode = scheme;
            rig.Player.Rumble(1f, 1f, 0.2f);
            output.Log.Should().Equal(new[] { "start 1 0.5 0.5" }, "the control scheme's default strength, as for every other setting");

            output.Log.Clear();
            rig.Player.SetForceFeedback(new ForceFeedback { Constant = 0.5f, Spring = 0.5f, Center = 0.1f });
            output.Log.Should().Equal("force 1 0.25 0.25 0.1");

            output.Log.Clear();
            rig.Player.Profile.SetSetting("vibration_strength", 1.0);
            rig.Player.Rumble(1f, 1f, 0.2f);
            output.Log.Should().Equal(new[] { "start 1 1 1" }, "the profile's own value comes first");
        }

        var (rig2, output2) = Pads(1);
        using (rig2)
        {
            var config = new EnhancedInputConfig();
            config.DefaultSettings["vibration_strength"] = 0.25;
            rig2.Player.LoadConfiguration(config);
            rig2.Player.Rumble(1f, 1f, 0.2f);
            output2.Log.Should().Equal(new[] { "start 1 0.25 0.25" }, "the configuration's default strength");
        }
    }

    [Fact]
    public void ReleaseAll_StopsMotorsResistanceAndForces()
    {
        var (rig, output) = Pads(1);
        using (rig)
        {
            var handle = rig.Player.PlayHaptic(Hum());
            rig.Player.SetTriggerResistance(TriggerSide.Left, TriggerResistance.Feedback(0f, 1f));
            rig.Player.SetForceFeedback(ForceFeedback.Centering());
            output.Log.Clear();

            rig.Player.ReleaseAllHapticOutputs();
            handle.IsPlaying.Should().BeFalse();
            rig.Player.PlayingHaptics.Should().BeEmpty();
            output.Log.Should().Equal("stop 1", "resist 1 Left Off 0", "resist 1 Right Off 0", "force 1 0 0 0");

            output.Log.Clear();
            rig.Player.ReleaseAllHapticOutputs();
            rig.Tick();
            output.Log.Should().BeEmpty("nothing left to release");
        }
    }

    [Fact]
    public void ReplacingTheOutput_ReleasesThePadsOnTheOldOne_AndTheEffectGoesOnTheNewOne()
    {
        var (rig, first) = Pads(1);
        using (rig)
        {
            var handle = rig.Player.PlayHaptic(Hum());
            first.Log.Clear();
            var second = new Output();
            rig.Player.HapticsOutput = second;
            first.Log.Should().Equal("stop 1");
            handle.IsPlaying.Should().BeTrue("replacing the output does not stop effects");
            rig.Tick();
            second.Log.Should().ContainSingle().Which.Should().StartWith("start 1");
        }
    }

    [Fact]
    public void AFailingStop_IsRetried_UntilTheDriverTakesIt()
    {
        var (rig, output) = Pads(1);
        using (rig)
        {
            var handle = rig.Player.PlayHaptic(Hum());
            output.Log.Clear();
            output.FailStops = 1;
            rig.Player.StopHaptic(handle);
            output.Log.Should().BeEmpty("the driver refused the stop");

            rig.Tick();
            output.Log.Should().Equal(new[] { "stop 1" }, "retried at the next update");
            rig.Tick();
            output.Log.Should().Equal("stop 1");
        }
    }
}
