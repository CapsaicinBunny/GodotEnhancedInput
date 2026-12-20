using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using GodotEnhancedInput.Tests.Users;
using Xunit;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// #180: sources made only to be written as a path, or parsed only to compare or inspect one, are released at once
/// instead of being left for the .NET finalizer (which an editor C# reload can race). Measured as Godot objects still
/// alive right after the call, with the garbage collector, and so the finalizer, kept from running: a source left for
/// the finalizer is still alive there, a released one is gone. Sources handed to a caller stay theirs.
/// </summary>
[Collection("Godot")]
public class TemporarySourceReleaseTests
{
    private static long Objects() => LifecycleBoundsTests.Objects();

    // How many more Godot objects are alive after the body than before, with no collection (and so no finalizer) while
    // it runs. Zero or less (something unrelated was freed meanwhile) is none left; a leak is a positive count.
    private static long LeftAlive(Action body)
    {
        body();   // warm-up: type initializers and caches that make objects once and keep them
        LifecycleBoundsTests.Collect();
        Assert.True(GC.TryStartNoGCRegion(64 * 1024 * 1024));
        try
        {
            long before = Objects();
            body();
            return Objects() - before;
        }
        finally
        {
            if (System.Runtime.GCSettings.LatencyMode == System.Runtime.GCLatencyMode.NoGCRegion) GC.EndNoGCRegion();
        }
    }

    private static void AssertNoneLeft(long left) => Assert.True(left <= 0, $"{left} Godot objects left alive");

    private static List<InputControlEntry> BuildCatalog()
        => (List<InputControlEntry>)typeof(InputControlCatalog).GetMethod("Build", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null);

    [Fact]
    public void BuildingTheCatalog_LeavesNoSourceAlive()
    {
        int count = 0;
        AssertNoneLeft(LeftAlive(() => count = BuildCatalog().Count));
        Assert.Equal(InputControlCatalog.Entries.Count, count);
    }

    [Fact]
    public void BuildingTheCatalogAgain_GivesTheSameEntries()
    {
        static string Row(InputControlEntry e) => $"{e.Group}|{e.Label}|{e.Path}|{e.Kind}|{e.Keywords}|{e.Parent}|{e.Controllers}";
        var built = BuildCatalog();
        var entries = InputControlCatalog.Entries;
        Assert.Equal(entries.Count, built.Count);
        for (int i = 0; i < entries.Count; i++) Assert.Equal(Row(entries[i]), Row(built[i]));
    }

    [Fact]
    public void LookingUpAndInspectingPaths_LeavesNoSourceAlive()
    {
        var entries = BuildCatalog();
        var layout = InputDeviceLayout.Gamepad();
        AssertNoneLeft(LeftAlive(() =>
        {
            foreach (var path in new[] { "pad:lt", "pad:trigger_left", "key:w", "wasd", "axis2d(pad:dpad_up, pad:dpad_down, pad:dpad_left, pad:dpad_right)", "nope", "" })
            {
                InputControlCatalog.Find(path);
                InputSourcePath.Canonical(path);
                layout.FindControl(path);
            }
            foreach (var entry in entries) _ = new InputControlEntry(entry.Group, entry.Label, entry.Path, entry.Kind).IsSingle;   // new: IsSingle is kept once read
            TrackedControls.Path("xr", "aim/position");
            InputDeviceLayout.Gamepad(ControllerFeatures.None, JoypadStyle.Xbox);
        }));
    }

    [Fact]
    public void ACallersSource_IsNotReleased()
    {
        var key = InputSource.ForKey(Key.A);
        var composite = InputSourcePath.Parse("axis1d(pad:lt, pad:rt)");
        Assert.Equal("key:a", InputSourcePath.Format(key));
        Assert.NotNull(InputDeviceIcons.GroupOf(key));
        Assert.Equal("axis1d(pad:trigger_left, pad:trigger_right)", InputSourcePath.Format(composite));
        Assert.True(GodotObject.IsInstanceValid(key));
        Assert.True(GodotObject.IsInstanceValid(composite));
        foreach (var part in composite.Parts) Assert.True(GodotObject.IsInstanceValid(part));
        Assert.Equal(SourceKind.Key, key.Kind);
        Assert.Equal(2, composite.Parts.Count);
        // Sources a caller asks for are theirs: a parsed one, an entry's, a layout control's.
        var entry = InputControlCatalog.Find("pad:a");
        var made = entry.CreateSource();
        Assert.True(GodotObject.IsInstanceValid(made));
        Assert.Equal(entry.Path, InputSourcePath.Format(made));
    }

    /// <summary>A path refused at any point leaves nothing of what was parsed before the refusal.</summary>
    [Theory]
    [InlineData("pad:a +")]
    [InlineData("pad:a | pad:b | nope")]
    [InlineData("pad:a + pad:b + key:")]
    [InlineData("(pad:a | pad:b")]
    [InlineData("axis1d(pad:lt)")]
    [InlineData("axis1d(pad:lt, pad:rt")]
    [InlineData("axis2d(pad:dpad_up, pad:dpad_down, anyof(pad:a, nope), pad:dpad_right)")]
    [InlineData("skeleton(pad:a)")]
    [InlineData("skeleton(@xr:hand, @xr:hand)")]
    [InlineData("axis1d(@xr:aim/*)")]
    [InlineData("anyof(@xr:aim/*, pad:a)")]
    [InlineData("@xr:aim/*")]
    [InlineData("pad:a pad:b")]
    [InlineData("anyof(anyof(anyof(anyof(anyof(anyof(anyof(anyof(anyof(pad:a, pad:b)))))))))")]
    public void ARefusedPath_LeavesNoSourceAlive(string path)
    {
        Assert.Null(InputSourcePath.ParseOrNull(path));
        AssertNoneLeft(LeftAlive(() => InputSourcePath.ParseOrNull(path)));
    }

    /// <summary>pose(@xr:aim/*) parses a stand-in that names the pose; the composite made from it replaces it.</summary>
    [Theory]
    [InlineData("pose(@xr:aim/*)")]
    [InlineData("ray(@xr:aim/*)")]
    [InlineData("pose(@xr:aim/*) | pose(@xr:grip/*)")]
    public void AWildcardPose_LeavesOnlyWhatItReturns(string path)
    {
        var parsed = InputSourcePath.Parse(path);
        Assert.Equal(path, InputSourcePath.Format(parsed));
        AssertNoneLeft(LeftAlive(() => InputSourcePath.ReleaseTemporary(InputSourcePath.Parse(path))));
    }

    /// <summary>Releasing a temporary frees it with its parts list and every part, nested ones too.</summary>
    [Fact]
    public void ReleasingATemporary_FreesItsWholeTree()
    {
        const string path = "anyof(axis2d(pad:dpad_up, pad:dpad_down, pad:dpad_left, pad:dpad_right), key:shift + key:w, wasd)";
        AssertNoneLeft(LeftAlive(() => InputSourcePath.ReleaseTemporary(InputSourcePath.Parse(path))));
        AssertNoneLeft(LeftAlive(() => InputSourcePath.FormatTemporary(InputSource.Composite(CompositeMode.AnyOf, InputSource.ForKey(Key.A), InputSource.ForKey(Key.B)))));
        InputSourcePath.ReleaseTemporary(null);
    }

    /// <summary>The negative control: without the release, the same calls do leave sources for the finalizer.</summary>
    [Fact]
    public void WithoutTheRelease_SourcesAreLeftAlive()
    {
        Assert.True(LeftAlive(() => InputSourcePath.Format(InputSource.ForKey(Key.A))) >= 1);
        Assert.True(LeftAlive(() => InputSourcePath.Format(InputSourcePath.Parse("axis1d(pad:lt, pad:rt)"))) >= 3);
    }
}
