using BindingGenerator.Core;

namespace BindingGenerator.Tests;

/// <summary>
/// #169: the generated signal emitters (Emit&lt;Signal&gt;Signal) and SB058, which keeps every emission of a plugin signal on
/// them. Each check is shown failing on the code it must refuse (the negative controls) and quiet on what it must allow.
/// </summary>
public sealed class SignalEmitterTests
{
    private const string Addon = "addons/x";

    private const string Plugin = """
        using Godot;
        namespace GodotEnhancedInput;

        public partial class Pad : RefCounted { }

        public partial class Host : Node
        {
            [Signal] public delegate void PadLostEventHandler(Pad pad, int index);
            [Signal] public delegate void NamedEventHandler(StringName name, Variant payload);
            [Signal] public delegate void PingEventHandler();
            private static readonly StringName Fired = "fired";
            public Pad Current;
            public void Work(string body) { }
            //BODY
        }

        public partial class Sheet : Resource
        {
            public void Touch() => EmitSignal(Resource.SignalName.Changed);
        }
        """;

    private static SourceSet Sources(string body)
        => SourceSet.FromSources(new[] { ($"{Addon}/Source.cs", Plugin.Replace("//BODY", body, StringComparison.Ordinal)) });

    private static (SortedDictionary<string, string> Files, List<Diagnostic> Found, List<Microsoft.CodeAnalysis.Diagnostic> Errors) Run(string body)
    {
        var source = Sources(body);
        var files = SignalEmitters.Emit(source.Compilation, Addon);
        var (built, _, godot) = source.AsBuilt(files.Where(f => f.Key.EndsWith(".g.cs", StringComparison.Ordinal)).Select(f => (f.Key, f.Value)));
        return (files, SignalEmitters.Check(built, Addon).ToList(), SourceSet.ErrorsOf(built, godot).ToList());
    }

    private static string Emitter(SortedDictionary<string, string> files) => files[$"{Addon}/Generated/Host.Signals.g.cs"];

    [Fact]
    public void EachSignal_GetsAnEmitter_HiddenFromScripts_ThatReleasesWhatItMakes()
    {
        var (files, found, errors) = Run("");
        Assert.Empty(errors);
        Assert.Empty(found);
        var text = Emitter(files);
        Assert.Contains("internal global::Godot.Error EmitPadLostSignal(global::GodotEnhancedInput.Pad pad, int index)", text);
        Assert.Contains("[global::Godot.IgnoreMember]", text);
        // Made in order, released in reverse, in a finally: a later conversion that throws or a handler that throws
        // still releases the ones made.
        int made0 = text.IndexOf("a0 = global::Godot.Variant.From(pad);", StringComparison.Ordinal);
        int made1 = text.IndexOf("a1 = global::Godot.Variant.From(index);", StringComparison.Ordinal);
        int finallyAt = text.IndexOf("finally", StringComparison.Ordinal);
        int released1 = text.IndexOf("a1.Dispose();", StringComparison.Ordinal);
        int released0 = text.IndexOf("a0.Dispose();", StringComparison.Ordinal);
        Assert.True(made0 > 0 && made1 > made0 && finallyAt > made1 && released1 > finallyAt && released0 > released1, text);
        // As a span: no argument array.
        Assert.Contains("EmitSignal(SignalName.PadLost, [a0, a1])", text);
        Assert.Contains($"{Addon}/Generated/Host.Signals.g.cs.uid", files.Keys);
    }

    [Fact]
    public void EachWrapperArgument_IsKeptAlive_UntilItsVariantIsReleased()
    {
        var text = Emitter(Run("").Files);
        // Pad (a GodotObject) and StringName (a disposable wrapper): kept reachable in the finally, after the releases,
        // so a collection can't clear or finalize them inside Variant.From or during the emission (#169).
        var padLost = text[text.IndexOf("EmitPadLostSignal(", StringComparison.Ordinal)..];
        padLost = padLost[..padLost.IndexOf("\n    }\n", StringComparison.Ordinal)];
        int released = padLost.IndexOf("a0.Dispose();", StringComparison.Ordinal);
        int kept = padLost.IndexOf("global::System.GC.KeepAlive(pad);", StringComparison.Ordinal);
        Assert.True(padLost.IndexOf("finally", StringComparison.Ordinal) < released && released < kept, padLost);
        Assert.DoesNotContain("KeepAlive(index)", padLost);   // a value is never boxed for it
        var named = text[text.IndexOf("EmitNamedSignal(", StringComparison.Ordinal)..];
        named = named[..named.IndexOf("\n    }\n", StringComparison.Ordinal)];
        Assert.Contains("global::System.GC.KeepAlive(name);", named);
        Assert.DoesNotContain("KeepAlive(payload)", named);   // the caller's variant, and a value type
        // The borrowed forms keep nothing: their variants are the caller's.
        var borrowed = text[text.IndexOf("EmitPadLostSignalBorrowed", StringComparison.Ordinal)..];
        Assert.DoesNotContain("KeepAlive", borrowed[..borrowed.IndexOf(";\n", StringComparison.Ordinal)]);
    }

    [Fact]
    public void AVariantParameter_IsTheCallers_HandedOnAndNeverReleased()
    {
        var text = Emitter(Run("").Files);
        Assert.Contains("EmitNamedSignal(global::Godot.StringName name, global::Godot.Variant payload)", text);
        Assert.Contains("EmitSignal(SignalName.Named, [a0, payload])", text);
        Assert.DoesNotContain("payload.Dispose()", text);
        // The borrowed form releases nothing at all.
        var borrowed = text[text.IndexOf("EmitPadLostSignalBorrowed", StringComparison.Ordinal)..];
        borrowed = borrowed[..borrowed.IndexOf(";\n", StringComparison.Ordinal)];
        Assert.DoesNotContain("Dispose", borrowed);
        Assert.Contains("in global::Godot.Variant pad, in global::Godot.Variant index", borrowed);
    }

    [Fact]
    public void ASignalWithoutParameters_EmitsDirectly()
    {
        var text = Emitter(Run("").Files);
        Assert.Contains("internal global::Godot.Error EmitPingSignal()\n    {\n        return EmitSignal(SignalName.Ping);", text);
        Assert.DoesNotContain("EmitPingSignalBorrowed", text);
    }

    [Theory]
    // The original defect: a plugin signal emitted with implicit variants.
    [InlineData("public void A() => EmitSignal(SignalName.PadLost, Current, 1);")]
    [InlineData("public void A() => EmitSignal(Host.SignalName.Ping);")]
    [InlineData("public void A(Host other) => other.EmitSignal(Host.SignalName.Ping);")]
    [InlineData("public void A() => EmitSignal(\"PadLost\", Current, 1);")]
    // Godot's own generated helper makes implicit variants too.
    [InlineData("public void A() => EmitSignalPadLost(Current, 1);")]
    // A name the check cannot tell.
    [InlineData("public void A(StringName any) => EmitSignal(any);")]
    // A variant made at the call for the borrowed form: nothing releases it.
    [InlineData("public void A() => EmitPadLostSignalBorrowed(Current, 1);")]
    [InlineData("public void A() => EmitNamedSignal(\"n\", Current);")]
    public void SB058_RefusesEveryOtherWayToEmitAPluginSignal(string body)
    {
        var (_, found, errors) = Run(body);
        Assert.Empty(errors);
        Assert.Contains(found, d => d.Code == "SB058");
    }

    [Theory]
    [InlineData("public void A() => EmitPadLostSignal(Current, 1);")]
    [InlineData("public void A() { using var v = Variant.From(Current); using var i = Variant.From(1); EmitPadLostSignalBorrowed(v, i); }")]
    [InlineData("public void A(Variant payload) => EmitNamedSignal(\"n\", payload);")]
    // Engine signals and user signals stay with EmitSignal.
    [InlineData("public void A() => EmitSignal(Node.SignalName.Ready);")]
    [InlineData("public void A() { AddUserSignal(Fired); EmitSignal(Fired); }")]
    [InlineData("public void A(BaseButton b) => b.EmitSignal(BaseButton.SignalName.Pressed);")]
    public void SB058_AllowsTheEmittersEngineSignalsAndUserSignals(string body)
    {
        var (_, found, errors) = Run(body);
        Assert.Empty(errors);
        Assert.Empty(found);
    }
}
