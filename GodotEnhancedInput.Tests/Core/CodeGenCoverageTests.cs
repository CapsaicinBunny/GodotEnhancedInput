using System;
using FluentAssertions;
using Godot;
using Xunit;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// AUD-24 and docs/code-generation.md: the code generator's identifiers (digits first, keywords, separators, unicode,
/// nothing usable), class names, member collisions with each other and with the generated class's own members, escaping
/// of ids and names, deduplication of contexts and actions, and determinism. ClashInput.generated.cs (in this test
/// project) is generated from <see cref="ClashConfig"/>, so the colliding names it holds are compiled, and resolved by id
/// below.
/// </summary>
[Collection("Godot")]
public class CodeGenCoverageTests
{
    [Theory]
    [InlineData("class", "Class")]            // keywords become PascalCase, which is never a keyword
    [InlineData("namespace", "Namespace")]
    [InlineData("2d", "_2d")]
    [InlineData("3", "_3")]
    [InlineData("x-y z", "XYZ")]
    [InlineData("jump!", "Jump")]
    [InlineData("HTTPServer", "HTTPServer")]
    [InlineData("alreadyPascal", "AlreadyPascal")]
    [InlineData("été", "Été")]
    [InlineData("日本", "日本")]
    [InlineData("", "Unnamed")]
    [InlineData("___", "Unnamed")]
    [InlineData("!@#", "Unnamed")]
    [InlineData(null, "Unnamed")]
    public void Identifier_IsAlwaysAUsablePascalCaseName(string name, string expected)
        => InputCodeGenerator.Identifier(name).Should().Be(expected);

    [Fact]
    public void Identifier_OfALeadingNonLatinDigit_StartsWithAnUnderscore()
        => InputCodeGenerator.Identifier("٣d").Should().Be("_٣d", "C# identifiers cannot start with any decimal digit");

    [Fact]
    public void ClassNameFor_PrefersTheName_ThenThePath_ThenTheResourcePath_ThenGame()
    {
        InputCodeGenerator.ClassNameFor(new EnhancedInputConfig { Name = "my controls" }).Should().Be("MyControlsInput");
        InputCodeGenerator.ClassNameFor(new EnhancedInputConfig { Name = "player input" }).Should().Be("PlayerInput", "a name ending in Input is not doubled");
        InputCodeGenerator.ClassNameFor(new EnhancedInputConfig { Name = "  " }, "res://cfg/racing_setup.tres").Should().Be("RacingSetupInput", "a blank name falls back to the file");
        InputCodeGenerator.ClassNameFor(new EnhancedInputConfig(), "res://cfg/2p.tres").Should().Be("_2pInput");
        InputCodeGenerator.ClassNameFor(new EnhancedInputConfig()).Should().Be("GameInput");
        InputCodeGenerator.ClassNameFor(null).Should().Be("GameInput");
        InputCodeGenerator.ClassNameFor(null, "res://a/b/vehicle.tres").Should().Be("VehicleInput");
    }

    [Fact]
    public void Generate_RefusesNoConfig()
    {
        var generate = () => InputCodeGenerator.Generate(null);
        generate.Should().Throw<ArgumentNullException>().WithParameterName("config");
    }

    [Fact]
    public void Generate_IsDeterministic_AndWritesANamespaceOnlyWhenOneIsGiven()
    {
        var config = ClashConfig();
        InputCodeGenerator.Generate(config, "A", "N", "res://x.tres").Should().Be(InputCodeGenerator.Generate(config, "A", "N", "res://x.tres"));

        var bare = InputCodeGenerator.Generate(config, "A", "  ", "res://x.tres");
        bare.Should().NotContain("namespace");
        bare.Should().StartWith(InputCodeGenerator.Marker + " from res://x.tres.\n");
        InputCodeGenerator.Generate(config, "A", null, string.Empty).Should().StartWith(InputCodeGenerator.Marker + " from a config.\n");
        InputCodeGenerator.Generate(config, "A", "Game.Input", "res://x.tres").Should().Contain("\nnamespace Game.Input;\n");
        bare.Should().NotContain("\r", "line endings are the same on every platform");
    }

    [Fact]
    public void IdsAndNames_AreEscaped_InLiteralsAndDocComments()
    {
        var action = EnhancedInputAction.Button("a<b> & c");
        action.Id = "q\"uote\\back\nline\ttab\rret";
        var config = new EnhancedInputConfig { Name = "esc" };
        config.Actions.Add(action);
        var code = InputCodeGenerator.Generate(config, "EscInput", null, "res://dir/\"odd\".tres");

        code.Should().Contain("Resolve(config, \"q\\\"uote\\\\back\\nline\\ttab\\rret\")");
        code.Should().Contain("public const string ConfigPath = \"res://dir/\\\"odd\\\".tres\";");
        code.Should().Contain("/// <summary>The action <c>a&lt;b&gt; &amp; c</c> (Digital).</summary>");
        code.Should().Contain("public EnhancedInputAction ABC { get; }");
    }

    [Fact]
    public void ContextsAndActions_AreWrittenOnce_InTheConfigsOrder()
    {
        var jump = EnhancedInputAction.Button("jump");
        var look = EnhancedInputAction.Axis2D("look");
        var drive = EnhancedInputAction.Axis("drive");
        var main = Make.Context("main", Make.Bind(jump, Key.Space), Make.Bind(jump, Key.W), Make.Bind(look, InputSource.ForMouseMotion()));
        var car = Make.Context("car", Make.Bind(drive, Key.Up));
        car.Bindings.Add(new ActionBinding());   // a binding without an action
        var config = new EnhancedInputConfig { Name = "order" };
        config.Actions.Add(look);
        config.Actions.Add(look);
        config.Contexts.Add(main);
        config.StartupContexts.Add(main);
        config.StartupContexts.Add(car);

        var code = InputCodeGenerator.Generate(config, "OrderInput");
        Count(code, "public EnhancedInputAction Jump { get; }").Should().Be(2, "once at the top, once in Main");
        Count(code, "public EnhancedInputAction Look { get; }").Should().Be(2);
        Count(code, "public EnhancedInputAction Drive { get; }").Should().Be(2, "an action only a context maps is also at the top");
        Count(code, "public MainContext Main { get; }").Should().Be(1, "a context both listed and started is written once");
        Count(code, "public CarContext Car { get; }").Should().Be(1);
        code.IndexOf("Look { get; }", StringComparison.Ordinal).Should().BeLessThan(code.IndexOf("Jump { get; }", StringComparison.Ordinal),
            "the config's own actions come first, then the ones its contexts add");
        code.IndexOf("public MainContext Main", StringComparison.Ordinal).Should().BeLessThan(code.IndexOf("public CarContext Car", StringComparison.Ordinal));
    }

    [Fact]
    public void ReaderTypes_FollowEachValueKind()
    {
        var config = new EnhancedInputConfig { Name = "r" };
        config.Actions.Add(EnhancedInputAction.Integer("gear"));
        config.Actions.Add(EnhancedInputAction.Enum("mode", "a", "b"));
        config.Actions.Add(EnhancedInputAction.Create("tilt", ActionValueKind.Euler));
        config.Actions.Add(EnhancedInputAction.Custom("thing"));
        var code = InputCodeGenerator.Generate(config, "RInput");
        code.Should().Contain("public int ReadGear(InputUser user) => Required(user).Read<int>(Gear);");
        code.Should().Contain("public string ReadMode(InputUser user) => Required(user).Read<string>(Mode);");
        code.Should().Contain("public Vector3 ReadTilt(InputUser user) => Required(user).Read<Vector3>(Tilt);", "an Euler action reads as angles");
        code.Should().Contain("public ActionValue ReadThing(InputUser user) => Required(user).Read(Thing);", "a custom action reads as the whole value");
    }

    // ------------------------------------------------------------------
    //  Collisions, compiled (ClashInput.generated.cs)
    // ------------------------------------------------------------------

    // Names that collide with each other, with the generated class's own members and with what the generator adds
    // (contexts' types, readers, the For view), plus ids that need escaping.
    internal static EnhancedInputConfig ClashConfig()
    {
        EnhancedInputAction A(string name, string id = null, ActionValueKind kind = ActionValueKind.Digital)
        {
            var action = EnhancedInputAction.Create(name, kind);
            if (id != null) action.Id = id;
            return action;
        }
        var main = EnhancedInputMappingContext.Create("main");
        main.Id = "ctx.main";
        foreach (var action in new[]
                 {
                     A("config", "act.config"), A("shared", "act.shared"), A("class", "act.class"), A("2d look", "act.look", ActionValueKind.Axis2D),
                     A("jump", "act.jump\"v1\\"), A("Jump", "act.Jump"), A("read jump", "act.read_jump"), A("clash input", "act.clash_input"),
                     A("resolve", "act.resolve"), A("push", "act.push"), A("context", "act.context"), A("for", "act.for"), A("user", "act.user"),
                     // Named like the types the generated code calls (GD, System, ResourceLoader), and a reader named like
                     // ReadStatus beside a Custom action, whose TryRead writes ReadStatus.Absent.
                     A("GD", "act.gd"), A("System", "act.system"), A("ResourceLoader", "act.resource_loader"), A("status", "act.status"),
                     A("thing", "act.thing", ActionValueKind.Custom),
                 })
            main.Bindings.Add(ActionBinding.Create(action, InputSource.ForKey(Key.A)));
        var mainContext = EnhancedInputMappingContext.Create("main context");
        mainContext.Id = "ctx.main_context";
        var forUser = EnhancedInputMappingContext.Create("for user");
        forUser.Id = "ctx.for_user";
        var mapping = EnhancedInputMappingContext.Create("enhanced input mapping");   // its type would hide the plugin's
        mapping.Id = "ctx.mapping";
        var config = new EnhancedInputConfig { Name = "clash" };
        config.Contexts.Add(main);
        config.Contexts.Add(mainContext);
        config.Contexts.Add(forUser);
        config.Contexts.Add(mapping);
        return config;
    }

    private const string ClashClassFile = "res://GodotEnhancedInput.Tests/Core/ClashInput.generated.cs";

    [Fact]
    public void ClashClass_IsUpToDate()
    {
        var code = InputCodeGenerator.Generate(ClashConfig(), "ClashInput", "GodotEnhancedInput.Tests.Core", "res://clash.tres");
        var path = ProjectSettings.GlobalizePath(ClashClassFile);
        if (System.Environment.GetEnvironmentVariable("GEI_WRITE_GENERATED") == "1") System.IO.File.WriteAllText(path, code);
        System.IO.File.ReadAllText(path).Replace("\r\n", "\n").Should().Be(code, "regenerate ClashInput.generated.cs (GEI_WRITE_GENERATED=1) after changing the generator");
    }

    [Fact]
    public void CollidingNames_AreNumbered_AndEachResolvesItsOwnAction()
    {
        var config = ClashConfig();
        EnhancedInputAction Find(string id) => config.FindAction(id);
        var input = new ClashInput(config);

        input.Config.Should().BeSameAs(config, "Config is the class's own member");
        input.Config2.Should().BeSameAs(Find("act.config"));
        input.Shared2.Should().BeSameAs(Find("act.shared"));
        input.Class.Should().BeSameAs(Find("act.class"));
        input._2dLook.Should().BeSameAs(Find("act.look"));
        input.Jump.Should().BeSameAs(Find("act.jump\"v1\\"), "an id with a quote and a backslash is written as a valid literal");
        input.Jump2.Should().BeSameAs(Find("act.Jump"));
        input.ReadJump.Should().BeSameAs(Find("act.read_jump"), "the property keeps its name; the reader moves aside");
        input.ClashInput2.Should().BeSameAs(Find("act.clash_input"), "a member never has its class's name");
        input.For.Should().BeSameAs(Find("act.for"), "an action's name is taken before the view's");
        input.User.Should().BeSameAs(Find("act.user"));

        input.Main.Context.Should().BeSameAs(config.FindContext("ctx.main"));
        input.Main.Resolve.Should().BeSameAs(Find("act.resolve"), "an action named like a resolver of the outer class");
        input.Main.Push2.Should().BeSameAs(Find("act.push"), "Push is the context's own method");
        input.Main.Context2.Should().BeSameAs(Find("act.context"));
        input.MainContext2.Context.Should().BeSameAs(config.FindContext("ctx.main_context"), "\"main context\" is taken by main's type");
        input.ForUser.Context.Should().BeSameAs(config.FindContext("ctx.for_user"));


        input.GD.Should().BeSameAs(Find("act.gd"), "an action named like a type the generated code calls compiles");
        input.System.Should().BeSameAs(Find("act.system"));
        input.ResourceLoader.Should().BeSameAs(Find("act.resource_loader"));
        input.Main.Status.Should().BeSameAs(Find("act.status"));
        input.EnhancedInputMapping.Should().BeOfType<ClashInput.EnhancedInputMappingContextType>();
        input.EnhancedInputMapping.Context.Should().BeSameAs(config.FindContext("ctx.mapping"));
    }

    [Fact]
    public void TheUserView_OfCollidingNames_ResolvesThroughTheUser()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var config = ClashConfig();
            var input = new ClashInput(config);
            var user = host.CreateUser(InputRoute.Manual());
            user.LoadConfiguration(config);
            var view = input.For2(user);
            view.User.Should().BeSameAs(user);
            var hold = view.PushMain();
            user.Contexts.Should().Contain(config.FindContext("ctx.main"));
            view.User2.Should().NotBeNull().And.BeSameAs(user.FindAction("act.user"), "the view's own User keeps its name");
            view.Jump.Should().NotBeNull().And.BeSameAs(user.FindAction("act.jump\"v1\\"));
            view.Jump2.Should().NotBeNull().And.BeSameAs(user.FindAction("act.Jump"));
            view.Jump.Should().NotBeSameAs(view.Jump2);
            hold.Release();
            user.Contexts.Should().NotContain(config.FindContext("ctx.main"), "releasing the hold removes it");
        }
        finally { host.Free(); }
    }

    private static int Count(string text, string part)
    {
        int count = 0;
        for (int at = text.IndexOf(part, StringComparison.Ordinal); at >= 0; at = text.IndexOf(part, at + part.Length, StringComparison.Ordinal)) count++;
        return count;
    }
}
