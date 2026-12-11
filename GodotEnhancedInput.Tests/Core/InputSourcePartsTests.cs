using System.Reflection;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// A source makes its parts list only when the list is read: a typed array holds the InputSource script until the
/// garbage collector runs, and one for every source left the editor reporting the script still in use when it closed.
/// </summary>
[Collection("Godot")]
public class InputSourcePartsTests
{
    private static readonly FieldInfo PartsField = typeof(InputSource).GetField("_parts", BindingFlags.Instance | BindingFlags.NonPublic);

    private static bool HasList(InputSource source) => PartsField.GetValue(source) != null;

    [Fact]
    public void AnOrdinarySource_MakesNoPartsList_WhenItIsNamedChecked()
    {
        PartsField.Should().NotBeNull();
        var jump = Make.Action("jump");
        var source = InputSource.ForKey(Key.Space);
        HasList(source).Should().BeFalse();

        _ = InputPrompts.GetName(source);
        _ = InputSourcePath.Format(source);
        BindingValidator.Validate(new[] { Make.Context("C", Make.Bind(jump, source)) });
        using (var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, source)))) rig.Tick();
        HasList(source).Should().BeFalse("only a composite's parts are read");
    }

    [Fact]
    public void Parts_IsOneListFromItsFirstRead_AndKeepsWhatIsAssigned()
    {
        var source = new InputSource();
        var first = source.Parts;
        first.Should().NotBeNull().And.BeEmpty();
        source.Parts.Should().BeSameAs(first, "made once");

        var composite = InputSource.Composite(CompositeMode.WithModifiers, InputSource.ForKey(Key.W), InputSource.ForKey(Key.S));
        composite.Parts.Should().HaveCount(2);
        var parts = new Godot.Collections.Array<InputSource> { InputSource.ForKey(Key.A), InputSource.ForKey(Key.D) };
        composite.Parts = parts;
        composite.Parts.Should().BeSameAs(parts);
        InputSourcePath.Parse(InputSourcePath.Format(composite)).Parts.Should().HaveCount(2, "a composite still round-trips");
    }
}
