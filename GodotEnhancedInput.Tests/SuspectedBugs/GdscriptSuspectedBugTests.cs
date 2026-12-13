using System.Linq;
using System.Reflection;
using GodotEnhancedInput.Tests.Api;

namespace GodotEnhancedInput.Tests.SuspectedBugs;

/// <summary>
/// Suspected production bugs in the GDScript API after 1.0.0-alpha.6 (opt-in: they fail on the current code). Run with
/// <c>-- --explicit only --filter-class "*GdscriptSuspectedBugTests"</c>.
/// </summary>
public sealed class GdscriptSuspectedBugTests
{
    // Expected (CHANGELOG 1.0.0-alpha.6: "GEI, a GDScript class of named values for every enum the GDScript API takes or
    // returns"; docs/gdscript.md "Named values": "The GEI class … names every one of them"): every plugin enum in the
    // signature of a GDScript (snake_case) method or property has its GEI enum. Actual: InputDeviceInfo.get_family
    // (ControllerFamily), get_features and get_hardware_features (ControllerFeatures), get_role (DeviceRole) and
    // InputRouteConflict.get_reason (InputRouteConflictReason) return enums gei.gd does not name, so a script compares
    // them with bare numbers. Production: addons/godot_enhanced_input/Scripting/gei.gd, written from
    // GdscriptConstantsTests.Enums (the list in the tests that decides which enums it holds). Only direct signatures are
    // checked here; enums carried as ints in dictionaries (a route conflict's "reason") are not found by this test.
    [Fact(Explicit = true)]
    public void EveryEnumInAGdscriptSignature_HasItsNamedValues()
    {
        var asm = typeof(InputUser).Assembly;
        var named = GdscriptConstantsTests.Enums.Select(e => e.Enum).ToHashSet();
        var missing = new System.Collections.Generic.SortedSet<string>();
        void Check(System.Type t, string where)
        {
            if (t.IsByRef) t = t.GetElementType();
            t = System.Nullable.GetUnderlyingType(t) ?? t;
            if (t.IsEnum && t.Assembly == asm && !named.Contains(t)) missing.Add($"{t.Name} ({where})");
        }
        const BindingFlags Declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        foreach (var type in asm.GetExportedTypes().Where(t => typeof(Godot.GodotObject).IsAssignableFrom(t)))
        {
            foreach (var m in type.GetMethods(Declared).Where(m => char.IsLower(m.Name[0]) && !m.IsSpecialName))
            {
                Check(m.ReturnType, $"{type.Name}.{m.Name}");
                foreach (var p in m.GetParameters()) Check(p.ParameterType, $"{type.Name}.{m.Name}");
            }
            foreach (var p in type.GetProperties(Declared).Where(p => char.IsLower(p.Name[0])))
                Check(p.PropertyType, $"{type.Name}.{p.Name}");
        }
        Assert.Empty(missing);
    }
}
