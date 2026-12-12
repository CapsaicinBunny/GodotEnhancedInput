using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A plain value as the four lanes an <see cref="ActionValue"/> and a raw control hold: a bool as 1 or 0, a number in
/// the first lane, a vector in the first lanes and zero after, a rotation as (x, y, z, w). Behind every overload that
/// takes such a value and hands on a <see cref="Vector4"/>.
/// </summary>
internal static class Lanes
{
    public static Vector4 Of(bool value) => new(value ? 1f : 0f, 0f, 0f, 0f);

    public static Vector4 Of(float value) => new(value, 0f, 0f, 0f);

    public static Vector4 Of(Vector2 value) => new(value.X, value.Y, 0f, 0f);

    public static Vector4 Of(Vector3 value) => new(value.X, value.Y, value.Z, 0f);

    public static Vector4 Of(Quaternion value) => ActionValue.FromQuaternion(value);
}
