using System.Reflection;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// Proves, for each of the fourteen types marked <see cref="SupersededAttribute"/>, what the type it names covers before
/// the old type is deleted: every setting the old type saves has a counterpart on the replacement (or is listed as
/// having none), and the old type and the replacement set up as a migration would set it up, fed the same scripted and
/// seeded random input in two players, report the same phase, value and events after every tick. The chord, blocker,
/// predicate and combo replacements are also checked where the plugin singles the old types out: prompts, the
/// validator, the read scheduler and the editor's labels. The few differences kept on purpose (quirks of the old types,
/// and code that needs a trigger of its own) are pinned by tests that say so in their names and comments.
/// </summary>
[Collection("Godot")]
public class SupersededEquivalenceTests
{
    // ------------------------------------------------------------------
    //  Two players fed the same input
    // ------------------------------------------------------------------

    /// <summary>
    /// Two players: one with the old type, one with its replacement, both given the same input. After every tick the
    /// watched actions must agree on phase, events and value (exactly).
    /// </summary>
    private sealed class Twin : IDisposable
    {
        public readonly Rig Old = new(), New = new();
        private readonly EnhancedInputAction[] _watched;
        private readonly HashSet<Key> _down = new();
        private readonly Dictionary<EnhancedInputAction, HashSet<TriggerPhase>> _seen = new();
        private int _tick;

        public Twin(ActionBinding old, ActionBinding replacement, Func<ActionBinding[]> more = null, params EnhancedInputAction[] alsoWatch)
        {
            Old.Add(Make.Context("C", With(old, more)));
            New.Add(Make.Context("C", With(replacement, more)));
            _watched = new[] { old.Action }.Concat(alsoWatch).Distinct().ToArray();
        }

        private static ActionBinding[] With(ActionBinding first, Func<ActionBinding[]> more)
            => new[] { first }.Concat(more?.Invoke() ?? Array.Empty<ActionBinding>()).ToArray();

        private IEnumerable<InputPlayer> Players => new[] { Old.Player, New.Player };

        public Twin Press(Key key) { _down.Add(key); Old.Press(key); New.Press(key); return this; }
        public Twin Release(Key key) { _down.Remove(key); Old.Release(key); New.Release(key); return this; }
        public Twin Set(string control, Vector4 value) { foreach (var p in Players) p.SetVirtualControl(control, value); return this; }
        public Twin Set(string control, Vector3 value) => Set(control, new Vector4(value.X, value.Y, value.Z, 0f));
        public Twin Set(string control, float value) => Set(control, new Vector4(value, 0f, 0f, 0f));
        public Twin Feed(Func<InputEvent> make) { foreach (var p in Players) p.FeedEvent(make()); return this; }
        public Twin Each(Action<InputPlayer> change) { foreach (var p in Players) change(p); return this; }

        /// <summary>Flips each key with the given chance.</summary>
        public Twin Mash(Random random, double chance, params Key[] keys)
        {
            foreach (var key in keys)
                if (random.NextDouble() < chance)
                {
                    if (_down.Contains(key)) Release(key);
                    else Press(key);
                }
            return this;
        }

        public Twin Tick(int ticks = 1, double dt = Rig.Dt)
        {
            for (int i = 0; i < ticks; i++)
            {
                Old.Tick(1, dt);
                New.Tick(1, dt);
                _tick++;
                Same(out var difference).Should().BeTrue(difference);
                foreach (var action in _watched) Seen(action).Add(Old.Player.GetPhase(action));
            }
            return this;
        }

        /// <summary>Ticks without asserting, and reports whether the two ever disagreed (for the gap tests' own use).</summary>
        public bool TickQuietly(int ticks, double dt, ref string firstDifference)
        {
            bool same = true;
            for (int i = 0; i < ticks; i++)
            {
                Old.Tick(1, dt);
                New.Tick(1, dt);
                _tick++;
                if (!Same(out var difference))
                {
                    firstDifference ??= difference;
                    same = false;
                }
            }
            return same;
        }

        /// <summary>The phases the old player's action went through.</summary>
        public HashSet<TriggerPhase> Seen(EnhancedInputAction action)
        {
            if (!_seen.TryGetValue(action, out var set)) _seen[action] = set = new HashSet<TriggerPhase>();
            return set;
        }

        public bool Same(out string difference)
        {
            foreach (var action in _watched)
            {
                var (o, n) = (Old.Player, New.Player);
                var (ov, nv) = (o.GetValue(action), n.GetValue(action));
                if (o.GetPhase(action) != n.GetPhase(action) || o.GetEvents(action) != n.GetEvents(action) || !ov.ContentEquals(nv))
                {
                    difference = $"tick {_tick}, {action.Name}: old {o.GetPhase(action)} [{o.GetEvents(action)}] {ov}; "
                        + $"new {n.GetPhase(action)} [{n.GetEvents(action)}] {nv}";
                    return false;
                }
            }
            difference = null;
            return true;
        }

        public void Dispose()
        {
            Old.Dispose();
            New.Dispose();
        }
    }

    private static float F(Random r, float lo, float hi) => lo + (float)r.NextDouble() * (hi - lo);

    /// <summary>Mostly the fixed tick, sometimes an uneven one (time-based rules must agree at any frame rate).</summary>
    private static double Dt(Random r) => r.Next(4) == 0 ? 0.004 + r.NextDouble() * 0.05 : Rig.Dt;

    private static Vector3 V3(Random r, float lo, float hi) => new(F(r, lo, hi), F(r, lo, hi), F(r, lo, hi));

    private static Vector4 V4(Random r, float lo, float hi) => new(F(r, lo, hi), F(r, lo, hi), F(r, lo, hi), F(r, lo, hi));

    private static Quaternion Rotation(Random r)
    {
        var axis = V3(r, -1, 1);
        if (axis.LengthSquared() < 1e-4f) axis = Vector3.Up;
        return new Quaternion(axis.Normalized(), F(r, -3f, 3f));
    }

    // ------------------------------------------------------------------
    //  Saved settings and the migrations
    // ------------------------------------------------------------------

    /// <summary>The settings a resource saves: its script's stored properties (Godot's own resource properties left out).</summary>
    private static List<string> SavedSettings(GodotObject resource)
        => resource.GetPropertyList()
            .Where(p => (((PropertyUsageFlags)p["usage"].AsInt64()) & PropertyUsageFlags.Storage) != 0)
            .Select(p => p["name"].AsString())
            .Where(name => name.Length > 0 && char.IsUpper(name[0]))
            .ToList();

    /// <summary>Copies every saved setting of <paramref name="from"/> that <paramref name="to"/> also saves; returns those it lacks.</summary>
    private static List<string> CopySettings(Resource from, Resource to)
    {
        var target = SavedSettings(to).ToHashSet();
        var missing = new List<string>();
        foreach (var name in SavedSettings(from))
        {
            if (target.Contains(name)) to.Set(name, from.Get(name));
            else missing.Add(name);
        }
        return missing;
    }

    /// <summary>The replacement with every setting the two share copied over (mode flags included: the old type reports its own).</summary>
    private static T Migrate<T>(Resource old, T replacement) where T : Resource
    {
        CopySettings(old, replacement);
        return replacement;
    }

    private static ConditionTrigger MigrateChord(ChordTrigger old)
    {
        var replacement = Migrate(old, new ConditionTrigger());
        if (old.Condition == null && old.ChordAction != null) replacement.Condition = ActionTriggeredCondition.Of(old.ChordAction);
        return replacement;
    }

    private static ConditionTrigger MigrateBlocker(ChordBlockerTrigger old)
    {
        var replacement = Migrate(old, new ConditionTrigger());   // Mode is copied: Block
        if (old.Condition == null && old.BlockingAction != null) replacement.Condition = ActionTriggeredCondition.Of(old.BlockingAction);
        return replacement;
    }

    private static ConditionTriggerMode ModeFor(TriggerRole role) => role switch
    {
        TriggerRole.Implicit => ConditionTriggerMode.Require,
        TriggerRole.Blocker => ConditionTriggerMode.Block,
        _ => ConditionTriggerMode.Fire,
    };

    /// <summary>A predicate trigger's settings; its code (a phase from a context) has to be rewritten by hand as <paramref name="rule"/>.</summary>
    private static ConditionTrigger MigratePredicate(PredicateTrigger old, Func<ConditionContext, bool> rule = null)
    {
        var replacement = Migrate(old, new ConditionTrigger());
        replacement.Mode = ModeFor(old.TriggerRole);
        if (old.Evaluator != null)
        {
            replacement.Condition = PredicateCondition.Of(rule);
            replacement.CheckAt = ConditionCheck.Always;   // the old code ran at every step whatever CheckAt said
        }
        return replacement;
    }

    private static PulseTrigger MigrateRepeat(RepeatTrigger old)
    {
        var replacement = Migrate(old, new PulseTrigger());
        // MaxRepeats counts repeats after the press; MaxPulses counts the press too. The old type ignores MaxPulses.
        replacement.MaxPulses = old.MaxRepeats > 0 ? old.MaxRepeats + (old.TriggerOnPress ? 1 : 0) : 0;
        return replacement;
    }

    [Theory]
    [InlineData(typeof(AdaptiveDeadzoneModifier), typeof(DeadzoneModifier), new string[0], new string[0])]
    [InlineData(typeof(DeltaTimeScaleModifier), typeof(ScaleModifier), new string[0], new string[0])]
    [InlineData(typeof(DpiScaleModifier), typeof(ScaleModifier), new string[0], new string[0])]
    [InlineData(typeof(FovScaleModifier), typeof(ScaleModifier), new string[0], new string[0])]
    [InlineData(typeof(ExponentCurveModifier), typeof(CurveModifier), new string[0], new string[0])]
    [InlineData(typeof(RotationSmoothingModifier), typeof(SmoothingModifier), new string[0], new string[0])]
    [InlineData(typeof(ChordTrigger), typeof(ConditionTrigger), new[] { "ChordAction" }, new string[0])]
    [InlineData(typeof(ChordBlockerTrigger), typeof(ConditionTrigger), new[] { "BlockingAction" }, new string[0])]
    [InlineData(typeof(PredicateTrigger), typeof(ConditionTrigger), new[] { "TriggerRole" }, new string[0])]
    [InlineData(typeof(HoldReleaseTrigger), typeof(HoldTrigger), new string[0], new string[0])]
    [InlineData(typeof(HysteresisTrigger), typeof(ThresholdTrigger), new[] { "PressThreshold" }, new string[0])]
    [InlineData(typeof(MultiTapTrigger), typeof(TapTrigger), new string[0], new string[0])]
    [InlineData(typeof(RepeatTrigger), typeof(PulseTrigger), new[] { "TriggerOnPress", "MaxRepeats" }, new string[0])]
    [InlineData(typeof(ComboTrigger), typeof(SequenceTrigger), new[] { "Steps", "CancelActions", "ToleranceSeconds", "IgnoreOutOfOrder" }, new string[0])]
    public void SavedSettings_EveryOldSettingHasACounterpart(Type old, Type replacement, string[] mapped, string[] uncovered)
    {
        BindingEditing.SupersededBy(old).Should().Be(replacement, "the attribute names the replacement");
        var oldResource = (Resource)Activator.CreateInstance(old);
        var newResource = (Resource)Activator.CreateInstance(replacement);
        // Same name on both: copied as is. Mapped: a migration sets the replacement from it (each is exercised by the
        // type's own test; a combo's tolerance and order settings become its macro's ToleranceSeconds and StrictOrder).
        // Uncovered: no counterpart at all (none is left).
        CopySettings(oldResource, newResource).Should().BeEquivalentTo(mapped.Concat(uncovered),
            "every other saved setting of the old type is a setting of the replacement");
    }

    [Theory]
    [InlineData(typeof(AdaptiveDeadzoneModifier))]
    [InlineData(typeof(DeltaTimeScaleModifier))]
    [InlineData(typeof(DpiScaleModifier))]
    [InlineData(typeof(FovScaleModifier))]
    [InlineData(typeof(ExponentCurveModifier))]
    [InlineData(typeof(RotationSmoothingModifier))]
    [InlineData(typeof(ChordTrigger))]
    [InlineData(typeof(ChordBlockerTrigger))]
    [InlineData(typeof(PredicateTrigger))]
    [InlineData(typeof(HoldReleaseTrigger))]
    [InlineData(typeof(HysteresisTrigger))]
    [InlineData(typeof(MultiTapTrigger))]
    [InlineData(typeof(RepeatTrigger))]
    public void SavedSettings_NonDefaultValuesCarryOver(Type type)
    {
        var old = (Resource)Activator.CreateInstance(type);
        var other = Make.Action("other");
        foreach (var property in old.GetPropertyList())
        {
            string name = property["name"].AsString();
            if (!SavedSettings(old).Contains(name)) continue;
            var value = old.Get(name);
            var hint = (PropertyHint)property["hint"].AsInt64();
            string hintText = property["hint_string"].AsString();
            var clrType = type.GetProperty(name)?.PropertyType;
            Variant changed = value.VariantType switch
            {
                Variant.Type.Bool => !value.AsBool(),
                Variant.Type.Float => value.AsSingle() * 0.5f + 0.137f,
                Variant.Type.Int when hint == PropertyHint.Enum => (value.AsInt64() + 1) % hintText.Split(',').Length,
                Variant.Type.Int => value.AsInt64() + 2,
                Variant.Type.Vector3 => value.AsVector3() * 0.5f + new Vector3(0.11f, 0.22f, 0.33f),
                _ when clrType == typeof(Curve) => new Curve(),
                _ when clrType == typeof(EnhancedInputAction) => other,
                _ when clrType == typeof(InputCondition) => ActionHeldCondition.Of(other),
                _ => value,
            };
            old.Set(name, changed);
        }

        Resource replacement = old switch
        {
            ChordTrigger chord => MigrateChord(chord),
            ChordBlockerTrigger blocker => MigrateBlocker(blocker),
            PredicateTrigger predicate => MigratePredicate(predicate),
            HysteresisTrigger hysteresis => Migrate(hysteresis, new ThresholdTrigger()),
            RepeatTrigger repeat => MigrateRepeat(repeat),
            _ => Migrate(old, (Resource)Activator.CreateInstance(BindingEditing.SupersededBy(type))),
        };
        var shared = SavedSettings(old).Intersect(SavedSettings(replacement)).ToList();
        shared.Should().NotBeEmpty();
        // Settings the old type ignores, which the migration sets from its own: a repeat's MaxPulses (MaxRepeats counts),
        // a predicate's Mode (TriggerRole decides).
        foreach (var name in shared.Where(n => !(old is RepeatTrigger && n == nameof(PulseTrigger.MaxPulses)) && !(old is PredicateTrigger && n == nameof(ConditionTrigger.Mode))))
            replacement.Get(name).Obj.Should().Be(old.Get(name).Obj, $"{type.Name}.{name} set to a non-default value is reproduced");

        switch (old)
        {
            case PredicateTrigger predicate:
                ((InputTrigger)replacement).Role.Should().Be(predicate.Role);
                break;
            case HysteresisTrigger hysteresis:
                var threshold = (ThresholdTrigger)replacement;
                (threshold.Threshold + threshold.Band * 0.5f).Should().BeApproximately(hysteresis.PressThreshold, 1e-6f, "on at the press level");
                (threshold.Threshold - threshold.Band * 0.5f).Should().BeApproximately(hysteresis.ReleaseThreshold, 1e-6f, "off below the release level");
                break;
            case RepeatTrigger repeat:
                ((PulseTrigger)replacement).TriggerOnStart.Should().Be(repeat.TriggerOnPress);
                ((PulseTrigger)replacement).MaxPulses.Should().Be(repeat.MaxRepeats + (repeat.TriggerOnPress ? 1 : 0));
                break;
        }
    }

    // ------------------------------------------------------------------
    //  Modifiers
    // ------------------------------------------------------------------

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void AdaptiveDeadzone_IsDeadzoneInAdaptiveMode(int seed)
    {
        var r = new Random(seed);
        var old = new AdaptiveDeadzoneModifier();
        if (seed > 1)
        {
            old.MinDeadzone = F(r, 0f, 0.15f);
            old.MaxDeadzone = F(r, 0.15f, 0.6f);
            old.LearnRadius = F(r, 0.1f, 0.5f);
            old.LearnRate = F(r, 0.2f, 6f);
            old.Margin = F(r, 1f, 3f);
            old.RestSeconds = F(r, 0f, 0.8f);
            old.StillThreshold = F(r, 0.005f, 0.08f);
            old.MaxCenterOffset = F(r, 0f, 0.3f);
            old.Upper = F(r, 0.7f, 1f);
        }
        var replacement = Migrate(old, new DeadzoneModifier());
        replacement.Adaptive.Should().BeTrue("the old type's mode flag is one of its settings");

        var stick = Make.Action("stick", ActionValueKind.Axis3D);
        using var twin = new Twin(Make.Bind(stick, InputSource.ForVirtual("s"), old), Make.Bind(stick, InputSource.ForVirtual("s"), replacement));
        var drift = new Vector2(F(r, -0.2f, 0.2f), F(r, -0.2f, 0.2f));
        var push = Vector2.Zero;
        for (int i = 0; i < 1200; i++)
        {
            // Rests on a drifting centre with jitter, then pushes, then rests again: learns, applies, keeps learning.
            bool pushing = i / 120 % 3 == 1;
            if (i % 30 == 0) push = new Vector2(F(r, -1, 1), F(r, -1, 1));
            var v = pushing ? push + new Vector2(F(r, -0.05f, 0.05f), F(r, -0.05f, 0.05f))
                : drift + new Vector2(F(r, -0.03f, 0.03f), F(r, -0.03f, 0.03f));
            if (i == 900)
            {
                // Learning frozen at run time, on both.
                old.FreezeLearning = true;
                replacement.FreezeLearning = true;
            }
            twin.Set("s", new Vector3(v.X, v.Y, F(r, -1, 1)));   // Z passes through
            twin.Tick(1, Dt(r));
        }
    }

    /// <summary>A stick (a held state), a 4D value (W scaled apart), a rotation and mouse motion (a per-tick amount).</summary>
    private static void ScaleStreams(InputModifier old, InputModifier replacement, int seed, Action<Twin, Random> perTick)
    {
        var r = new Random(seed);
        var cases = new (ActionValueKind Kind, Func<InputSource> Source)[]
        {
            (ActionValueKind.Axis2D, () => InputSource.ForVirtual("v")),
            (ActionValueKind.Axis4D, () => InputSource.ForVirtual("v")),
            (ActionValueKind.Quaternion, () => InputSource.ForVirtual("q")),
            (ActionValueKind.Axis2D, InputSource.ForMouseMotion),
        };
        foreach (var (kind, source) in cases)
        {
            var look = Make.Action("look", kind);
            using var twin = new Twin(Make.Bind(look, source(), old), Make.Bind(look, source(), replacement));
            float largest = 0f;
            for (int i = 0; i < 300; i++)
            {
                twin.Set("v", V4(r, -1, 1));
                twin.Set("q", ActionValue.FromQuaternion(Rotation(r)));
                var motion = new Vector2(F(r, -40, 40), F(r, -40, 40));
                twin.Feed(() => new InputEventMouseMotion { Relative = motion, ScreenRelative = motion });
                perTick(twin, r);
                twin.Tick(1, Dt(r));
                largest = Mathf.Max(largest, twin.Old.Player.GetValue(look).Magnitude);
            }
            largest.Should().BeGreaterThan(0f, $"the {kind} stream carries values");
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void DeltaTimeScale_IsScaleByDeltaTime(int seed)
    {
        var r = new Random(seed);
        var old = new DeltaTimeScaleModifier();
        if (seed > 1)
        {
            old.Scale = V3(r, -3, 3);
            old.ScaleW = F(r, -3, 3);
        }
        old.ScaleDeltaValues = seed == 3;   // mouse motion left alone, or scaled too
        var replacement = Migrate(old, new ScaleModifier());
        replacement.ByDeltaTime.Should().BeTrue();
        ScaleStreams(old, replacement, seed, (_, _) => { });
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void DpiScale_IsScaleByScreenDpi(int seed)
    {
        var r = new Random(seed);
        var old = new DpiScaleModifier();
        if (seed > 1)
        {
            old.ReferenceDpi = F(r, 50, 300);
            old.Scale = V3(r, -2, 2);
        }
        var replacement = Migrate(old, new ScaleModifier());
        replacement.ByScreenDpi.Should().BeTrue();
        ScaleStreams(old, replacement, seed, (twin, random) =>
        {
            // The screen's own density (no override), or the player's override, changing as it goes.
            float? dpi = random.Next(5) == 0 ? null : F(random, 60, 400);
            twin.Each(p => p.ScreenDpiOverride = dpi);
        });
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void FovScale_IsScaleByFieldOfView(int seed)
    {
        var r = new Random(seed);
        var old = new FovScaleModifier();
        if (seed > 1)
        {
            old.ReferenceFov = F(r, 30, 110);
            old.Scale = V3(r, -2, 2);
        }
        var replacement = Migrate(old, new ScaleModifier());
        replacement.ByFieldOfView.Should().BeTrue();
        ScaleStreams(old, replacement, seed, (twin, random) =>
        {
            // No camera (no change), or the view's field of view zooming in and out.
            float? fov = random.Next(5) == 0 ? null : F(random, 10, 120);
            twin.Each(p => p.ViewFovOverride = fov);
        });
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void ExponentCurve_IsCurveWithTheExponentShape(int seed)
    {
        var r = new Random(seed);
        var old = new ExponentCurveModifier();
        if (seed > 1) old.Exponent = V3(r, 0.3f, 3.5f);
        old.Radial = seed >= 3;
        if (seed == 4) old.CurveX = new Curve();   // a curve left over from the Custom shape: unused by both
        var replacement = Migrate(old, new CurveModifier());
        replacement.Shape.Should().Be(CurveShape.Exponent);
        foreach (var kind in new[] { ActionValueKind.Axis1D, ActionValueKind.Axis2D, ActionValueKind.Axis3D, ActionValueKind.Axis4D })
        {
            var move = Make.Action("move", kind);
            using var twin = new Twin(Make.Bind(move, InputSource.ForVirtual("v"), old), Make.Bind(move, InputSource.ForVirtual("v"), replacement));
            for (int i = 0; i < 200; i++)
            {
                twin.Set("v", r.Next(8) == 0 ? Vector4.Zero : V4(r, -1, 1));
                twin.Tick(1, Dt(r));
            }
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void RotationSmoothing_IsSmoothingInExponentialMode(int seed)
    {
        var r = new Random(seed);
        RotationSmoothingModifier Old(ValueField field)
        {
            var old = new RotationSmoothingModifier { Field = field };
            if (seed == 2)
            {
                old.Rate = 7.5f;
                old.Predict = 0.05f;
            }
            if (seed == 3)
            {
                old.Mode = SmoothingMode.RateLimit;   // the old type is a smoothing in any mode
                old.MaxRate = 3f;
            }
            if (seed == 4) old.Mode = SmoothingMode.Average;
            return old;
        }

        var cases = new (ActionValueKind Kind, ValueField Field, Func<InputSource> Source)[]
        {
            (ActionValueKind.Quaternion, ValueField.Primary, () => InputSource.ForVirtual("q")),
            (ActionValueKind.Axis2D, ValueField.Primary, () => InputSource.ForVirtual("v")),
            (ActionValueKind.Ray3D, ValueField.Direction, () => InputSource.Ray(InputSource.ForVirtual("o"), InputSource.ForVirtual("d"))),
            (ActionValueKind.Pose3D, ValueField.Rotation, () => InputSource.Pose(InputSource.ForVirtual("p"), InputSource.ForVirtual("q"))),
        };
        foreach (var (kind, field, source) in cases)
        {
            var old = Old(field);
            var replacement = Migrate(old, new SmoothingModifier());
            replacement.Mode.Should().Be(old.Mode);
            var look = Make.Action("look", kind);
            using var twin = new Twin(Make.Bind(look, source(), old), Make.Bind(look, source(), replacement));
            for (int i = 0; i < 300; i++)
            {
                // A rotation now and then of all zero (none: the follow starts over), a direction now and then of zero.
                twin.Set("q", r.Next(10) == 0 ? Vector4.Zero : ActionValue.FromQuaternion(Rotation(r)));
                twin.Set("v", V3(r, -1, 1));
                twin.Set("o", V3(r, -5, 5));
                twin.Set("d", r.Next(10) == 0 ? Vector3.Zero : V3(r, -1, 1));
                twin.Set("p", V3(r, -2, 2));
                twin.Tick(1, Dt(r));
            }
        }
    }

    /// <summary>
    /// The old type overrides WorksOnRotations to true; Smoothing keeps false. Nothing in the plugin reads it but
    /// InputModifier.TreatsAsRotation's default, which Smoothing overrides, so every field is handed over the same way.
    /// The property itself still answers differently (public API, not behaviour).
    /// </summary>
    [Fact]
    public void RotationSmoothing_WorksOnRotations_DiffersOnlyAsAProperty()
    {
        var old = new RotationSmoothingModifier();
        var replacement = Migrate(old, new SmoothingModifier());
        foreach (ValueField field in Enum.GetValues(typeof(ValueField)))
            replacement.TreatsAsRotation(field).Should().Be(old.TreatsAsRotation(field), $"field {field} is handed over the same way");
        foreach (ActionValueKind kind in Enum.GetValues(typeof(ActionValueKind)))
            replacement.SupportedFieldsFor(kind).Should().Be(old.SupportedFieldsFor(kind));
        old.WorksOnRotations.Should().BeTrue();
        replacement.WorksOnRotations.Should().BeFalse("a public property that answers differently; nothing in the plugin reads it");
    }

    // ------------------------------------------------------------------
    //  Chords and blockers
    // ------------------------------------------------------------------

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void Chord_IsAConditionRequiringTheChordActionTriggered(int seed)
    {
        var r = new Random(seed);
        var shift = Make.Action("shift");
        var dash = Make.Action("dash");
        var old = new ChordTrigger { ChordAction = shift, CheckAt = seed % 2 == 0 ? ConditionCheck.AtPress : ConditionCheck.Always };
        if (seed == 5) old.Condition = ActionHeldCondition.Of(shift);   // a condition set on a chord wins over its action
        if (seed == 6) old.ChordAction = null;                          // no action: never fires
        var replacement = MigrateChord(old);
        replacement.Mode.Should().Be(ConditionTriggerMode.Require);

        ActionBinding[] More() => new[]
        {
            (seed % 3) switch
            {
                0 => Make.Bind(shift, Key.Shift, new PressedTrigger()),
                1 => Make.Bind(shift, Key.Shift, new HoldTrigger { HoldSeconds = 0.1f }),
                _ => Make.Bind(shift, Key.Shift),
            },
        };
        Resource[] Own(Resource chord) => seed == 4 ? new[] { chord, new PressedTrigger() } : new[] { chord };
        using var twin = new Twin(Make.Bind(dash, Key.Space, Own(old)), Make.Bind(dash, Key.Space, Own(replacement)), More, shift);
        for (int i = 0; i < 1200; i++)
        {
            twin.Mash(r, 0.1, Key.Shift, Key.Space);
            twin.Tick(1, Dt(r));
        }
        if (seed != 6) twin.Seen(dash).Should().Contain(TriggerPhase.Triggered);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void ChordBlocker_IsAConditionBlockingOnTheActionTriggered(int seed)
    {
        var r = new Random(seed);
        var shift = Make.Action("shift");
        var dash = Make.Action("dash");
        var jump = Make.Action("jump");
        var old = new ChordBlockerTrigger { BlockingAction = dash, CheckAt = seed % 2 == 0 ? ConditionCheck.AtPress : ConditionCheck.Always };
        if (seed == 4) old.Condition = ActionHeldCondition.Of(shift);
        var replacement = MigrateBlocker(old);
        replacement.Mode.Should().Be(ConditionTriggerMode.Block);

        // Space jumps; Shift + Space dashes, and the jump stays quiet then.
        ActionBinding[] More() => new[]
        {
            Make.Bind(shift, Key.Shift),
            Make.Bind(dash, Key.Space, new ConditionTrigger { Condition = ActionTriggeredCondition.Of(shift) }),
        };
        Resource[] Own(Resource blocker) => seed == 3 ? new[] { blocker, new PressedTrigger() } : new[] { blocker };
        using var twin = new Twin(Make.Bind(jump, Key.Space, Own(old)), Make.Bind(jump, Key.Space, Own(replacement)), More, dash);
        for (int i = 0; i < 1200; i++)
        {
            twin.Mash(r, 0.1, Key.Shift, Key.Space);
            twin.Tick(1, Dt(r));
        }
        twin.Seen(jump).Should().Contain(TriggerPhase.Triggered);
        twin.Seen(dash).Should().Contain(TriggerPhase.Triggered);
    }

    private static (List<EnhancedInputAction> Actions, List<InputSource> Inputs, bool Known) Reads(InputTrigger trigger)
    {
        var collector = new ReadCollector(null);
        collector.Trigger(trigger);
        return (collector.Actions.ToList(), collector.Inputs.ToList(), collector.Known);
    }

    [Fact]
    public void ChordAndBlocker_PromptsRolesAndReads_MatchTheirConditionTriggers()
    {
        var shift = Make.Action("shift");
        var dash = Make.Action("dash");
        var chord = new ChordTrigger { ChordAction = shift };
        var chordReplacement = MigrateChord(chord);
        var blocker = new ChordBlockerTrigger { BlockingAction = dash };
        var blockerReplacement = MigrateBlocker(blocker);

        foreach (var (old, replacement) in new (ConditionTrigger, ConditionTrigger)[] { (chord, chordReplacement), (blocker, blockerReplacement) })
        {
            replacement.Role.Should().Be(old.Role);
            replacement.RequiredAction.Should().Be(old.RequiredAction);
            replacement.ReadsOtherActions.Should().Be(old.ReadsOtherActions);
            var (oldReads, newReads) = (Reads(old), Reads(replacement));
            newReads.Actions.Should().Equal(oldReads.Actions, "the player schedules the reader after the same actions");
            newReads.Inputs.Should().Equal(oldReads.Inputs);
            newReads.Known.Should().Be(oldReads.Known);
        }
        chordReplacement.RequiredAction.Should().Be(shift, "prompts show it in front");

        // Prompts: "Shift + Space" for both.
        foreach (var trigger in new InputTrigger[] { chord, chordReplacement })
        {
            using var rig = new Rig().Add(Make.Context("C", Make.Bind(shift, Key.Shift), Make.Bind(dash, Key.Space, trigger)));
            var prompts = rig.Player.GetPrompts(dash);
            prompts.Should().ContainSingle();
            prompts[0].ChordText.Should().NotBeEmpty();
            prompts[0].Text.Should().Be($"{prompts[0].ChordText} + {prompts[0].SourceText}", $"{trigger.GetType().Name} is shown as a chord");
        }
        using (var a = new Rig().Add(Make.Context("C", Make.Bind(shift, Key.Shift), Make.Bind(dash, Key.Space, chord))))
        using (var b = new Rig().Add(Make.Context("C", Make.Bind(shift, Key.Shift), Make.Bind(dash, Key.Space, chordReplacement))))
            b.Player.GetPromptText(dash).Should().Be(a.Player.GetPromptText(dash));
    }

    /// <summary>The issues the validator finds on the trigger's mapping (Severity, Rule, Message).</summary>
    private static List<(IssueSeverity Severity, string Rule, string Message)> TriggerIssues(InputTrigger trigger, EnhancedInputAction self, params ActionBinding[] others)
    {
        var binding = Make.Bind(self, Key.Space, trigger);
        var issues = BindingValidator.Validate(new[] { Make.Context("V", new[] { binding }.Concat(others).ToArray()) });
        return issues.Where(i => i.Binding == binding).Select(i => (i.Severity, i.Rule, i.Message)).ToList();
    }

    /// <summary>Chord and blocker set-ups the validator looks at: an action bound, its own action, none, one not bound.</summary>
    private static IEnumerable<(string Case, ConditionTrigger Old, ConditionTrigger New, EnhancedInputAction Self, ActionBinding[] Others)> ChordCases()
    {
        var shift = Make.Action("shift");
        var dash = Make.Action("dash");
        var bound = new[] { Make.Bind(shift, Key.Shift) };
        foreach (bool block in new[] { false, true })
        {
            ConditionTrigger Old(EnhancedInputAction action) => block ? new ChordBlockerTrigger { BlockingAction = action } : new ChordTrigger { ChordAction = action };
            ConditionTrigger New(ConditionTrigger old) => block ? MigrateBlocker((ChordBlockerTrigger)old) : MigrateChord((ChordTrigger)old);
            string kind = block ? "blocker" : "chord";
            var withBound = Old(shift);
            yield return ($"{kind}, action bound", withBound, New(withBound), dash, bound);
            var self = Old(dash);
            yield return ($"{kind}, its own action", self, New(self), dash, bound);
            var none = Old(null);
            yield return ($"{kind}, no action", none, New(none), dash, bound);
            var unbound = Old(shift);
            yield return ($"{kind}, action not bound", unbound, New(unbound), dash, Array.Empty<ActionBinding>());
        }
    }

    [Fact]
    public void ChordAndBlocker_Validator_ReportsTheSameProblemsAtTheSameSeverity()
    {
        foreach (var (name, old, replacement, self, others) in ChordCases())
        {
            var (before, after) = (TriggerIssues(old, self, others), TriggerIssues(replacement, self, others));
            after.Select(i => i.Severity).Should().Equal(before.Select(i => i.Severity), $"{name}: old {string.Join(" | ", before)}; new {string.Join(" | ", after)}");
            if (name.EndsWith("action bound") || name.EndsWith("its own action"))
                after.Should().Equal(before, $"{name}: the old type is checked as the condition trigger it is");
        }
    }

    /// <summary>
    /// An intended difference: the replacement is reported in its condition's words. A chord or blocker with no action was
    /// missing-trigger-action and is missing-condition; a chord's action not bound was unbound-trigger-action and is
    /// unbound-condition-action. The severity stays (ChordAndBlocker_Validator_ReportsTheSameProblemsAtTheSameSeverity).
    /// </summary>
    [Fact]
    public void ChordAndBlocker_Validator_SpeaksOfTheCondition_AnIntendedDifference()
    {
        foreach (var (name, old, replacement, self, others) in ChordCases())
        {
            var (before, after) = (TriggerIssues(old, self, others), TriggerIssues(replacement, self, others));
            if (name.EndsWith("no action"))
            {
                before.Select(i => i.Rule).Should().Equal(IssueRules.MissingTriggerAction);
                after.Select(i => i.Rule).Should().Equal(IssueRules.MissingCondition);
            }
            else if (name == "chord, action not bound")
            {
                before.Select(i => i.Rule).Should().Equal(IssueRules.UnboundTriggerAction);
                after.Select(i => i.Rule).Should().Equal(IssueRules.UnboundConditionAction);
            }
            else after.Should().Equal(before, name);
        }
    }

    /// <summary>The dock's one-line summary of a trigger card (editor code, reached by reflection).</summary>
    private static string DockCard(Resource item)
    {
        var dock = typeof(InputPlayer).Assembly.GetType("GodotEnhancedInput.EnhancedInputDock");
        dock.Should().NotBeNull("the test build includes the editor code");
        var describe = dock.GetMethod("Describe", BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(Resource) }, null);
        describe.Should().NotBeNull();
        return (string)describe.Invoke(null, new object[] { item });
    }

    [Fact]
    public void Labels_EveryReplacementIsListedAndFoundByTheOldTypesWords()
    {
        var pairs = new (Type Old, Type New, string Words)[]
        {
            (typeof(AdaptiveDeadzoneModifier), typeof(DeadzoneModifier), "drifting"),
            (typeof(DeltaTimeScaleModifier), typeof(ScaleModifier), "delta time"),
            (typeof(DpiScaleModifier), typeof(ScaleModifier), "dpi"),
            (typeof(FovScaleModifier), typeof(ScaleModifier), "fov"),
            (typeof(ExponentCurveModifier), typeof(CurveModifier), "power curve"),
            (typeof(RotationSmoothingModifier), typeof(SmoothingModifier), "rotations"),
            (typeof(ChordTrigger), typeof(ConditionTrigger), "chords"),
            (typeof(ChordBlockerTrigger), typeof(ConditionTrigger), "blocks"),
            (typeof(PredicateTrigger), typeof(ConditionTrigger), "condition"),
            (typeof(HoldReleaseTrigger), typeof(HoldTrigger), "on release"),
            (typeof(HysteresisTrigger), typeof(ThresholdTrigger), "flicker"),
            (typeof(MultiTapTrigger), typeof(TapTrigger), "double tap"),
            (typeof(RepeatTrigger), typeof(PulseTrigger), "repeats"),
            (typeof(ComboTrigger), typeof(SequenceTrigger), "sequence"),
        };
        foreach (var (old, replacement, words) in pairs)
        {
            BindingEditing.SupersededBy(old).Should().Be(replacement);
            StackEntryInfo.SummaryOf(replacement).Should().NotBeEmpty();
            StackEntryInfo.Matches(replacement, words).Should().BeTrue($"searching \"{words}\" finds {replacement.Name} in place of {old.Name}");
            if (old == typeof(RotationSmoothingModifier))
                StackEntryInfo.CategoryOf(replacement).Should().Be("Smoothing", "listed under Smoothing, not Rotation, where the old type was");
            else
                StackEntryInfo.CategoryOf(replacement).Should().Be(StackEntryInfo.CategoryOf(old), $"{replacement.Name} is listed where {old.Name} was");
        }
    }

    [Fact]
    public void ConditionTrigger_DockCard_SaysWhatItDoesWithWhichCondition()
    {
        var shift = Make.Action("shift");
        var old = new ChordTrigger { ChordAction = shift };
        DockCard(old).Should().Be("Require: shift triggered");
        DockCard(MigrateChord(old)).Should().Be("Require: shift triggered", "the replacement's card reads as the chord's did");
        DockCard(MigrateBlocker(new ChordBlockerTrigger { BlockingAction = shift })).Should().Be("Block: shift triggered");
        DockCard(new ConditionTrigger { Mode = ConditionTriggerMode.Fire, CheckAt = ConditionCheck.AtPress, Condition = ActionHeldCondition.Of(shift) })
            .Should().Be("Fire: shift held · checked at press");
        DockCard(new ConditionTrigger()).Should().Be("Require: (no condition)");
        // A condition made in place shows what it asks wherever a card lists it (a Branch modifier's When).
        var dock = typeof(InputPlayer).Assembly.GetType("GodotEnhancedInput.EnhancedInputDock");
        var format = dock.GetMethod("Format", BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(Variant) }, null);
        format.Invoke(null, new object[] { Variant.From<GodotObject>(ActionHeldCondition.Of(shift)) }).Should().Be("shift held");
        format.Invoke(null, new object[] { Variant.From<GodotObject>(new ActionHeldCondition { ResourceName = "aiming" }) }).Should().Be("aiming", "a named one by its name");
    }

    // ------------------------------------------------------------------
    //  Predicate
    // ------------------------------------------------------------------

    [Theory]
    [InlineData(TriggerRole.Explicit, 1)]
    [InlineData(TriggerRole.Implicit, 2)]
    [InlineData(TriggerRole.Blocker, 3)]
    [InlineData(TriggerRole.Implicit, 4)]
    public void Predicate_WithACondition_IsAConditionTriggerInItsRolesMode(TriggerRole role, int seed)
    {
        var r = new Random(seed);
        var aim = Make.Action("aim");
        var fire = Make.Action("fire");
        var old = new PredicateTrigger { Condition = ActionHeldCondition.Of(aim), TriggerRole = role };
        if (seed == 4) old.CheckAt = ConditionCheck.AtPress;
        var replacement = MigratePredicate(old);
        replacement.Role.Should().Be(role);
        ActionBinding[] More() => new[] { Make.Bind(aim, Key.A) };
        Resource[] Own(Resource predicate) => role == TriggerRole.Explicit ? new[] { predicate } : new[] { predicate, new PressedTrigger() };
        using var twin = new Twin(Make.Bind(fire, Key.Space, Own(old)), Make.Bind(fire, Key.Space, Own(replacement)), More);
        for (int i = 0; i < 1000; i++)
        {
            twin.Mash(r, 0.1, Key.A, Key.Space);
            twin.Tick(1, Dt(r));
        }
        twin.Seen(fire).Should().Contain(TriggerPhase.Triggered);
        // Scheduling differs, results do not (above): the old type is unknown to the read scheduler (evaluated at every
        // step); the condition trigger is known, and evaluated when aim changes and at the frame's end.
        Reads(old).Known.Should().BeFalse();
        Reads(replacement).Known.Should().BeTrue();
        Reads(replacement).Actions.Should().Equal(aim);
        replacement.ReadsOtherActions.Should().Be(old.ReadsOtherActions);
    }

    [Theory]
    [InlineData(TriggerRole.Explicit)]
    [InlineData(TriggerRole.Implicit)]
    [InlineData(TriggerRole.Blocker)]
    public void Predicate_ABoolRule_IsAPredicateCondition(TriggerRole role)
    {
        var r = new Random((int)role + 10);
        bool grounded = false;
        var fire = Make.Action("fire");
        var old = new PredicateTrigger { TriggerRole = role, Evaluator = _ => grounded ? TriggerPhase.Triggered : TriggerPhase.Idle };
        var replacement = MigratePredicate(old, _ => grounded);
        Resource[] Own(Resource predicate) => role == TriggerRole.Explicit ? new[] { predicate } : new[] { predicate, new PressedTrigger() };
        using var twin = new Twin(Make.Bind(fire, Key.Space, Own(old)), Make.Bind(fire, Key.Space, Own(replacement)));
        for (int i = 0; i < 1000; i++)
        {
            if (r.NextDouble() < 0.05) grounded = !grounded;
            twin.Mash(r, 0.1, Key.Space);
            twin.Tick(1, Dt(r));
        }
        twin.Seen(fire).Should().Contain(TriggerPhase.Triggered);
        Reads(replacement).Should().BeEquivalentTo(Reads(old), "code: read at every step, by both");
        replacement.ReadsOtherActions.Should().Be(old.ReadsOtherActions);
        // The validator cannot see into code: nothing to report for either.
        TriggerIssues(replacement, fire).Should().Equal(TriggerIssues(old, fire));
    }

    [Fact]
    public void Predicate_WithNothingSet_IsIdle_AndOnlyTheReplacementIsReported()
    {
        var fire = Make.Action("fire");
        var old = new PredicateTrigger();
        var replacement = MigratePredicate(old);
        using var twin = new Twin(Make.Bind(fire, Key.Space, old), Make.Bind(fire, Key.Space, replacement));
        for (int i = 0; i < 20; i++) twin.Press(Key.Space).Tick().Release(Key.Space).Tick();
        twin.Seen(fire).Should().Equal(TriggerPhase.Idle);
        TriggerIssues(old, fire).Should().BeEmpty("the old type assumed code it could not see");
        TriggerIssues(replacement, fire).Select(i => i.Rule).Should().Equal(IssueRules.MissingCondition);
    }

    /// <summary>A rule written as code that uses what only a trigger is given: the phase it returns, the value, its memory.</summary>
    private static TriggerPhase Charge(TriggerContext context)
    {
        // Ongoing while pushed past 0.3 for under 0.25 s, triggered after, idle when let go; the memory keeps the time.
        if (context.Magnitude < 0.3f)
        {
            context.Memory.Timer = 0;
            return TriggerPhase.Idle;
        }
        context.Memory.Timer += context.Delta;
        return context.Memory.Timer < 0.25 ? TriggerPhase.Ongoing : TriggerPhase.Triggered;
    }

    /// <summary>
    /// What a condition cannot say, so a PredicateTrigger whose code returns Ongoing or reads the binding's value is
    /// replaced by a trigger of the project's own (Predicate_ATriggerOfYourOwn_IsTheHonestReplacement), not by a
    /// Condition trigger: a condition answers true or false from the player, the action and the moment.
    /// </summary>
    [Fact]
    public void Predicate_PhaseAndValueRule_NeedsATriggerOfItsOwn()
    {
        var r = new Random(21);
        var throttle = Make.Action("throttle", ActionValueKind.Axis1D);
        var old = new PredicateTrigger { Evaluator = Charge };
        // The closest a condition gets: the action's own last value (one evaluation behind, of all its bindings combined).
        var attempt = MigratePredicate(old, c => c.Player.GetValue(c.Action).Magnitude >= 0.3f);
        using var twin = new Twin(Make.Bind(throttle, InputSource.ForVirtual("t"), old), Make.Bind(throttle, InputSource.ForVirtual("t"), attempt));
        var newPhases = new HashSet<TriggerPhase>();
        string firstDifference = null;
        for (int i = 0; i < 600; i++)
        {
            if (r.NextDouble() < 0.08) twin.Set("t", r.Next(3) == 0 ? 0f : F(r, 0f, 1f));
            twin.TickQuietly(1, Dt(r), ref firstDifference);
            twin.Seen(throttle).Add(twin.Old.Player.GetPhase(throttle));
            newPhases.Add(twin.New.Player.GetPhase(throttle));
        }
        twin.Seen(throttle).Should().Contain(TriggerPhase.Ongoing, "the code reports progress");
        newPhases.Should().NotContain(TriggerPhase.Ongoing, "a condition is only true or false");
        firstDifference.Should().NotBeNull();
    }

    [Fact]
    public void Predicate_ATriggerOfYourOwn_IsTheHonestReplacement()
    {
        foreach (var role in new[] { TriggerRole.Explicit, TriggerRole.Implicit, TriggerRole.Blocker })
        {
            var r = new Random(31 + (int)role);
            var throttle = Make.Action("throttle", ActionValueKind.Axis1D);
            var old = new PredicateTrigger { Evaluator = Charge, TriggerRole = role };
            var own = new CodeTrigger { Rule = Charge, RoleOf = role };
            Resource[] With(Resource trigger) => role == TriggerRole.Explicit ? new[] { trigger } : new[] { trigger, new DownTrigger() };
            using var twin = new Twin(Make.Bind(throttle, InputSource.ForVirtual("t"), With(old)), Make.Bind(throttle, InputSource.ForVirtual("t"), With(own)));
            for (int i = 0; i < 600; i++)
            {
                if (r.NextDouble() < 0.08) twin.Set("t", r.Next(3) == 0 ? 0f : F(r, 0f, 1f));
                twin.Tick(1, Dt(r));
            }
            if (role == TriggerRole.Explicit) twin.Seen(throttle).Should().Contain(new[] { TriggerPhase.Ongoing, TriggerPhase.Triggered });
            Reads(own).Should().BeEquivalentTo(Reads(old), "both unknown to the scheduler: evaluated at every step");
        }
    }

    // ------------------------------------------------------------------
    //  Timing triggers
    // ------------------------------------------------------------------

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void HoldRelease_IsHoldFiringOnRelease(int seed)
    {
        var r = new Random(seed);
        var old = new HoldReleaseTrigger();
        if (seed > 1) old.HoldSeconds = F(r, 0.1f, 0.6f);
        if (seed % 2 == 0) old.MaxSeconds = old.HoldSeconds + F(r, 0.1f, 0.4f);
        if (seed == 3) old.OneShot = true;   // means nothing on release, for both
        if (seed == 4)
        {
            old.ActuationThreshold = 0.6f;
            old.ReleaseThreshold = 0.3f;
        }
        var replacement = Migrate(old, new HoldTrigger());
        replacement.FireOnRelease.Should().BeTrue();

        var fire = Make.Action("fire", seed == 4 ? ActionValueKind.Axis1D : ActionValueKind.Digital);
        Func<InputSource> source = seed == 4 ? () => InputSource.ForVirtual("t") : () => InputSource.ForKey(Key.Space);
        using var twin = new Twin(Make.Bind(fire, source(), old), Make.Bind(fire, source(), replacement));
        void Down(bool on)
        {
            if (seed == 4) twin.Set("t", on ? 1f : 0f);
            else if (on) twin.Press(Key.Space);
            else twin.Release(Key.Space);
        }

        // Released early, one tick short, on the hold, one tick late, at and past the longest hold.
        int hold = (int)Math.Round(old.HoldSeconds / Rig.Dt);
        int max = old.MaxSeconds > 0 ? (int)Math.Round(old.MaxSeconds / Rig.Dt) : hold * 3;
        foreach (int ticks in new[] { 1, hold - 1, hold, hold + 1, max - 1, max, max + 1, max * 2 })
        {
            Down(true);
            twin.Tick(Math.Max(1, ticks));
            Down(false);
            twin.Tick(3);
        }
        if (seed == 4) twin.Each(p => p.Profile.SetSetting(InputTrigger.HoldTimeScaleSetting, 1.7));
        for (int i = 0; i < 1200; i++)
        {
            if (seed == 4)
            {
                if (r.NextDouble() < 0.06) twin.Set("t", F(r, 0f, 1f));   // the band between 0.3 and 0.6 too
            }
            else twin.Mash(r, 0.05, Key.Space);
            twin.Tick(1, Dt(r));
        }
        twin.Seen(fire).Should().Contain(new[] { TriggerPhase.Ongoing, TriggerPhase.Triggered });
    }

    [Theory]
    [InlineData(0.6f, 0.4f, CrossingDirection.WhileAbove, 1)]
    [InlineData(0.55f, 0.45f, CrossingDirection.WhileAbove, 2)]
    [InlineData(0.8f, 0.2f, CrossingDirection.WhileAbove, 3)]
    [InlineData(0.5f, 0f, CrossingDirection.WhileAbove, 4)]
    [InlineData(0.5f, 0.5f, CrossingDirection.WhileAbove, 5)]
    [InlineData(0.7f, 0.3f, CrossingDirection.Rising, 6)]
    [InlineData(0.7f, 0.3f, CrossingDirection.Falling, 7)]
    [InlineData(0.7f, 0.3f, CrossingDirection.Both, 8)]
    [InlineData(-1f, -1f, CrossingDirection.WhileAbove, 9)]
    [InlineData(-1f, -1f, CrossingDirection.WhileAbove, 10)]
    [InlineData(-1f, -1f, CrossingDirection.WhileAbove, 11)]
    [InlineData(-1f, -1f, CrossingDirection.WhileAbove, 12)]
    public void Hysteresis_IsThresholdWhileAboveWithItsBand(float press, float release, CrossingDirection direction, int seed)
    {
        var r = new Random(seed);
        if (press < 0f)
        {
            press = F(r, 0.05f, 1f);
            release = F(r, 0f, press);
        }
        var old = new HysteresisTrigger { PressThreshold = press, ReleaseThreshold = release, Direction = direction };
        var replacement = Migrate(old, new ThresholdTrigger());
        HysteresisStream(old, replacement, press, release, r, exactEdges: false);
    }

    [Theory]
    [InlineData(0.6f, 0.4f, 1)]
    [InlineData(0.55f, 0.45f, 2)]
    [InlineData(0.8f, 0.2f, 3)]
    [InlineData(0.5f, 0.5f, 4)]
    [InlineData(-1f, -1f, 5)]
    [InlineData(-1f, -1f, 6)]
    public void Hysteresis_IsDownWithAReleaseThreshold(float press, float release, int seed)
    {
        // For numbers, with the release level above zero: the base trigger's own band has the same edges exactly.
        var r = new Random(seed);
        if (press < 0f)
        {
            press = F(r, 0.05f, 1f);
            release = F(r, 0.01f, press);
        }
        var old = new HysteresisTrigger { PressThreshold = press, ReleaseThreshold = release };
        var replacement = new DownTrigger { ActuationThreshold = press, ReleaseThreshold = release };
        HysteresisStream(old, replacement, press, release, r, exactEdges: true);
    }

    /// <summary>
    /// Values at, and a hair either side of, the press and release levels (exactly, to the last bit, or 1e-5 off), at
    /// rest, between, and anything, both signs.
    /// </summary>
    private static void HysteresisStream(HysteresisTrigger old, InputTrigger replacement, float press, float release, Random r, bool exactEdges)
    {
        var trigger = Make.Action("trigger", ActionValueKind.Axis1D);
        using var twin = new Twin(Make.Bind(trigger, InputSource.ForVirtual("t"), old), Make.Bind(trigger, InputSource.ForVirtual("t"), replacement));
        var edges = exactEdges
            ? new[] { press, release, MathF.BitDecrement(press), MathF.BitIncrement(press), MathF.BitDecrement(release), MathF.BitIncrement(release), 0f, (press + release) * 0.5f }
            : new[] { press - 1e-5f, press + 1e-5f, release - 1e-5f, release + 1e-5f, 0f, (press + release) * 0.5f };
        edges = edges.Where(e => e >= 0f).ToArray();
        for (int i = 0; i < 1500; i++)
        {
            float v = r.Next(2) == 0 ? edges[r.Next(edges.Length)] : F(r, 0f, 1f);
            twin.Set("t", r.Next(2) == 0 ? v : -v);
            twin.Tick(1, Dt(r));
        }
        twin.Seen(trigger).Should().Contain(new[] { TriggerPhase.Idle, TriggerPhase.Triggered });
    }

    /// <summary>
    /// An accepted difference: as a Threshold trigger the levels become Threshold = (press + release) / 2 and Band = press -
    /// release, and Threshold ± Band / 2 can land one bit off them (0.8 / 0.2: off below 0.19999999 instead of below 0.2), so
    /// a value exactly one bit from a level may differ. For numbers, the Down trigger with a release threshold keeps the
    /// levels exactly (Hysteresis_IsDownWithAReleaseThreshold); that is the exact migration.
    /// </summary>
    [Fact]
    public void Hysteresis_AsThreshold_CanBeOneBitOffAtTheEdges_DownIsExact()
    {
        var old = new HysteresisTrigger { PressThreshold = 0.8f, ReleaseThreshold = 0.2f };
        var threshold = Migrate(old, new ThresholdTrigger());
        (threshold.Threshold - threshold.Band * 0.5f).Should().Be(MathF.BitDecrement(0.2f), "the off level lands one bit below 0.2");
        float justBelow = MathF.BitDecrement(0.2f);
        foreach (var (replacement, same) in new (InputTrigger, bool)[] { (threshold, false), (new DownTrigger { ActuationThreshold = 0.8f, ReleaseThreshold = 0.2f }, true) })
        {
            var trigger = Make.Action("trigger", ActionValueKind.Axis1D);
            using var twin = new Twin(Make.Bind(trigger, InputSource.ForVirtual("t"), old), Make.Bind(trigger, InputSource.ForVirtual("t"), replacement));
            string difference = null;
            twin.Set("t", 1f).TickQuietly(1, Rig.Dt, ref difference);
            twin.Set("t", justBelow).TickQuietly(1, Rig.Dt, ref difference).Should().Be(same, difference);
        }
    }

    /// <summary>
    /// An accepted difference (an old quirk): with the release level above the press level (0.3 / 0.7), a Hysteresis
    /// trigger held between them turns on and off every tick; the replacement (threshold halfway, no band) stays on.
    /// </summary>
    [Fact]
    public void Hysteresis_ReleaseAbovePress_FlickeredOnlyInTheOld_AnIntendedDifference()
    {
        var old = new HysteresisTrigger { PressThreshold = 0.3f, ReleaseThreshold = 0.7f };
        var replacement = Migrate(old, new ThresholdTrigger());
        var trigger = Make.Action("trigger", ActionValueKind.Axis1D);
        using var twin = new Twin(Make.Bind(trigger, InputSource.ForVirtual("t"), old), Make.Bind(trigger, InputSource.ForVirtual("t"), replacement));
        var oldPhases = new List<TriggerPhase>();
        var newPhases = new List<TriggerPhase>();
        string difference = null;
        twin.Set("t", 0.5f);
        for (int i = 0; i < 6; i++)
        {
            twin.TickQuietly(1, Rig.Dt, ref difference);
            oldPhases.Add(twin.Old.Player.GetPhase(trigger));
            newPhases.Add(twin.New.Player.GetPhase(trigger));
        }
        oldPhases.Should().Contain(TriggerPhase.Idle).And.Contain(TriggerPhase.Triggered, "the old one flickers");
        newPhases.Should().OnlyContain(p => p == TriggerPhase.Triggered, "the replacement stays on");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void MultiTap_IsTapWithMoreThanOneTap(int seed)
    {
        var r = new Random(seed);
        var old = new MultiTapTrigger();
        if (seed == 2)
        {
            old.Taps = 3;
            old.TapSeconds = F(r, 0.1f, 0.3f);
            old.GapSeconds = F(r, 0.15f, 0.4f);
        }
        if (seed == 3) old.Exclusive = true;
        if (seed == 4)
        {
            old.Taps = 4;
            old.TapSeconds = 0f;   // mashing: presses of any length
        }
        if (seed == 5) old.MaxDistance = 25f;
        var replacement = Migrate(old, new TapTrigger());
        replacement.Taps.Should().Be(old.Taps);

        var tap = Make.Action("tap");
        var single = Make.Action("single");
        bool mouse = seed == 5;
        // With the mouse: a single exclusive tap on the same button pairs with the double tap (and takes its distance).
        Func<InputSource> source = mouse ? () => InputSource.ForMouseButton(MouseButton.Left) : () => InputSource.ForKey(Key.Space);
        ActionBinding[] More() => mouse ? new[] { Make.Bind(single, InputSource.ForMouseButton(MouseButton.Left), new TapTrigger { Exclusive = true }) } : Array.Empty<ActionBinding>();
        using var twin = new Twin(Make.Bind(tap, source(), old), Make.Bind(tap, source(), replacement), More, single);
        if (seed == 4) twin.Each(p => p.Profile.SetSetting(InputTrigger.TapTimeScaleSetting, 1.5));
        var at = Vector2.Zero;
        void Button(bool pressed)
        {
            if (!mouse)
            {
                if (pressed) twin.Press(Key.Space);
                else twin.Release(Key.Space);
                return;
            }
            var position = at;
            twin.Feed(() => new InputEventMouseMotion { Position = position, GlobalPosition = position });
            twin.Feed(() => new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = pressed, Position = position, GlobalPosition = position });
        }
        for (int i = 0; i < 250; i++)
        {
            if (mouse && r.Next(3) == 0) at = new Vector2(F(r, 0, 60), F(r, 0, 60));
            Button(true);
            twin.Tick(1 + r.Next(r.Next(4) == 0 ? 30 : 12), Dt(r));
            Button(false);
            twin.Tick(1 + r.Next(r.Next(4) == 0 ? 40 : 15), Dt(r));
        }
        twin.Seen(tap).Should().Contain(new[] { TriggerPhase.Ongoing, TriggerPhase.Triggered });
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void Repeat_IsPulseWithItsDelayAndLimitCounted(int seed)
    {
        var r = new Random(seed);
        var old = new RepeatTrigger();
        if (seed == 2) old.TriggerOnPress = false;
        if (seed == 3) old.MaxRepeats = 3;
        if (seed == 4)
        {
            old.MaxRepeats = 2;
            old.TriggerOnPress = false;
            old.InitialDelaySeconds = F(r, 0.1f, 0.6f);
            old.IntervalSeconds = F(r, 0.03f, 0.2f);
        }
        if (seed == 5)
        {
            old.MaxRepeats = 4;
            old.MaxPulses = 1;   // inherited and ignored by the old type: the migration does not carry it
        }
        var replacement = MigrateRepeat(old);
        replacement.InitialDelaySeconds.Should().Be(old.InitialDelaySeconds, "the old type's own defaults (0.4 s, 0.08 s) are carried");
        replacement.IntervalSeconds.Should().Be(old.IntervalSeconds);

        var scroll = Make.Action("scroll");
        using var twin = new Twin(Make.Bind(scroll, Key.Down, old), Make.Bind(scroll, Key.Down, replacement));
        if (seed == 5)
            twin.Each(p =>
            {
                p.Profile.SetSetting(InputTrigger.HoldTimeScaleSetting, 0.6);
                p.Profile.SetSetting(InputTrigger.RepeatTimeScaleSetting, 1.8);
            });
        // A long hold (past the limit), a short one, one across the first delay; then any.
        foreach (int ticks in new[] { 150, 3, 24, 25, 26 })
        {
            twin.Press(Key.Down).Tick(ticks);
            twin.Release(Key.Down).Tick(5);
        }
        for (int i = 0; i < 1500; i++)
        {
            twin.Mash(r, 0.03, Key.Down);
            twin.Tick(1, Dt(r));
        }
        twin.Seen(scroll).Should().Contain(new[] { TriggerPhase.Ongoing, TriggerPhase.Triggered });
    }

    // ------------------------------------------------------------------
    //  Combos and their macros
    // ------------------------------------------------------------------

    private sealed class ComboKit
    {
        public readonly EnhancedInputAction A = Make.Action("a"), B = Make.Action("b"), C = Make.Action("c"), Stop = Make.Action("stop");
        public readonly EnhancedInputAction Special = Make.Action("special");
        public Func<EnhancedInputAction, Resource> TriggerOf = _ => new PressedTrigger();

        public static readonly Key[] Keys = { Key.J, Key.K, Key.L, Key.Semicolon };

        public ActionBinding[] Bindings() => new[]
        {
            Make.Bind(A, Key.J, TriggerOf(A)), Make.Bind(B, Key.K, TriggerOf(B)), Make.Bind(C, Key.L, TriggerOf(C)), Make.Bind(Stop, Key.Semicolon, TriggerOf(Stop)),
        };

        public Twin Twin(ComboTrigger combo, InputSequence sequence = null)
            => new(Make.Bind(Special, InputSource.Nothing(), combo), Make.Bind(Special, InputSource.Nothing(), new SequenceTrigger { Sequence = sequence ?? SequenceBuilder.FromCombo(combo) }),
                Bindings, WatchSteps ? new[] { A, B, C } : Array.Empty<EnhancedInputAction>());

        public bool WatchSteps = true;
    }

    /// <summary>
    /// Every combo setting at once, drawn from the seed: strict or loose order, a tolerance or none, time limits or none,
    /// steps completing on one event, several, Ongoing or none, cancel actions. c is a hold (0.1 s), so it has every event.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(13)]
    [InlineData(14)]
    [InlineData(15)]
    [InlineData(16)]
    public void Combo_AnySettings_IsTheMacroItConvertsTo(int seed)
    {
        var (combo, paths) = ComboAgainstMacro(seed, 5000);
        // The stream went through the macro's paths, not only its idle and waiting phases: it completed, broke out of turn
        // with Strict Order, and took early steps with a tolerance (timeouts: see the next test).
        if (combo.Steps.All(step => step.CompletesOn != ActionEvents.None)) paths.Completions.Should().BePositive("the stream completes it now and then");
        if (combo.IgnoreOutOfOrder) paths.OutOfTurn.Should().Be(0);
        else paths.OutOfTurn.Should().BePositive("a stray step action breaks it now and then");
        if (combo.ToleranceSeconds > 0f) paths.Early.Should().BePositive("steps close together swap now and then");
        else paths.Early.Should().Be(0, "without a tolerance no step comes early");
    }

    /// <summary>
    /// Timeouts, and a first step's press on the very step a run times out, are rarer in a random stream (a quick stream
    /// keeps up with the time limits, and a stray restarts a strict run first): over the seeds with time limits, both
    /// happen, and the macro starts the new run at once as the combo does.
    /// </summary>
    [Fact]
    public void Combo_AnySettings_SomeRunsTimeOut_AndRestartWithALatePress()
    {
        int timedOut = 0, late = 0;
        for (int seed = 9; seed <= 16; seed++)
        {
            var paths = ComboAgainstMacro(seed, 5000).Paths;
            timedOut += paths.TimedOut;
            late += paths.LatePress;
        }
        timedOut.Should().BePositive();
        late.Should().BePositive();
    }

    private readonly record struct MacroPaths(int Completions, int OutOfTurn, int TimedOut, int LatePress, int Early);

    private static (ComboTrigger Combo, MacroPaths Paths) ComboAgainstMacro(int seed, int ticks)
    {
        var r = new Random(seed);
        var kit = new ComboKit();
        kit.TriggerOf = action => action == kit.C ? new HoldTrigger { HoldSeconds = 0.1f } : new PressedTrigger();
        var combo = new ComboTrigger
        {
            IgnoreOutOfOrder = seed % 2 == 0,
            ToleranceSeconds = seed % 4 >= 2 ? F(r, 0.03f, 0.25f) : 0f,
        };
        var pool = new[] { kit.A, kit.B, kit.C };
        // On the pressed actions: Triggered, Started, Completed, several. On the hold: Triggered too (counted at every
        // step it stays triggered), Ongoing, several, none.
        var pressed = new[] { ActionEvents.Triggered, ActionEvents.Started, ActionEvents.Completed, ActionEvents.Started | ActionEvents.Completed, ActionEvents.Triggered | ActionEvents.Canceled };
        var held = new[] { ActionEvents.Started, ActionEvents.Triggered, ActionEvents.Ongoing, ActionEvents.Completed, ActionEvents.Canceled, ActionEvents.Ongoing | ActionEvents.Completed, ActionEvents.Triggered | ActionEvents.Canceled, ActionEvents.None };
        int steps = 2 + r.Next(3);
        bool limits = seed > 8;
        for (int i = 0; i < steps; i++)
        {
            var action = pool[r.Next(pool.Length)];
            var on = action == kit.C ? held[r.Next(held.Length)] : pressed[r.Next(pressed.Length)];
            combo.Steps.Add(ComboStep.Create(action, on, limits ? F(r, 0.2f, 0.8f) : 0f));
        }
        if (seed % 3 == 0) combo.CancelActions.Add(kit.Stop);
        var sequence = SequenceBuilder.FromCombo(combo);
        sequence.StrictOrder.Should().Be(!combo.IgnoreOutOfOrder);
        sequence.ToleranceSeconds.Should().Be(combo.ToleranceSeconds);

        // How the macro's runs went, from its steps: breaks out of turn, timeouts that a late press restarted at once, and
        // steps that came early (more than one step passed in one evaluation step, which only the tolerance does).
        int outOfTurn = 0, timedOut = 0, latePress = 0, early = 0, previous = 1, completions = 0;
        sequence.Stepped += (_, run) =>
        {
            int at = run.Frontier.Count > 0 ? run.Frontier[0] : -1;
            switch (run.LastBreak)
            {
                case SequenceBreak.OutOfTurn: outOfTurn++; break;
                case SequenceBreak.TimedOut:
                    timedOut++;
                    if (run.Started) latePress++;
                    break;
                case SequenceBreak.None:
                    // Nodes: the start, the steps 1 to n, the end. A completion passes the rest of the steps.
                    int passed = run.Completions > completions ? steps + 1 - previous : at > previous ? at - previous : 0;
                    if (passed >= 2) early++;
                    break;
            }
            run.LastBreak = SequenceBreak.None;   // read once (the test view does the same)
            previous = at;
            completions = run.Completions;
        };
        kit.WatchSteps = false;
        using var twin = kit.Twin(combo, sequence);
        for (int i = 0; i < ticks; i++)
        {
            twin.Mash(r, 0.1, ComboKit.Keys);
            twin.Tick(1, Dt(r));
        }
        twin.Seen(kit.Special).Should().Contain(TriggerPhase.Ongoing);
        if (completions > 0) twin.Seen(kit.Special).Should().Contain(TriggerPhase.Triggered);
        return (combo, new MacroPaths(completions, outOfTurn, timedOut, latePress, early));
    }

    [Theory]
    [InlineData(ActionEvents.Triggered)]
    [InlineData(ActionEvents.Started)]
    [InlineData(ActionEvents.Completed)]
    [InlineData(ActionEvents.Canceled)]
    public void Combo_StepsInAndOutOfTime_AndCancel_MatchTheMacro(ActionEvents completesOn)
    {
        // a, then b within 0.3 s (18 ticks); stop cancels. b is a hold of 0.1 s (6 ticks), so it has all four events.
        var kit = new ComboKit();
        kit.TriggerOf = action => action == kit.B ? new HoldTrigger { HoldSeconds = 0.1f } : new PressedTrigger();
        var combo = new ComboTrigger();
        combo.Steps.Add(ComboStep.Create(kit.A));
        combo.Steps.Add(ComboStep.Create(kit.B, completesOn, 0.3f));
        combo.CancelActions.Add(kit.Stop);
        using var twin = kit.Twin(combo);

        void Run(int gap, int holdB, bool cancel)
        {
            twin.Press(Key.J).Tick().Release(Key.J);
            if (cancel)
            {
                twin.Tick(2);
                twin.Press(Key.Semicolon).Tick().Release(Key.Semicolon);
            }
            twin.Tick(Math.Max(0, gap - 1));
            twin.Press(Key.K).Tick(holdB).Release(Key.K).Tick(30);
        }
        foreach (int gap in new[] { 1, 5, 11, 12, 13, 17, 18, 19, 25 })
            foreach (int hold in new[] { 2, 8 })
                Run(gap, hold, cancel: false);
        Run(5, 8, cancel: true);
        twin.Seen(kit.Special).Should().Contain(new[] { TriggerPhase.Ongoing, TriggerPhase.Triggered });
    }

    [Fact]
    public void Combo_ReadsAndValidator_MatchTheMacro()
    {
        var kit = new ComboKit();
        var combo = new ComboTrigger();
        combo.Steps.Add(ComboStep.Create(kit.A));
        combo.Steps.Add(ComboStep.Create(kit.B));
        combo.CancelActions.Add(kit.Stop);
        var macro = new SequenceTrigger { Sequence = SequenceBuilder.FromCombo(combo) };

        macro.ReadsOtherActions.Should().Be(combo.ReadsOtherActions);
        BindingValidator.FiresWithoutInput(new InputTrigger[] { macro }).Should().Be(BindingValidator.FiresWithoutInput(new InputTrigger[] { combo }));
        var (oldReads, newReads) = (Reads(combo), Reads(macro));
        newReads.Actions.Should().BeEquivalentTo(oldReads.Actions, "the macro is scheduled after the same step and cancel actions");
        newReads.Inputs.Should().BeEquivalentTo(oldReads.Inputs);
        newReads.Known.Should().Be(oldReads.Known);

        // All bound: nothing to report on either. A step not bound: the same warning and rule.
        List<(IssueSeverity, string, string)> Issues(InputTrigger trigger, params ActionBinding[] bound)
        {
            var binding = Make.Bind(kit.Special, InputSource.Nothing(), trigger);
            return BindingValidator.Validate(new[] { Make.Context("V", new[] { binding }.Concat(bound).ToArray()) })
                .Where(i => i.Binding == binding).Select(i => (i.Severity, i.Rule, i.Message)).ToList();
        }
        var all = kit.Bindings();
        Issues(macro, all).Should().Equal(Issues(combo, all));
        var withoutB = all.Where(b => b.Action != kit.B).ToArray();
        Issues(macro, withoutB).Select(i => (i.Item1, i.Item2)).Should().Equal(Issues(combo, withoutB).Select(i => (i.Item1, i.Item2)));

        // No steps: an error on both, and neither fires.
        var empty = new ComboTrigger();
        var emptyMacro = new SequenceTrigger { Sequence = SequenceBuilder.FromCombo(empty) };
        Issues(empty, all).Should().Contain(i => i.Item1 == IssueSeverity.Error && i.Item2 == IssueRules.EmptyCombo);
        Issues(emptyMacro, all).Should().Contain(i => i.Item1 == IssueSeverity.Error && i.Item2 == IssueRules.SequenceNoSteps);
        using (var twin = kit.Twin(empty))
        {
            var r = new Random(5);
            for (int i = 0; i < 300; i++) twin.Mash(r, 0.2, ComboKit.Keys).Tick();
            twin.Seen(kit.Special).Should().Equal(TriggerPhase.Idle);
        }

        // An empty step: an error on both.
        var incomplete = new ComboTrigger();
        incomplete.Steps.Add(ComboStep.Create(kit.A));
        incomplete.Steps.Add(null);
        var incompleteMacro = new SequenceTrigger { Sequence = SequenceBuilder.FromCombo(incomplete) };
        Issues(incompleteMacro, all).Select(i => i.Item1).Should().Contain(IssueSeverity.Error);
        Issues(incomplete, all).Select(i => i.Item1).Should().Contain(IssueSeverity.Error);
    }

    [Fact]
    public void Combo_WithNoSteps_IsAnErrorAsAMacroToo()
    {
        var kit = new ComboKit();
        var emptyMacro = new SequenceTrigger { Sequence = SequenceBuilder.FromCombo(new ComboTrigger()) };
        var binding = Make.Bind(kit.Special, InputSource.Nothing(), emptyMacro);
        BindingValidator.Validate(new[] { Make.Context("V", new[] { binding }.Concat(kit.Bindings()).ToArray()) })
            .Where(i => i.Binding == binding).Select(i => i.Severity).Should().Contain(IssueSeverity.Error);
    }

    [Fact]
    public void Combo_StepSettings_CarryOverToTheMacrosSteps()
    {
        var kit = new ComboKit();
        var combo = new ComboTrigger();
        combo.Steps.Add(ComboStep.Create(kit.A, ActionEvents.Started, 0.7f));
        combo.Steps.Add(ComboStep.Create(kit.B, ActionEvents.Triggered, 0.4f));
        combo.Steps.Add(ComboStep.Create(kit.C, ActionEvents.Completed, 0f));
        combo.Steps.Add(ComboStep.Create(kit.A, ActionEvents.Canceled, 1.2f));
        var steps = SequenceBuilder.FromCombo(combo).Nodes.OfType<PressNode>().ToList();
        steps.Select(s => s.Action).Should().Equal(kit.A, kit.B, kit.C, kit.A);
        steps.Should().OnlyContain(s => s.Source == StepSource.Action);
        steps.Select(s => s.ActionMoment).Should().Equal(ActionStepMoment.Started, ActionStepMoment.AnyOf, ActionStepMoment.Completed, ActionStepMoment.Canceled);
        steps[1].AnyOfEvents.Should().Be(ActionEvents.Triggered, "a combo counted Triggered at every step it happened, as Any Of does");
        steps.Select(s => s.MaxSeconds).Should().Equal(new[] { 0f, 0.4f, 0f, 1.2f }, "a step's time limit is its window; the first step has none, as in the combo");
    }

    /// <summary>
    /// Reading an action evaluates it at that step of the frame. A combo read every step's action whenever it ran; its
    /// macro does too (it has Restart With Late Press on, which watches every step's action), so the step actions' own
    /// phases and events stay as they were, also with several inputs in one frame.
    /// </summary>
    [Fact]
    public void Combo_StepActions_KeepTheirPhasesInTheMacro()
    {
        var kit = new ComboKit();
        var combo = new ComboTrigger();
        combo.Steps.Add(ComboStep.Create(kit.A, timeLimit: 0f));
        combo.Steps.Add(ComboStep.Create(kit.B, timeLimit: 0f));
        using var twin = kit.Twin(combo);   // watches a, b and c too
        twin.Tick();
        twin.Press(Key.J).Press(Key.K).Tick();   // a and b in the same frame
        twin.Release(Key.J).Release(Key.K).Tick(3);
        var r = new Random(3);
        for (int i = 0; i < 2000; i++)
        {
            twin.Mash(r, 0.12, ComboKit.Keys);
            twin.Tick(1, Dt(r));
        }
    }

    [Fact]
    public void Combo_AStepOutOfTurn_RestartsTheMacroToo()
    {
        var kit = new ComboKit();
        var combo = new ComboTrigger();
        combo.Steps.Add(ComboStep.Create(kit.A));
        combo.Steps.Add(ComboStep.Create(kit.B, timeLimit: 0.5f));
        SequenceBuilder.FromCombo(combo).StrictOrder.Should().BeTrue("IgnoreOutOfOrder off");
        using var twin = kit.Twin(combo);
        // a, a again 0.4 s later (restarts the run from it), b 0.4 s after that: in time from the second a, so it fires.
        twin.Press(Key.J).Tick().Release(Key.J).Tick(23);
        twin.Press(Key.J).Tick().Release(Key.J).Tick(23);
        twin.Press(Key.K).Tick().Release(Key.K).Tick(5);
        twin.Seen(kit.Special).Should().Contain(TriggerPhase.Triggered);
        // a, c, b, c: the stray c breaks a run of a, b, c, so the last c does not complete it.
        var three = new ComboTrigger();
        three.Steps.Add(ComboStep.Create(kit.A, timeLimit: 0f));
        three.Steps.Add(ComboStep.Create(kit.B, timeLimit: 0f));
        three.Steps.Add(ComboStep.Create(kit.C, timeLimit: 0f));
        using var other = kit.Twin(three);
        foreach (var key in new[] { Key.J, Key.L, Key.K, Key.L })
            other.Press(key).Tick().Release(key).Tick(3);
        other.Seen(kit.Special).Should().NotContain(TriggerPhase.Triggered);
    }

    [Fact]
    public void Combo_Tolerance_LetsNearStepsSwapInTheMacroToo()
    {
        var kit = new ComboKit();
        var combo = new ComboTrigger { ToleranceSeconds = 0.1f };
        combo.Steps.Add(ComboStep.Create(kit.A));
        combo.Steps.Add(ComboStep.Create(kit.B));
        using var twin = kit.Twin(combo);
        SequenceBuilder.FromCombo(combo).ToleranceSeconds.Should().Be(0.1f);
        // b two ticks before a: within the tolerance, so a completes it at once.
        twin.Press(Key.K).Tick().Release(Key.K).Tick(2);
        twin.Press(Key.J).Tick().Release(Key.J).Tick(5);
        twin.Seen(kit.Special).Should().Contain(TriggerPhase.Triggered);
    }

    [Fact]
    public void Combo_SeveralCompletingEvents_CountInTheMacroToo()
    {
        var kit = new ComboKit();
        var combo = new ComboTrigger();
        combo.Steps.Add(ComboStep.Create(kit.A));
        combo.Steps.Add(ComboStep.Create(kit.B, ActionEvents.Started | ActionEvents.Completed, 0f));
        combo.Steps.Add(ComboStep.Create(kit.C, ActionEvents.Ongoing, 0f));
        kit.TriggerOf = action => action == kit.B || action == kit.C ? new HoldTrigger { HoldSeconds = 0.2f } : new PressedTrigger();
        using var twin = kit.Twin(combo);
        twin.Press(Key.J).Tick().Release(Key.J).Tick(2);
        twin.Press(Key.K).Tick(2).Release(Key.K).Tick(2);   // b started (and canceled): enough for the combo's step
        twin.Press(Key.L).Tick(2).Release(Key.L).Tick(5);   // c ongoing
        twin.Seen(kit.Special).Should().Contain(TriggerPhase.Triggered);
    }

    /// <summary>
    /// A combo step on Triggered counted its action's Triggered event at every step it happened, so a step action that
    /// stays triggered (a Down trigger held) completed the next step at once, and one held "a" did "a, a". FromCombo makes
    /// such a step Any Of with Triggered, which counts the same way, so the macro does too, with Strict Order on and off.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Combo_AHeldStepAction_CountsAtEveryStepInTheMacroToo(bool ignoreOutOfOrder)
    {
        var kit = new ComboKit { TriggerOf = _ => new DownTrigger() };
        var combo = new ComboTrigger { IgnoreOutOfOrder = ignoreOutOfOrder };
        combo.Steps.Add(ComboStep.Create(kit.A, timeLimit: 0f));
        combo.Steps.Add(ComboStep.Create(kit.A, timeLimit: 0f));
        combo.Steps.Add(ComboStep.Create(kit.B, timeLimit: 0f));
        SequenceBuilder.FromCombo(combo).Nodes.OfType<PressNode>().Should().OnlyContain(p => p.ActionMoment == ActionStepMoment.AnyOf && p.AnyOfEvents == ActionEvents.Triggered);
        using var twin = kit.Twin(combo);   // watches a, b and c too
        twin.Tick();
        twin.Press(Key.J).Tick(5).Release(Key.J).Tick(2);
        twin.Press(Key.K).Tick(3).Release(Key.K).Tick(5);
        twin.Press(Key.J).Tick().Release(Key.J).Tick().Press(Key.J).Press(Key.K).Tick(2).Release(Key.J).Release(Key.K).Tick(3);
        var r = new Random(11);
        for (int i = 0; i < 1500; i++)
        {
            twin.Mash(r, 0.1, ComboKit.Keys);
            twin.Tick(1, Dt(r));
        }
        twin.Seen(kit.Special).Should().Contain(new[] { TriggerPhase.Ongoing, TriggerPhase.Triggered });
    }

    [Fact]
    public void Combo_FirstStepOnTheTickARunTimesOut_StartsANewRunInBoth()
    {
        var kit = new ComboKit();
        var combo = new ComboTrigger();
        combo.Steps.Add(ComboStep.Create(kit.A));
        combo.Steps.Add(ComboStep.Create(kit.B, timeLimit: 0.2f));   // 12 ticks
        using var twin = kit.Twin(combo);
        twin.Press(Key.J).Tick().Release(Key.J).Tick(12);
        twin.Press(Key.J).Tick().Release(Key.J).Tick(2);   // the tick the first run times out
        twin.Press(Key.K).Tick().Release(Key.K).Tick(5);
        twin.Seen(kit.Special).Should().Contain(TriggerPhase.Triggered, "the a pressed as the first run timed out starts a new one, in both");
    }
}

/// <summary>
/// A trigger of a project's own whose logic is code, as a PredicateTrigger's evaluator was: it gets the whole context
/// (value, magnitude, delta, player, memory) and returns any phase, with a role of its choosing.
/// </summary>
public partial class CodeTrigger : InputTrigger
{
    public Func<TriggerContext, TriggerPhase> Rule { get; set; }
    public TriggerRole RoleOf { get; set; } = TriggerRole.Explicit;

    public override TriggerRole Role => RoleOf;
    public override bool ReadsOtherActions => true;

    protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
        => Rule != null ? Rule(context) : TriggerPhase.Idle;
}
