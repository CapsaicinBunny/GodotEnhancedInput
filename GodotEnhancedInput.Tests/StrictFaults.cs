using System.Runtime.CompilerServices;

namespace GodotEnhancedInput.Tests;

internal static class StrictFaults
{
    // The whole suite runs in strict mode: a bug in the plugin's own code that the fault isolation catches is thrown
    // into the test that hit it, instead of passing as "input quietly turned off". Third-party faults stay isolated.
    [ModuleInitializer]
    internal static void Enable() => ExtensionFaults.ThrowInternalFaults = true;
}
