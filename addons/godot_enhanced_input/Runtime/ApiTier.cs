using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;

// The compatibility classification of the public types (docs/api-tiers.md). Every public type is named in one list
// below, unless its script lives in the editor (Tooling) or the demo (Unsupported); a type in no list has no promise
// (Unsupported), and a test fails until it is classified. Adding a type to a list is a compatibility decision: review
// it like an API change. A member can be in another tier than its type: mark it [ApiTier(tier)].
[assembly: GodotEnhancedInput.ApiTier(GodotEnhancedInput.ApiTier.Extension,
    // Custom stages: modifiers, triggers, conditions and sequence nodes.
    typeof(GodotEnhancedInput.InputModifier), typeof(GodotEnhancedInput.ModifierContext), typeof(GodotEnhancedInput.ModifierMemory),
    typeof(GodotEnhancedInput.InputTrigger), typeof(GodotEnhancedInput.TriggerContext), typeof(GodotEnhancedInput.TriggerMemory),
    typeof(GodotEnhancedInput.TriggerProgress), typeof(GodotEnhancedInput.TriggerRole),
    typeof(GodotEnhancedInput.InputCondition), typeof(GodotEnhancedInput.ConditionContext),
    typeof(GodotEnhancedInput.SequenceNode), typeof(GodotEnhancedInput.SequenceContext), typeof(GodotEnhancedInput.NodeRun),
    typeof(GodotEnhancedInput.NodeResult), typeof(GodotEnhancedInput.IEventEffect),
    // Device backends, sources and outputs.
    typeof(GodotEnhancedInput.InputBackend), typeof(GodotEnhancedInput.BackendAttachment),
    typeof(GodotEnhancedInput.IHapticsOutput), typeof(GodotEnhancedInput.IAdaptiveTriggerOutput),
    typeof(GodotEnhancedInput.IForceFeedbackOutput), typeof(GodotEnhancedInput.GodotHapticsOutput),
    typeof(GodotEnhancedInput.IEyeTracker), typeof(GodotEnhancedInput.ICustomInputPayload), typeof(GodotEnhancedInput.CustomPayloads),
    typeof(GodotEnhancedInput.InputControlDescriptor),
    // The extension contract itself: faults caught from extensions (docs/extensions.md).
    typeof(GodotEnhancedInput.ExtensionSlot), typeof(GodotEnhancedInput.ExtensionFault), typeof(GodotEnhancedInput.ExtensionFaults),
    typeof(GodotEnhancedInput.InputExtensions), typeof(GodotEnhancedInput.InputExtensionInfo), typeof(GodotEnhancedInput.ExtensionCapabilities),
    typeof(GodotEnhancedInput.ExtensionRegistration))]
[assembly: GodotEnhancedInput.ApiTier(GodotEnhancedInput.ApiTier.Tooling,
    // The classification itself, validation, code generation, import and catalogues for tools.
    typeof(GodotEnhancedInput.ApiTier), typeof(GodotEnhancedInput.ApiTierAttribute), typeof(GodotEnhancedInput.ApiTiers),
    // Device catalogues for device views, and a recording's entries (read by the recording tools).
    typeof(GodotEnhancedInput.DeviceModel), typeof(GodotEnhancedInput.DeviceCatalog), typeof(GodotEnhancedInput.DeviceGroup), typeof(GodotEnhancedInput.RecordedInput), typeof(GodotEnhancedInput.RecordedTick), typeof(GodotEnhancedInput.RecordedInputKind),
    typeof(GodotEnhancedInput.BindingValidator), typeof(GodotEnhancedInput.BindingIssue), typeof(GodotEnhancedInput.LayoutIssue),
    typeof(GodotEnhancedInput.IssueSeverity), typeof(GodotEnhancedInput.InputDiagnosticCode), typeof(GodotEnhancedInput.InputDiagnosticCodes), typeof(GodotEnhancedInput.InputDiagnostic), typeof(GodotEnhancedInput.InputCodeGenerator), typeof(GodotEnhancedInput.InputMapImporter),
    typeof(GodotEnhancedInput.ImportedInputMap), typeof(GodotEnhancedInput.HelpAttribute), typeof(GodotEnhancedInput.StackEntryInfo),
    typeof(GodotEnhancedInput.InputControlCatalog), typeof(GodotEnhancedInput.InputControlEntry), typeof(GodotEnhancedInput.BindingEditing),
    typeof(GodotEnhancedInput.ConditionGraph),
    // Diagnostics, profiling and their views.
    typeof(GodotEnhancedInput.InputUserDiagnostics), typeof(GodotEnhancedInput.DiagnosticsPalette), typeof(GodotEnhancedInput.DiagnosticsReport),
    typeof(GodotEnhancedInput.DeviceReportEntry), typeof(GodotEnhancedInput.UserReportEntry), typeof(GodotEnhancedInput.BindingTraceStatus),
    typeof(GodotEnhancedInput.InputProfiler), typeof(GodotEnhancedInput.ProfilerSample), typeof(GodotEnhancedInput.ProfiledAction),
    typeof(GodotEnhancedInput.ProfiledBinding), typeof(GodotEnhancedInput.ProfiledEventStep), typeof(GodotEnhancedInput.ProfiledFrame),
    typeof(GodotEnhancedInput.ProfiledModifierStage), typeof(GodotEnhancedInput.ProfiledStepKind), typeof(GodotEnhancedInput.ProfiledTriggerResult),
    typeof(GodotEnhancedInput.InputProfilerTimeline), typeof(GodotEnhancedInput.InputProfilerView), typeof(GodotEnhancedInput.InputPipelineView),
    typeof(GodotEnhancedInput.InputScopeView), typeof(GodotEnhancedInput.ScopeValues), typeof(GodotEnhancedInput.PlotGroup),
    typeof(GodotEnhancedInput.AxisHistoryPlot), typeof(GodotEnhancedInput.InputDebugOverlay), typeof(GodotEnhancedInput.InputChannelMonitor),
    typeof(GodotEnhancedInput.IRawInputObserver), typeof(GodotEnhancedInput.EventArrivalStats), typeof(GodotEnhancedInput.GapStatistics),
    typeof(GodotEnhancedInput.ControlStatistics), typeof(GodotEnhancedInput.InputCapture), typeof(GodotEnhancedInput.CaptureChannel),
    typeof(GodotEnhancedInput.CaptureKind), typeof(GodotEnhancedInput.CapturedSample), typeof(GodotEnhancedInput.DeviceView),
    typeof(GodotEnhancedInput.DeviceVisualizer), typeof(GodotEnhancedInput.StickAnalyzer), typeof(GodotEnhancedInput.StickVisualizer),
    typeof(GodotEnhancedInput.OutputTester), typeof(GodotEnhancedInput.CalibrationWizard), typeof(GodotEnhancedInput.CalibrationSession),
    typeof(GodotEnhancedInput.CalibrationResult), typeof(GodotEnhancedInput.CalibrationStage), typeof(GodotEnhancedInput.CalibrationTarget),
    typeof(GodotEnhancedInput.RecordingInspector), typeof(GodotEnhancedInput.RecordingPlayback), typeof(GodotEnhancedInput.RecordingSummary))]

namespace GodotEnhancedInput;

/// <summary>
/// The compatibility promise a public type carries (docs/api-tiers.md). CLR visibility alone does not make a type part
/// of the supported contract: some types are public only because Godot or a tool needs them.
/// </summary>
public enum ApiTier
{
    /// <summary>Games use it: users, frames, actions, contexts, routes, resources and nodes. Stable from v1.0 on.</summary>
    Gameplay,
    /// <summary>For code that extends the plugin: custom stages, backends, sources and outputs. Stable from v1.0 on.</summary>
    Extension,
    /// <summary>Editor integration, validation, diagnostics, profiling and code generation. May change in a minor version.</summary>
    Tooling,
    /// <summary>Public for Godot or for samples only (the demo, editor widgets). No compatibility promise.</summary>
    Unsupported,
}

/// <summary>Puts public types, or one member, in an <see cref="ApiTier"/>. Read it with <see cref="ApiTiers.Of(System.Type)"/>.</summary>
/// <remarks>
/// On the assembly it lists types (every tier is such a list, Gameplay included). On a member (a method, property,
/// field, constructor or event) it puts that member in its <see cref="Tier"/> apart from the rest of its type, for
/// helpers a tool or an extension needs on a gameplay type.
/// </remarks>
[AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Constructor | AttributeTargets.Method | AttributeTargets.Property
                | AttributeTargets.Field | AttributeTargets.Event, AllowMultiple = true)]
public sealed class ApiTierAttribute : Attribute
{
    /// <summary>Puts <paramref name="types"/> (on the assembly) or the member it marks in <paramref name="tier"/>.</summary>
    public ApiTierAttribute(ApiTier tier, params Type[] types)
    {
        Tier = tier;
        Types = types ?? Array.Empty<Type>();
    }

    /// <summary>The tier.</summary>
    public ApiTier Tier { get; }

    /// <summary>The types in it.</summary>
    public IReadOnlyList<Type> Types { get; }
}

/// <summary>Which <see cref="ApiTier"/> a public type of the plugin is in.</summary>
public static class ApiTiers
{
    private static Dictionary<Type, ApiTier> _listed;

    /// <summary>
    /// The tier of a public type of the plugin: the one the assembly lists it in, else <see cref="ApiTier.Tooling"/>
    /// for a script under the editor folder, and <see cref="ApiTier.Unsupported"/> for the demo and for a type no list
    /// names (it carries no promise until it is classified). A nested type is in its outermost type's tier.
    /// </summary>
    /// <exception cref="ArgumentNullException">No type.</exception>
    public static ApiTier Of(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        while (type.DeclaringType != null) type = type.DeclaringType;
        if (type.IsConstructedGenericType) type = type.GetGenericTypeDefinition();
        _listed ??= Listed();
        if (_listed.TryGetValue(type, out var tier)) return tier;
        if (type.Namespace is { } ns && (ns == "GodotEnhancedInput.Demo" || ns.StartsWith("GodotEnhancedInput.Demo.", StringComparison.Ordinal)))
            return ApiTier.Unsupported;
        foreach (var script in type.GetCustomAttributes<ScriptPathAttribute>(false))
        {
            if (script.Path.Contains("/godot_enhanced_input/Editor/", StringComparison.Ordinal)
                || script.Path.EndsWith("/godot_enhanced_input/EnhancedInputPlugin.cs", StringComparison.Ordinal))
                return ApiTier.Tooling;
            if (script.Path.Contains("/godot_enhanced_input_demo/", StringComparison.Ordinal)) return ApiTier.Unsupported;
        }
        return ApiTier.Unsupported;
    }

    /// <summary>True when a type's tier comes from a list or from where its script lives, not from the unclassified default.</summary>
    /// <exception cref="ArgumentNullException">No type.</exception>
    public static bool IsClassified(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        while (type.DeclaringType != null) type = type.DeclaringType;
        if (type.IsConstructedGenericType) type = type.GetGenericTypeDefinition();
        _listed ??= Listed();
        if (_listed.ContainsKey(type)) return true;
        if (type.Namespace is { } ns && (ns == "GodotEnhancedInput.Demo" || ns.StartsWith("GodotEnhancedInput.Demo.", StringComparison.Ordinal)))
            return true;
        foreach (var script in type.GetCustomAttributes<ScriptPathAttribute>(false))
            if (script.Path.Contains("/godot_enhanced_input/Editor/", StringComparison.Ordinal)
                || script.Path.EndsWith("/godot_enhanced_input/EnhancedInputPlugin.cs", StringComparison.Ordinal)
                || script.Path.Contains("/godot_enhanced_input_demo/", StringComparison.Ordinal))
                return true;
        return false;
    }

    /// <summary>
    /// The tier of a public member: its own <see cref="ApiTierAttribute"/> when it has one (a property's or event's
    /// accessors follow it), else its type's (<see cref="Of(Type)"/>).
    /// </summary>
    /// <exception cref="ArgumentNullException">No member.</exception>
    public static ApiTier Of(MemberInfo member)
    {
        ArgumentNullException.ThrowIfNull(member);
        if (member is Type type) return Of(type);
        if (member.GetCustomAttribute<ApiTierAttribute>(false) is { } own) return own.Tier;
        if (member is MethodInfo { IsSpecialName: true } accessor && AccessorOwner(accessor) is { } owner) return Of(owner);
        return Of(member.DeclaringType);
    }

    // The property or event a get, set, add or remove method belongs to, or null for any other method.
    private static MemberInfo AccessorOwner(MethodInfo method)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var declaring = method.DeclaringType;
        if (declaring == null) return null;
        foreach (var property in declaring.GetProperties(all))
            if (Same(property.GetMethod, method) || Same(property.SetMethod, method)) return property;
        foreach (var @event in declaring.GetEvents(all))
            if (Same(@event.AddMethod, method) || Same(@event.RemoveMethod, method) || Same(@event.RaiseMethod, method)) return @event;
        return null;
    }

    // The same method however it was reflected (through a derived type, its ReflectedType differs).
    private static bool Same(MethodInfo a, MethodInfo b)
        => a != null && a.MetadataToken == b.MetadataToken && a.Module == b.Module;

    private static Dictionary<Type, ApiTier> Listed()
    {
        var listed = new Dictionary<Type, ApiTier>();
        foreach (var attribute in typeof(ApiTiers).Assembly.GetCustomAttributes<ApiTierAttribute>())
            foreach (var type in attribute.Types)
                if (type != null) listed[type] = attribute.Tier;
        return listed;
    }
}
