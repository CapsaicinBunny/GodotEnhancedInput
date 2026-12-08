using System;

namespace GodotEnhancedInput;

/// <summary>
/// Who an <see cref="InputUser"/> is: its host's world, a storage slot and a generation. Two ids are equal only when all
/// three match, so users of two hosts never compare equal, and a closed user's id never matches a later user of the
/// same slot. Stable for the user's life and kept after <see cref="InputUser.Close"/>. It is not a player number, a
/// profile id or a network id, and it is not saved: a game that needs a lasting identity keeps its own.
/// </summary>
public readonly struct InputUserId : IEquatable<InputUserId>
{
    internal InputUserId(uint world, int slot, uint generation)
    {
        World = world;
        Slot = slot;
        Generation = generation;
    }

    internal uint World { get; }
    internal int Slot { get; }
    internal uint Generation { get; }

    /// <summary>False for the default value, which no user has.</summary>
    public bool IsValid => World != 0;

    public bool Equals(InputUserId other) => World == other.World && Slot == other.Slot && Generation == other.Generation;

    public override bool Equals(object obj) => obj is InputUserId other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(World, Slot, Generation);

    public static bool operator ==(InputUserId a, InputUserId b) => a.Equals(b);

    public static bool operator !=(InputUserId a, InputUserId b) => !a.Equals(b);

    /// <summary>A short form for logs: "user 3.1@2" (slot 3, generation 1, world 2).</summary>
    public override string ToString() => IsValid ? $"user {Slot}.{Generation}@{World}" : "user (none)";
}
