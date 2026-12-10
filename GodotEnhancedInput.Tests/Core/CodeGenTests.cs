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

    [Fact]
    public void DemoClass_IsUpToDate()
    {
        var code = DemoCode();
        var path = ProjectSettings.GlobalizePath(DemoClassFile);
        if (System.Environment.GetEnvironmentVariable("GEI_WRITE_GENERATED") == "1") System.IO.File.WriteAllText(path, code);
        System.IO.File.ReadAllText(path).Replace("\r\n", "\n").Should().Be(code, "regenerate DemoInput.cs (GEI_WRITE_GENERATED=1) after changing the demo's actions or contexts");
    }
}
