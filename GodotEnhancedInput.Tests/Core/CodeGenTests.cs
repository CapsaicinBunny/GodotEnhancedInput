using System;
using FluentAssertions;
using Godot;
using Xunit;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>Typed C# classes generated from input configs.</summary>
[Collection("Godot")]
public class CodeGenTests
{
    private const string DemoConfig = "res://addons/godot_enhanced_input_demo/demo_input.tres";
    private const string DemoClassFile = "res://addons/godot_enhanced_input_demo/DemoInput.cs";

    // A fresh load: other tests load the same config through the cache and drop it, and a cached instance the .NET
    // finalizer is releasing on its own thread can come back as nothing (an intermittent CI failure, seen on macOS).
    private static EnhancedInputConfig LoadDemoConfig()
    {
        var loaded = ResourceLoader.Load(DemoConfig, null, ResourceLoader.CacheMode.IgnoreDeep);
        var config = loaded as EnhancedInputConfig;
        config.Should().NotBeNull($"{DemoConfig} should load as an input config (got {(loaded == null ? "nothing" : loaded.GetType().Name)})");
        return config;
    }

    private static string DemoCode() => InputCodeGenerator.Generate(LoadDemoConfig(), "DemoInput", "GodotEnhancedInput.Demo", DemoConfig);

    [Theory]
    [InlineData("move_left", "MoveLeft")]
    [InlineData("Look Around", "LookAround")]
    [InlineData("2d-aim", "_2dAim")]
    [InlineData("", "Unnamed")]
    [InlineData("pick_up!", "PickUp")]
    public void Identifiers_ArePascalCase(string name, string expected)
        => InputCodeGenerator.Identifier(name).Should().Be(expected);

    [Fact]
    public void ClassName_EndsInInput()
    {
        InputCodeGenerator.ClassNameFor(new EnhancedInputConfig { Name = "game" }).Should().Be("GameInput");
        InputCodeGenerator.ClassNameFor(new EnhancedInputConfig(), "res://input/player_input.tres").Should().Be("PlayerInput");
    }

    [Fact]
    public void Members_PerActionAndContext_ResolvedById()
    {
        var jump = EnhancedInputAction.Button("jump");
        var move = EnhancedInputAction.Axis2D("move");
        var honk = EnhancedInputAction.Button("honk");
        var gameplay = EnhancedInputMappingContext.Create("gameplay");
        gameplay.Bind(jump, "key:space");
        gameplay.Bind(move, "wasd");
        var vehicle = EnhancedInputMappingContext.Create("vehicle");
        vehicle.Bind(honk, "key:h");
        var config = new EnhancedInputConfig { Name = "game" };
        config.Contexts.Add(gameplay);
        config.Contexts.Add(vehicle);

        var code = InputCodeGenerator.Generate(config, configPath: "res://game.tres");
        code.Should().StartWith(InputCodeGenerator.Marker);
        code.Should().Contain("public sealed partial class GameInput");
        code.Should().Contain("public EnhancedInputAction Jump { get; }").And.Contain("public EnhancedInputAction Honk { get; }");
        code.Should().Contain("public GameplayContext Gameplay { get; }").And.Contain("public VehicleContext Vehicle { get; }");
        code.Should().Contain("Jump = Resolve(config, \"jump\");");
        code.Should().Contain("Context = ResolveContext(config, \"vehicle\");");
        code.Should().Contain("public const string ConfigPath = \"res://game.tres\";");
        InputCodeGenerator.Generate(config, configPath: "res://game.tres").Should().Be(code, "the output is deterministic");
    }

    [Fact]
    public void ClashingNames_GetNumbered()
    {
        var a = EnhancedInputAction.Button("config");
        var b = EnhancedInputAction.Button("Config");
        var context = EnhancedInputMappingContext.Create("main");
        context.Bind(a, "key:a");
        context.Bind(b, "key:b");
        var config = new EnhancedInputConfig { Name = "x" };
        config.Contexts.Add(context);

        var code = InputCodeGenerator.Generate(config);
        code.Should().Contain("public EnhancedInputAction Config2 { get; }").And.Contain("public EnhancedInputAction Config3 { get; }");
    }

    [Fact]
    public void GeneratedDemoClass_ResolvesEveryMember()
    {
        // The parameterless constructor loads ConfigPath through the cache (see LoadDemoConfig): check the path, and
        // resolve the members from a fresh load.
        GodotEnhancedInput.Demo.DemoInput.ConfigPath.Should().Be(DemoConfig);
        var input = new GodotEnhancedInput.Demo.DemoInput(LoadDemoConfig());
        input.Config.Should().NotBeNull();
        input.Gameplay.Context.Name.Should().Be("gameplay");
        input.Gameplay.Jump.Name.Should().Be("jump");
        input.Menu.Resume.Should().BeSameAs(input.Resume);
        input.Gameplay.Move.ValueKind.Should().Be(ActionValueKind.Axis2D);
    }

    // Two loads of one config: the same ids, different resources (a modded or duplicated config). The class resolves its
    // own; For(user) resolves through the user, so it reads the actions the user really has.
    [Fact]
    public void For_ResolvesThroughTheUsersConfiguration_AndFollowsAReload()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var classConfig = LoadDemoConfig();
            var userConfig = LoadDemoConfig();
            var input = new GodotEnhancedInput.Demo.DemoInput(classConfig);
            var user = host.CreateUser(InputRoute.Manual());
            user.LoadConfiguration(userConfig);
            var view = input.For(user);

            view.Jump.Should().NotBeSameAs(input.Jump, "the user's configuration has its own resource with that id");
            view.Jump.Should().BeSameAs(userConfig.FindAction(input.Jump.Id));
            user.Inject(view.Jump, true);
            host.Tick(Rig.Dt);
            view.ReadJump().Should().BeTrue();
            view.TryReadJump(out bool jump).Should().BeTrue();
            jump.Should().BeTrue();
            input.ReadJump(user).Should().BeFalse("the class's own resource is not the user's action");

            var reloaded = LoadDemoConfig();
            user.LoadConfiguration(reloaded);
            view.Jump.Should().BeSameAs(reloaded.FindAction(input.Jump.Id), "members are matched each time they are read");

            using var menu = view.PushMenu();
            user.Contexts.Should().Contain(reloaded.FindContext(input.Menu.Context.Id));
        }
        finally { host.Free(); }
    }

    [Fact]
    public void For_FallsBackToTheClassesOwnMembers_WhenTheUserHasNone()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var input = new GodotEnhancedInput.Demo.DemoInput(LoadDemoConfig());
            var user = host.CreateUser(InputRoute.Manual());   // no configuration
            var view = input.For(user);
            view.Jump.Should().BeSameAs(input.Jump);
            view.ReadJump().Should().BeFalse();
            FluentActions.Invoking(() => input.For(null)).Should().Throw<ArgumentNullException>();
        }
        finally { host.Free(); }
    }

    // Matched by stable id only: an action of the user's that merely has the id as its name is not the class's action.
    [Fact]
    public void For_MatchesByIdNotByName_AndHandlesClosedAndDefault()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var input = new GodotEnhancedInput.Demo.DemoInput(LoadDemoConfig());
            var impostor = EnhancedInputAction.Button(input.Jump.Id);
            impostor.Id = "something-else";
            var other = new EnhancedInputConfig { Name = "other" };
            other.Contexts.Add(Make.Context("Other", Make.Bind(impostor, Key.J)));
            var user = host.CreateUser(InputRoute.Manual());
            user.LoadConfiguration(other);
            user.PushContext(other.Contexts[0]);
            user.FindAction(input.Jump.Id).Should().BeSameAs(impostor, "the user's own lookup also matches names");
            input.For(user).Jump.Should().BeSameAs(input.Jump, "For(user) matches ids only");

            var view = input.For(user);
            user.Close();
            view.Jump.Should().BeSameAs(input.Jump, "a closed user has nothing of its own");
            view.ReadJump().Should().BeFalse();

            FluentActions.Invoking(() => default(GodotEnhancedInput.Demo.DemoInput.ForUser).Jump)
                .Should().Throw<InvalidOperationException>().WithMessage("*For(user)*");
        }
        finally { host.Free(); }
    }

    // A view reads only its own user's frames, holds only contexts the user's configuration has, and has TryRead on frames.
    [Fact]
    public void For_TakesOnlyItsUsersFrames_AndRefusesAContextTheConfigurationLacks()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var input = new GodotEnhancedInput.Demo.DemoInput(LoadDemoConfig());
            var a = host.CreateUser(InputRoute.Manual());
            var b = host.CreateUser(InputRoute.Manual());
            a.LoadConfiguration(LoadDemoConfig());
            b.LoadConfiguration(LoadDemoConfig());
            var view = input.For(a);

            a.Inject(view.Jump, true);
            host.Tick(Rig.Dt);
            host.PublishFrames(InputLoop.Process);
            view.TryReadJump(a.Process, out bool jump).Should().BeTrue();
            jump.Should().BeTrue();
            view.ReadJump(a.Process).Should().BeTrue();
            FluentActions.Invoking(() => view.ReadJump(b.Process)).Should().Throw<ArgumentException>().WithMessage("*another user*");
            FluentActions.Invoking(() => view.TryReadJump(b.Physics, out _)).Should().Throw<ArgumentException>();
            var closedView = input.For(host.CreateUser(InputRoute.Manual()));
            var ownFrame = closedView.User.Process;
            closedView.User.Close();
            closedView.ReadJump(ownFrame).Should().BeFalse("its own frame reads idle once it is closed");
            FluentActions.Invoking(() => closedView.ReadJump(b.Process)).Should().Throw<ArgumentException>("a closed view still never reads another open user's frame");

            var other = new EnhancedInputConfig { Name = "other" };
            other.Contexts.Add(Make.Context("Other", Make.Bind(Make.Action("Other"), Key.O)));
            a.LoadConfiguration(other);
            FluentActions.Invoking(() => input.For(a).PushMenu()).Should().Throw<InvalidOperationException>().WithMessage("*no mapping context*");
            input.For(a).ReadJump().Should().BeFalse("an action the configuration lacks reads idle (with a warning)");
        }
        finally { host.Free(); }
    }

    // The view's names come after every other one, so an action named like a helper keeps its own name.
    [Fact]
    public void For_NamesNeverRenameAProperty()
    {
        var context = EnhancedInputMappingContext.Create("main");
        foreach (var name in new[] { "for", "for user", "find", "find context", "user", "input" })
            context.Bind(EnhancedInputAction.Button(name), "key:a");
        var config = new EnhancedInputConfig { Name = "x" };
        config.Contexts.Add(context);
        var code = InputCodeGenerator.Generate(config);
        code.Should().Contain("public EnhancedInputAction For { get; }").And.Contain("public EnhancedInputAction ForUser { get; }")
            .And.Contain("public EnhancedInputAction Find { get; }").And.Contain("public EnhancedInputAction FindContext { get; }");
        code.Should().Contain("public ForUser2 For2(InputUser user)");
        code.Should().Contain("public EnhancedInputAction User2 =>").And.Contain("public EnhancedInputAction Input =>", "nothing public is named Input in the view any more");
    }

    // One action of every value kind: KindsInput.generated.cs (in this test project) is generated from it, so every
    // reader shape the generator writes is compiled, and run by the tests below.
    internal static EnhancedInputConfig KindsConfig()
    {
        var config = new EnhancedInputConfig { Name = "kinds" };
        foreach (ActionValueKind kind in System.Enum.GetValues(typeof(ActionValueKind)))
            config.Actions.Add(EnhancedInputAction.Create("kind_" + kind.ToString().ToLowerInvariant(), kind));
        return config;
    }

    private const string KindsClassFile = "res://GodotEnhancedInput.Tests/Core/KindsInput.generated.cs";

    // The errors the generated class reports while run (the logger registered only around it).
    private static List<string> Errors(System.Action run)
    {
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        try { run(); }
        finally { OS.RemoveLogger(log); }
        return log.Entries.Where(e => e.OnMainThread).Select(e => e.Message).ToList();
    }

    /// <summary>
    /// A config that did not load is said once, as what it is: the class names the file and does not call itself out of
    /// date. Every member is null. (Godot reports the missing file too; KindsInput's ConfigPath names no file.)
    /// </summary>
    [Fact]
    public void A_config_that_does_not_load_is_named_once_and_not_called_out_of_date()
    {
        KindsInput input = null;
        var errors = Errors(() => input = new KindsInput());

        errors.Where(e => e.StartsWith("KindsInput", System.StringComparison.Ordinal)).Should().Equal(
            "KindsInput: the config at res://kinds.tres could not be loaded; every action and mapping context of KindsInput is null.");
        errors.Should().NotContain(e => e.Contains("regenerate", System.StringComparison.Ordinal));
        input.Config.Should().BeNull();
        input.KindDigital.Should().BeNull();
    }

    /// <summary>A null config given is said once; the members are null.</summary>
    [Fact]
    public void A_null_config_given_is_said_once()
    {
        KindsInput input = null;
        Errors(() => input = new KindsInput(null)).Should().Equal(
            "KindsInput: no config was given; every action and mapping context of KindsInput is null.");
        input.KindDigital.Should().BeNull();
    }

    /// <summary>A config that lacks one of the class's actions still says to regenerate the class, for that action only.</summary>
    [Fact]
    public void A_config_without_one_of_the_actions_says_to_regenerate_the_class()
    {
        var config = KindsConfig();
        config.Actions.RemoveAt(0);
        KindsInput input = null;
        Errors(() => input = new KindsInput(config)).Should().Equal("KindsInput: no action 'kind_digital' in the config; regenerate the class.");
        input.Config.Should().BeSameAs(config);
        input.KindDigital.Should().BeNull();
    }

    [Fact]
    public void KindsClass_IsUpToDate()
    {
        var code = InputCodeGenerator.Generate(KindsConfig(), "KindsInput", "GodotEnhancedInput.Tests.Core", "res://kinds.tres");
        var path = ProjectSettings.GlobalizePath(KindsClassFile);
        if (System.Environment.GetEnvironmentVariable("GEI_WRITE_GENERATED") == "1") System.IO.File.WriteAllText(path, code);
        System.IO.File.ReadAllText(path).Replace("\r\n", "\n").Should().Be(code, "regenerate KindsInput.generated.cs (GEI_WRITE_GENERATED=1) after changing the generator");
    }

    private sealed class Payload : ICustomInputPayload
    {
        public string TypeId => "test.codegen/v1";
        public System.Text.Json.Nodes.JsonNode ToJson() => new System.Text.Json.Nodes.JsonObject();
        public Variant ToVariant() => default;
    }

    // The readers generated for a Custom action (an ActionValue, with TryRead going by presence) and an Euler one run.
    [Fact]
    public void GeneratedReaders_ForCustomAndEulerActions_Run()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var config = KindsConfig();
            var input = new KindsInput(config);
            var user = host.CreateUser(InputRoute.Manual());
            user.LoadConfiguration(config);
            host.Tick(Rig.Dt);
            input.TryReadKindCustom(user, out _).Should().BeFalse("no payload yet");
            input.For(user).TryReadKindCustom(out _).Should().BeFalse();

            var payload = new Payload();
            user.Inject(input.KindCustom, ActionValue.FromCustom(payload, ActionValueFlags.Present | ActionValueFlags.Valid | ActionValueFlags.Actuated));
            user.Inject(input.KindEuler, new Vector3(0.1f, 0.2f, 0.3f));
            host.Tick(Rig.Dt);
            input.TryReadKindCustom(user, out var custom).Should().BeTrue();
            custom.Payload.Should().BeSameAs(payload);
            input.For(user).ReadKindCustom().Payload.Should().BeSameAs(payload);
            input.ReadKindEuler(user).Should().Be(new Vector3(0.1f, 0.2f, 0.3f));
        }
        finally { host.Free(); }
    }

    // The generated readers also say why there is no value (ReadStatus), on users, frames and For(user).
    [Fact]
    public void GeneratedReaders_SayWhyThereIsNoValue()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var config = KindsConfig();
            var input = new KindsInput(config);
            var user = host.CreateUser(InputRoute.Manual());
            user.LoadConfiguration(config);
            host.Tick(Rig.Dt);
            input.TryReadKindCustom(user, out _, out var status).Should().BeFalse();
            status.Should().Be(ReadStatus.NoState, "never evaluated yet");
            user.Inject(input.KindCustom, ActionValue.FromCustom(new Payload(), ActionValueFlags.None));   // there, but no payload present
            user.Inject(input.KindAxis2d, new Vector2(1f, 0f));
            host.Tick(Rig.Dt);
            input.For(user).TryReadKindCustom(out _, out status).Should().BeFalse();
            status.Should().Be(ReadStatus.Absent);

            input.TryReadKindAxis2d(user, out _, out status).Should().BeTrue();
            status.Should().Be(ReadStatus.Value);
            input.For(user).TryReadKindAxis2d(out _, out status).Should().BeTrue();

            user.Close();
            input.TryReadKindAxis2d(user, out _, out status).Should().BeFalse();
            status.Should().Be(ReadStatus.NoState);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void DemoClass_IsUpToDate()
    {
        var code = DemoCode();
        var path = ProjectSettings.GlobalizePath(DemoClassFile);
        if (System.Environment.GetEnvironmentVariable("GEI_WRITE_GENERATED") == "1") System.IO.File.WriteAllText(path, code);
        System.IO.File.ReadAllText(path).Replace("\r\n", "\n").Should().Be(code, "regenerate DemoInput.cs (GEI_WRITE_GENERATED=1) after changing the demo's actions or contexts");
    }
}
