using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// What Godot's joypad info dictionary (<c>Input.GetJoyInfo</c>) says about one pad, read once and released at once.
/// Every field is empty or 0 when the platform does not say.
/// </summary>
internal readonly struct JoypadFacts
{
    /// <summary>The serial number, or an empty string.</summary>
    internal string Serial { get; init; }

    /// <summary>The driver's raw device name, or an empty string.</summary>
    internal string RawName { get; init; }

    /// <summary>The USB vendor id, or 0.</summary>
    internal int Vendor { get; init; }

    /// <summary>The USB product id, or 0.</summary>
    internal int Product { get; init; }

    /// <summary>Whether Godot lists <paramref name="device"/> as connected (a negative index never is).</summary>
    internal static bool IsConnected(int device)
        => device >= 0 && Input.GetConnectedJoypads().Contains(device);

    /// <summary>The pad's facts; a negative index reads nothing and has none.</summary>
    internal static JoypadFacts Read(int device)
    {
        if (device < 0) return new JoypadFacts { Serial = string.Empty, RawName = string.Empty };
        using var info = Input.GetJoyInfo(device);
        return new JoypadFacts
        {
            Serial = info.TryGetValue("serial_number", out var serial) ? serial.AsString() : string.Empty,
            RawName = info.TryGetValue("raw_name", out var raw) ? raw.AsString() : string.Empty,
            Vendor = info.TryGetValue("vendor_id", out var vendor) ? ToInt(vendor) : 0,
            Product = info.TryGetValue("product_id", out var product) ? ToInt(product) : 0,
        };
    }

    // Platforms report the ids as ints, floats or strings.
    private static int ToInt(Variant v) => v.VariantType switch
    {
        Variant.Type.Int => (int)v.AsInt64(),
        Variant.Type.Float => (int)v.AsDouble(),
        Variant.Type.String => int.TryParse(v.AsString(), out var i) ? i : 0,
        _ => 0,
    };
}
