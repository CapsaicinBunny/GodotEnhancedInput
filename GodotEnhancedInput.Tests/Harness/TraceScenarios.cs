using Godot;

namespace GodotEnhancedInput.Tests.Harness;

/// <summary>
/// The resources a trace plays against: actions, contexts and layouts, shared by every user (as a game shares its action
/// definitions), plus the contexts each user starts with. Built fresh for every run.
/// </summary>
public sealed class TraceScenario
{
    public string Name { get; init; }
    public List<EnhancedInputAction> Actions { get; } = new();
    public Dictionary<string, EnhancedInputMappingContext> Contexts { get; } = new();
    public Dictionary<string, InputBindingLayout> Layouts { get; } = new();
    public List<(string Context, int Priority)> Startup { get; } = new();

    public EnhancedInputAction Action(string name) => Actions.Find(a => a.Name == name)
        ?? throw new KeyNotFoundException($"scenario '{Name}' has no action '{name}'");

    public EnhancedInputAction Add(EnhancedInputAction action)
    {
        Actions.Add(action);
        return action;
    }
}

/// <summary>The scenarios traces name.</summary>
public static class TraceScenarios
{
    private static readonly Dictionary<string, Func<TraceScenario>> Builders = new()
    {
        ["standard"] = Standard,
    };

    public static TraceScenario Build(string name)
        => Builders.TryGetValue(name ?? string.Empty, out var build) ? build() : throw new KeyNotFoundException($"no trace scenario '{name}'");

    /// <summary>The keys the standard scenario reads (what generated traces press).</summary>
    public static readonly Key[] StandardKeys = { Key.Space, Key.F, Key.T, Key.Shift, Key.W, Key.A, Key.S, Key.D, Key.Q, Key.E, Key.J, Key.Escape };

    /// <summary>The pad buttons the standard scenario reads.</summary>
    public static readonly JoyButton[] StandardButtons = { JoyButton.A, JoyButton.X, JoyButton.Y };

    /// <summary>The pad axes the standard scenario reads.</summary>
    public static readonly JoyAxis[] StandardAxes = { JoyAxis.LeftX, JoyAxis.LeftY, JoyAxis.RightX, JoyAxis.RightY };

    /// <summary>
    /// A small game: buttons with no trigger, a hold, a tap, a modifier-first chord, a two-step macro, a stick and keys
    /// for movement, mouse and stick look with action-level acceleration, a virtual throttle; a menu context that takes
    /// Space at a higher priority; a layout that moves Jump to J. Every action ends idle once its inputs are released.
    /// </summary>
    public static TraceScenario Standard()
    {
        var s = new TraceScenario { Name = "standard" };
        var gameplay = EnhancedInputMappingContext.Create("gameplay");
        var menu = EnhancedInputMappingContext.Create("menu");
        s.Contexts["gameplay"] = gameplay;
        s.Contexts["menu"] = menu;
        s.Startup.Add(("gameplay", 0));

        ActionBinding Bind(EnhancedInputMappingContext context, EnhancedInputAction action, InputSource source, string id, params Resource[] extras)
        {
            var binding = context.Add(action, source, extras);
            binding.Id = id;
            return binding;
        }

        var jump = s.Add(Make.Action("jump"));
        var jumpKey = Bind(gameplay, jump, InputSource.ForKey(Key.Space), "jump_key");
        jumpKey.RebindId = "jump";
        Bind(gameplay, jump, InputSource.ForJoyButton(JoyButton.A), "jump_pad");

        var fire = s.Add(Make.Action("fire"));
        Bind(gameplay, fire, InputSource.ForKey(Key.F), "fire_key", new HoldTrigger { HoldSeconds = 0.2f });
        Bind(gameplay, fire, InputSource.ForJoyButton(JoyButton.X), "fire_pad", new HoldTrigger { HoldSeconds = 0.2f });

        var tap = s.Add(Make.Action("tap"));
        Bind(gameplay, tap, InputSource.ForKey(Key.T), "tap_key", new TapTrigger { TapSeconds = 0.2f });
        Bind(gameplay, tap, InputSource.ForJoyButton(JoyButton.Y), "tap_pad", new TapTrigger { TapSeconds = 0.2f });

        var shift = s.Add(Make.Action("shift"));
        Bind(gameplay, shift, InputSource.ForKey(Key.Shift), "shift_key");

        var dash = s.Add(Make.Action("dash"));
        Bind(gameplay, dash, InputSource.ForKey(Key.Space), "dash_chord").When(ActionHeldCondition.Of(shift), atPress: true);

        var move = s.Add(Make.Action("move", ActionValueKind.Axis2D));
        Bind(gameplay, move, InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D), "move_keys");
        Bind(gameplay, move, InputSource.ForJoyStick(JoyStickSide.Left), "move_stick", new DeadzoneModifier { Lower = 0.2f });

        var look = s.Add(Make.Action("look", ActionValueKind.Axis2D));
        look.Modifiers.Add(new AccelerationModifier { Acceleration = 0.002f, MaxGain = 3f });
        Bind(gameplay, look, InputSource.ForMouseMotion(), "look_mouse");
        Bind(gameplay, look, InputSource.ForJoyStick(JoyStickSide.Right), "look_stick", new DeadzoneModifier { Lower = 0.2f });

        var special = s.Add(Make.Action("special"));
        var sequence = InputSequence.Chain(PressNode.Of(InputSource.ForKey(Key.Q)), new PressNode { Input = InputSource.ForKey(Key.E), MaxSeconds = 0.3f });
        Bind(gameplay, special, InputSource.Nothing(), "special_macro", new SequenceTrigger { Sequence = sequence });

        var throttle = s.Add(Make.Action("throttle", ActionValueKind.Axis1D));
        Bind(gameplay, throttle, InputSource.ForVirtual("throttle"), "throttle_virtual");

        s.Add(Make.Action("pose", ActionValueKind.Pose3D));
        var owned = s.Add(Make.Action("owned", ActionValueKind.Axis1D));
        owned.Ownership = BindingOwnership.Explicit;
        Bind(gameplay, owned, InputSource.ForVirtual("take_left"), "left");
        Bind(gameplay, owned, InputSource.ForVirtual("take_right"), "right");

        var confirm = s.Add(Make.Action("confirm"));
        Bind(menu, confirm, InputSource.ForKey(Key.Space), "confirm_key");
        var back = s.Add(Make.Action("back"));
        Bind(menu, back, InputSource.ForKey(Key.Escape), "back_key");
        menu.DefaultPriority = 10;

        var alt = new InputBindingLayout { Id = "alt" };
        alt.SetSource(gameplay, jumpKey, InputSource.ForKey(Key.J));
        s.Layouts["alt"] = alt;
        return s;
    }
}
