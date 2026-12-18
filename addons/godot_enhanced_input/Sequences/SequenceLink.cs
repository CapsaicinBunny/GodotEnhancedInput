using Godot;

namespace GodotEnhancedInput;

/// <summary>A link in an <see cref="InputSequence"/>: after node <see cref="From"/> comes node <see cref="To"/>.</summary>
[Tool]
public partial class SequenceLink : Resource
{
    /// <summary>The id of the node the link leaves.</summary>
    [Export] public int From { get; set; }

    /// <summary>The id of the node it leads to.</summary>
    [Export] public int To { get; set; }

    /// <summary>A link between two nodes.</summary>
    [IgnoreMember]
    public static SequenceLink Create(int from, int to) => new() { From = from, To = to };
}
