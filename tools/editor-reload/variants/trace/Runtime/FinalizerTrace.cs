// SCRATCH DIAGNOSTIC VARIANT (issue 180), never proposed: logs which add-on objects the .NET finalizer reaches.
using System.Collections.Concurrent;
using System.Threading;

namespace GodotEnhancedInput;

internal static class FinalizerTrace
{
    private static readonly ConcurrentDictionary<string, int[]> Counts = new();
    internal static void Hit(object o)
    {
        var name = o.GetType().Name;
        int n = Interlocked.Increment(ref Counts.GetOrAdd(name, _ => new int[1])[0]);
        bool always = o is EditorOnlyMarker;
        if (always || (n & (n - 1)) == 0) System.Console.Error.WriteLine($"GEI-FIN {System.DateTime.Now:HH:mm:ss.fff} {name} n={n}");
    }
}

internal interface EditorOnlyMarker { }

partial class ActionBinding { ~ActionBinding() => FinalizerTrace.Hit(this); }
partial class ActionEventEffect { ~ActionEventEffect() => FinalizerTrace.Hit(this); }
partial class ActionLayoutOverride { ~ActionLayoutOverride() => FinalizerTrace.Hit(this); }
partial class ActionSubscription { ~ActionSubscription() => FinalizerTrace.Hit(this); }
partial class BindingLayoutOverride { ~BindingLayoutOverride() => FinalizerTrace.Hit(this); }
partial class BranchCase { ~BranchCase() => FinalizerTrace.Hit(this); }
partial class ContextHandle { ~ContextHandle() => FinalizerTrace.Hit(this); }
partial class ContextLayoutOverride { ~ContextLayoutOverride() => FinalizerTrace.Hit(this); }
partial class DeviceProfile { ~DeviceProfile() => FinalizerTrace.Hit(this); }
#if TOOLS
partial class EnhancedInputDebuggerPlugin : EditorOnlyMarker { ~EnhancedInputDebuggerPlugin() => FinalizerTrace.Hit(this); }
#endif
#if TOOLS
partial class EnhancedInputInspector : EditorOnlyMarker { ~EnhancedInputInspector() => FinalizerTrace.Hit(this); }
#endif
partial class EnhancedInputResource { ~EnhancedInputResource() => FinalizerTrace.Hit(this); }
partial class HapticEffect { ~HapticEffect() => FinalizerTrace.Hit(this); }
partial class HapticHandle { ~HapticHandle() => FinalizerTrace.Hit(this); }
partial class InjectionHandle { ~InjectionHandle() => FinalizerTrace.Hit(this); }
partial class InputBindingLayout { ~InputBindingLayout() => FinalizerTrace.Hit(this); }
partial class InputCondition { ~InputCondition() => FinalizerTrace.Hit(this); }
partial class InputControlScheme { ~InputControlScheme() => FinalizerTrace.Hit(this); }
partial class InputDeviceInfo { ~InputDeviceInfo() => FinalizerTrace.Hit(this); }
partial class InputEnumOption { ~InputEnumOption() => FinalizerTrace.Hit(this); }
partial class InputFrame { ~InputFrame() => FinalizerTrace.Hit(this); }
partial class InputFrameSnapshot { ~InputFrameSnapshot() => FinalizerTrace.Hit(this); }
partial class InputModifier { ~InputModifier() => FinalizerTrace.Hit(this); }
partial class InputRebindSession { ~InputRebindSession() => FinalizerTrace.Hit(this); }
partial class InputRoute { ~InputRoute() => FinalizerTrace.Hit(this); }
partial class InputRouteConflict { ~InputRouteConflict() => FinalizerTrace.Hit(this); }
partial class InputScope { ~InputScope() => FinalizerTrace.Hit(this); }
partial class InputSequence { ~InputSequence() => FinalizerTrace.Hit(this); }
partial class InputSource { ~InputSource() => FinalizerTrace.Hit(this); }
partial class InputTester { ~InputTester() => FinalizerTrace.Hit(this); }
partial class InputTrigger { ~InputTrigger() => FinalizerTrace.Hit(this); }
partial class InputUser { ~InputUser() => FinalizerTrace.Hit(this); }
partial class InputUserControlSchemes { ~InputUserControlSchemes() => FinalizerTrace.Hit(this); }
partial class InputUserDiagnostics { ~InputUserDiagnostics() => FinalizerTrace.Hit(this); }
partial class InputUserHaptics { ~InputUserHaptics() => FinalizerTrace.Hit(this); }
partial class InputUserLayouts { ~InputUserLayouts() => FinalizerTrace.Hit(this); }
partial class InputUserOptions { ~InputUserOptions() => FinalizerTrace.Hit(this); }
partial class InputUserOwnership { ~InputUserOwnership() => FinalizerTrace.Hit(this); }
partial class InputUserProfiles { ~InputUserProfiles() => FinalizerTrace.Hit(this); }
partial class InputUserPrompts { ~InputUserPrompts() => FinalizerTrace.Hit(this); }
partial class InputUserRebinding { ~InputUserRebinding() => FinalizerTrace.Hit(this); }
partial class InputUserRecording { ~InputUserRecording() => FinalizerTrace.Hit(this); }
partial class InputUserSensors { ~InputUserSensors() => FinalizerTrace.Hit(this); }
partial class InputUserSettings { ~InputUserSettings() => FinalizerTrace.Hit(this); }
partial class InputUserView { ~InputUserView() => FinalizerTrace.Hit(this); }
partial class PromptIconSet { ~PromptIconSet() => FinalizerTrace.Hit(this); }
partial class RebindCapture { ~RebindCapture() => FinalizerTrace.Hit(this); }
#if TOOLS
partial class ResourceSlotPicker : EditorOnlyMarker { ~ResourceSlotPicker() => FinalizerTrace.Hit(this); }
#endif
partial class RuleScope { ~RuleScope() => FinalizerTrace.Hit(this); }
partial class SequenceLink { ~SequenceLink() => FinalizerTrace.Hit(this); }
partial class SequenceNode { ~SequenceNode() => FinalizerTrace.Hit(this); }
partial class TouchLayout { ~TouchLayout() => FinalizerTrace.Hit(this); }
partial class VirtualControlHandle { ~VirtualControlHandle() => FinalizerTrace.Hit(this); }
