using System.Numerics;
using HikariHopper.Rendering.World;

namespace HikariHopper.Core;

/// <summary>What a map can have in it, in the order they're listed.</summary>
internal enum MapContent
{
    /// <summary>Its objects (<see cref="PlacedObject"/>); the others are <see cref="MapPart"/>s.</summary>
    Entities,

    /// <summary>The interiors it places.</summary>
    MloInstances,

    /// <summary>Patches of plants.</summary>
    GrassBatches,
}

/// <summary>What a field of a part of a map holds, and so how it's shown and typed.</summary>
internal enum PartFieldKind
{
    /// <summary>A number: a <see cref="float"/>.</summary>
    Number,

    /// <summary>A whole number: a <see cref="uint"/>.</summary>
    Whole,

    /// <summary>Three numbers: a <see cref="Vector3"/>.</summary>
    Vector,

    /// <summary>A <see cref="Quaternion"/>, in degrees about X, Y and Z.</summary>
    Rotation,

    /// <summary>A name, by its hash: a <see cref="uint"/>.</summary>
    Name,

    /// <summary>Any number of names: an <see cref="IReadOnlyList{T}"/> of hashes.</summary>
    Names,

    /// <summary>Flags: a <see cref="uint"/>.</summary>
    Flags,
}

/// <summary>A field of a kind of part: what it's called, and what it takes.</summary>
internal sealed record PartField(string Label, PartFieldKind Kind)
{
    /// <summary>The section it begins; empty for one in the section of the one before.</summary>
    public string Section { get; init; } = "";

    public string Tip { get; init; } = "";

    public string Unit { get; init; } = "";

    /// <summary>What a pixel of a drag adds to it.</summary>
    public float Step { get; init; } = 1;

    /// <summary>What it can be from and to: with <see cref="Slides"/>, along a slider.</summary>
    public (float Least, float Most)? Limits { get; init; }

    public bool Slides { get; init; }

    /// <summary>Whether it can only be looked at.</summary>
    public bool Fixed { get; init; }

    /// <summary>What a vector's three numbers are.</summary>
    public IReadOnlyList<string> Letters { get; init; } = ["X", "Y", "Z"];

    public IReadOnlyList<MapFlag> Flags { get; init; } = [];
}

/// <summary>Something a map has in it that isn't an object of its: an interior, or a patch of grass.</summary>
internal sealed class MapPart
{
    private readonly Func<IReadOnlyList<object>, MapInterior>? interiorOf;
    private IReadOnlyList<object> values;

    /// <param name="index">Its place among those of its kind in the map's file.</param>
    /// <param name="values">What its fields (<see cref="MapFormat.Fields"/>) have in the file.</param>
    public MapPart(MapContent content, int index, IReadOnlyList<object> values, Func<IReadOnlyList<object>, MapInterior>? interiorOf = null)
    {
        (Content, Index, Original, this.values, this.interiorOf) = (content, index, values, values, interiorOf);
        Interior = interiorOf?.Invoke(values);
    }

    public MapContent Content { get; }

    public int Index { get; }

    public IReadOnlyList<object> Values
    {
        get => values;
        internal set
        {
            values = value;
            Interior = interiorOf?.Invoke(value);
        }
    }

    public IReadOnlyList<object> Original { get; }

    /// <summary>Whether its map's file has it otherwise.</summary>
    public bool Changed => !Same(values, Original);

    /// <summary>What it's called by, as a hash: the first of its fields that's a name.</summary>
    public required Func<IReadOnlyList<object>, uint> Named { get; init; }

    /// <summary>The interior it places; none for another kind.</summary>
    public MapInterior? Interior { get; private set; }

    /// <summary>Where it is, for one whose place doesn't change.</summary>
    public MapBox Box { get; init; }

    /// <summary>How many things are in it: a batch's plants. None for one that's a thing itself.</summary>
    public int? Count { get; init; }

    /// <summary>What keeps it from being deleted, as it's said; null for nothing.</summary>
    public string? Kept { get; init; }

    public static bool Same(IReadOnlyList<object> values, IReadOnlyList<object> others) =>
        values.Count == others.Count && values.Zip(others).All(pair => pair is (IReadOnlyList<uint> one, IReadOnlyList<uint> other) ? one.SequenceEqual(other) : pair.First.Equals(pair.Second));
}
