namespace GodotEnhancedInput;

/// <summary>How many numeric components a value kind shows, and the axis kind of a number of components.</summary>
internal static class ValueKinds
{
    /// <summary>
    /// How many of a value's four components a kind uses, as text and bars show it: 1 for digital and 1D axes, 2 for 2D,
    /// 3 for 3D axes and Euler angles, 4 for every other kind.
    /// </summary>
    public static int ComponentCount(ActionValueKind kind) => kind switch
    {
        ActionValueKind.Digital or ActionValueKind.Axis1D => 1,
        ActionValueKind.Axis2D => 2,
        ActionValueKind.Axis3D or ActionValueKind.Euler => 3,
        _ => 4,
    };

    /// <summary>The axis kind of a number of components (up to 1: <see cref="ActionValueKind.Axis1D"/>; over 3: <see cref="ActionValueKind.Axis4D"/>).</summary>
    public static ActionValueKind AxisKind(int components) => components switch
    {
        <= 1 => ActionValueKind.Axis1D,
        2 => ActionValueKind.Axis2D,
        3 => ActionValueKind.Axis3D,
        _ => ActionValueKind.Axis4D,
    };
}
