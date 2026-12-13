namespace GodotEnhancedInput;

// GDScript's form of Result (RebindResult is a plain C# object): the dictionary the rebinding feature's rebind returns.
public sealed partial class RebindCapture
{
    /// <summary>
    /// GDScript: what the rebind of the captured press did (<see cref="Result"/>), as the dictionary
    /// <see cref="InputUserRebinding.rebind"/> returns (<c>id</c>, <c>applied</c>, <c>source</c>, <c>previous_source</c>,
    /// <c>conflicts</c>, <c>changed_slots</c>, <c>failure_reason</c>), or null before a press.
    /// </summary>
    public Godot.Collections.Dictionary get_result() => InputUserRebinding.ResultData(Result);
}
