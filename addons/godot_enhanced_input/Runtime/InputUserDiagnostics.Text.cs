namespace GodotEnhancedInput;

// GDScript's form of HardwareMonitor (a plain C# object): what it measured, as its text report.
public sealed partial class InputUserDiagnostics
{
    /// <summary>
    /// GDScript: what the running hardware monitor measured (<see cref="HardwareMonitor"/>): every channel's statistics
    /// and the findings (drift, noise, axes that did not reach their ends), as its text report
    /// (<see cref="InputChannelMonitor.ToText"/>); "" while none runs.
    /// </summary>
    [UserRead]
    public string get_hardware_monitor_text() => HardwareMonitor?.ToText() ?? string.Empty;
}
