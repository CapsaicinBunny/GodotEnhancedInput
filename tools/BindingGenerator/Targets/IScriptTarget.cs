using BindingGenerator.Core;

namespace BindingGenerator.Targets;

/// <summary>
/// One scripting language. The core (Core/) decides which C# members reach scripts and as which Godot-callable methods;
/// a target renders that model for its language: its type names, its own naming rules (reserved words, names its base
/// classes already use), and its files (a manifest for docs, helper scripts). Adding a language means adding a target,
/// not changing the analysis.
/// </summary>
internal interface IScriptTarget
{
    /// <summary>The name on the command line (--target).</summary>
    string Name { get; }

    /// <summary>Problems with the model in this language (a name it reserves, a name a base class already has).</summary>
    IEnumerable<Diagnostic> Validate(ApiModel model, Analyzer analyzer);

    /// <summary>The files this target owns, by path relative to the repository, with their text.</summary>
    SortedDictionary<string, string> Emit(ApiModel model);
}
