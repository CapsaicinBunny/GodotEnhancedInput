using System.Collections.Generic;

namespace GodotEnhancedInput;

/// <summary>
/// What kind of quantity each backend device control gives (<see cref="ValueNature"/>), as its backend describes it
/// (<see cref="InputBackend.DescribeDevice"/>): a tracked pose or a gaze is <see cref="ValueNature.Absolute"/>, a
/// backend's own motion can be <see cref="ValueNature.Delta"/>. Learned when a backend's device connects, so a source
/// reading a device control (<see cref="InputSource.Nature"/>) says the same as the control's descriptor; until a device
/// of that type has connected it reads as <see cref="ValueNature.State"/>. Only natures other than State are kept.
/// </summary>
internal static class ControlNatures
{
    private static readonly object Gate = new();
    private static readonly Dictionary<(string DeviceType, string Control), ValueNature> Known = new();
    private static int _version;

    /// <summary>Moves whenever a control's nature is learned or changes (sources compare it to keep their answer).</summary>
    internal static int Version => System.Threading.Volatile.Read(ref _version);

    /// <summary>Learns the natures of a connected device's controls from its layout (null: nothing to learn).</summary>
    internal static void Learn(InputDeviceLayout layout)
    {
        if (layout == null) return;
        foreach (var control in layout.Controls)
        {
            if (control == null) continue;
            var source = InputSourcePath.ParseOrNull(control.Path);
            if (source == null || source.Kind != SourceKind.DeviceControl) continue;
            var key = (source.DeviceType, source.ControlName);
            lock (Gate)
            {
                bool known = Known.TryGetValue(key, out var nature);
                if (control.Nature == ValueNature.State)
                {
                    if (!known) continue;
                    Known.Remove(key);
                }
                else if (known && nature == control.Nature) continue;
                else Known[key] = control.Nature;
                System.Threading.Interlocked.Increment(ref _version);
            }
        }
    }

    /// <summary>The nature of a device control, as its backend described it; State when not described (yet).</summary>
    internal static ValueNature Of(string deviceType, string control)
    {
        lock (Gate)
            return Known.TryGetValue((deviceType ?? string.Empty, control ?? string.Empty), out var nature) ? nature : ValueNature.State;
    }

    /// <summary>Forgets everything learned (tests).</summary>
    internal static void Forget()
    {
        lock (Gate)
        {
            if (Known.Count == 0) return;
            Known.Clear();
            System.Threading.Interlocked.Increment(ref _version);
        }
    }
}
