using Godot;

namespace GodotEnhancedInput.Tests;

/// <summary>
/// A fault of the plugin's own code is a bug, not a third-party fault: it is marked <see cref="ExtensionFault.IsInternal"/>
/// and, in strict mode (on for this whole suite, see StrictFaults), thrown into the caller instead of isolated.
/// </summary>
[Collection("Godot")]
public sealed class ExtensionFaultClassificationTests
{
    private static System.Exception ThrownBy(System.Action action)
    {
        try { action(); }
        catch (System.Exception e) { return e; }
        throw new Xunit.Sdk.XunitException("expected a throw");
    }

    [Fact]
    public void TheSuiteRunsInStrictMode() => Assert.True(ExtensionFaults.ThrowInternalFaults);

    [Fact]
    public void AThirdPartyFault_IsIsolated_EvenInStrictMode()
    {
        ExtensionFaults.Clear();
        try
        {
            var fault = ExtensionFaults.Report(ExtensionSlot.Modifier, new HostileModifier(), "Apply", new HostileExtensionException("Apply"));
            Assert.False(fault.IsInternal);
            Assert.Equal(1, ExtensionFaults.Count);
        }
        finally { ExtensionFaults.Clear(); }
    }

    [Fact]
    public void AFaultOfThePluginsOwnCode_IsInternal_AndThrownInStrictMode()
    {
        ExtensionFaults.Clear();
        try
        {
            // Thrown from inside the plugin's own code, as a bug in a built-in stage would be.
            var bug = ThrownBy(() => InputExtensions.Satisfies("not a version", ""));
            var thrown = Assert.Throws<System.FormatException>(() =>
                ExtensionFaults.Report(ExtensionSlot.Modifier, new ScaleModifier(), "Apply", bug));
            Assert.Same(bug, thrown);
            var recorded = Assert.Single(ExtensionFaults.Recent);
            Assert.True(recorded.IsInternal);
            Assert.StartsWith("internal ", recorded.ToString(), System.StringComparison.Ordinal);

            ExtensionFaults.ThrowInternalFaults = false;   // a shipped game: reported, isolated
            var fault = ExtensionFaults.Report(ExtensionSlot.Modifier, new ScaleModifier(), "Apply", bug);
            Assert.True(fault.IsInternal);
        }
        finally
        {
            ExtensionFaults.ThrowInternalFaults = true;
            ExtensionFaults.Clear();
        }
    }

    [Fact]
    public void ABuiltInWrapperAroundThirdPartyCode_IsNotInternal()
    {
        ExtensionFaults.Clear();
        try
        {
            var exception = ThrownBy(() => new HostileModifier().Apply(Vector4.Zero, default));
            // A built-in object in the slot (as the eye-tracker backend holds a tracker), third-party code throwing.
            var fault = ExtensionFaults.Report(ExtensionSlot.Backend, new ScaleModifier(), "Poll", exception);
            Assert.False(fault.IsInternal);
        }
        finally { ExtensionFaults.Clear(); }
    }

    [Fact]
    public void AGameCallbackThatGetsAnExceptionFromThePlugin_IsTheGamesFault()
    {
        ExtensionFaults.Clear();
        try
        {
            System.Action<ActionEventArgs> callback = _ => InputExtensions.Satisfies("not a version", "");
            var exception = ThrownBy(() => callback(default));
            Assert.IsType<System.FormatException>(exception);   // thrown inside the plugin's own code
            var fault = ExtensionFaults.Report(ExtensionSlot.Callback, callback, "Triggered callback", exception);
            Assert.False(fault.IsInternal);
        }
        finally { ExtensionFaults.Clear(); }
    }

    [Fact]
    public void APluginClosureThatCallsThirdPartyCode_NamesTheThirdParty()
    {
        ExtensionFaults.Clear();
        try
        {
            var sink = new HostileModifier();
            var exception = ThrownBy(() => sink.Apply(Vector4.Zero, default));
            System.Action stop = () => { };   // stands for the plugin's own stop closure: what threw decides
            var fault = ExtensionFaults.Report(ExtensionSlot.Output, stop, "stop", exception);
            Assert.False(fault.IsInternal);
            Assert.Equal(typeof(HostileModifier), fault.ExtensionType);
        }
        finally { ExtensionFaults.Clear(); }
    }
}
