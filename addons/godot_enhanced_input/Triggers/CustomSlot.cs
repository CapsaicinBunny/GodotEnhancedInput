namespace GodotEnhancedInput;

/// <summary>
/// The free <c>Custom</c> slot of <see cref="TriggerMemory"/> and <see cref="ModifierMemory"/>, read as a typed state
/// (their <c>GetCustom</c> and <c>TryGetCustom</c>).
/// </summary>
internal static class CustomSlot
{
    /// <summary>The slot's state as a <typeparamref name="T"/>, made (replacing whatever else it held) when it is not one.</summary>
    public static T Get<T>(ref object slot) where T : class, new()
    {
        if (slot is T state) return state;
        state = new T();
        slot = state;
        return state;
    }

    /// <summary>The slot's state if it is a <typeparamref name="T"/>.</summary>
    public static bool TryGet<T>(object slot, out T state) where T : class
    {
        state = slot as T;
        return state != null;
    }
}
