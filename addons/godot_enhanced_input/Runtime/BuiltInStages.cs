using System;
using System.Collections.Generic;

namespace GodotEnhancedInput;

/// <summary>What kind of stage a built-in is: the base type it derives from.</summary>
internal enum StageKind
{
    Modifier,
    Trigger,
    Condition,
    SequenceNode,
}

/// <summary>One built-in stage, as its <see cref="BuiltInStageAttribute"/> describes it.</summary>
internal readonly record struct BuiltInStageInfo(Type Type, StageKind Kind, string Category, string Summary);

/// <summary>
/// The plugin's own stages. <see cref="All"/> is generated from the <see cref="BuiltInStageAttribute"/>s (Generated/
/// BuiltInStages.g.cs): a static table, so nothing reflects over types at run time.
/// </summary>
internal static partial class BuiltInStages
{
    /// <summary>A built-in stage's entry; false for any other type (a project's, or a subclass of a built-in).</summary>
    public static bool TryGet(Type type, out BuiltInStageInfo info)
    {
        if (type != null) return Index.ByType.TryGetValue(type, out info);
        info = default;
        return false;
    }

    // In a nested class so the table (in the other part) is initialized first.
    private static class Index
    {
        public static readonly Dictionary<Type, BuiltInStageInfo> ByType = Build();

        private static Dictionary<Type, BuiltInStageInfo> Build()
        {
            var map = new Dictionary<Type, BuiltInStageInfo>(All.Length);
            foreach (var stage in All) map.Add(stage.Type, stage);
            return map;
        }
    }
}
