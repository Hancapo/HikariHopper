using System.Numerics;

namespace HikariHopper.Core;

/// <summary>A box of the world, by its corners.</summary>
internal readonly record struct MapBox(Vector3 Min, Vector3 Max)
{
    /// <summary>The box that holds both.</summary>
    public MapBox With(MapBox other) => new(Vector3.Min(Min, other.Min), Vector3.Max(Max, other.Max));

    /// <summary>The box a sphere is in.</summary>
    public static MapBox Around(Vector3 center, float radius) => new(center - new Vector3(radius), center + new Vector3(radius));
}

/// <summary>Where a map's extents come from.</summary>
internal enum MapExtents
{
    /// <summary>Its file's, grown to hold what was moved or added since.</summary>
    Kept,

    /// <summary>What's in it, worked out as it's saved.</summary>
    Measured,

    /// <summary>The user, who typed them (<see cref="MapValues.Entities"/>, <see cref="MapValues.Streaming"/>).</summary>
    Typed,
}

/// <summary>What a map says of itself, that can be changed.</summary>
internal sealed record MapValues
{
    /// <summary>The map with the low-detail models of its entities, by its name's hash; 0 for none.</summary>
    public uint Parent { get; init; }

    public uint Flags { get; init; }

    public MapExtents Extents { get; init; }

    /// <summary>What its entities are within.</summary>
    public MapBox Entities { get; init; }

    /// <summary>Where it's loaded from.</summary>
    public MapBox Streaming { get; init; }

    /// <summary>The dictionaries of collisions its entities use, by their names' hashes.</summary>
    public IReadOnlyList<uint> Physics { get; init; } = [];

    /// <summary>What the tool that made it says of it.</summary>
    public MapBlock Block { get; init; } = new();

    public bool Same(MapValues other) => this with { Physics = other.Physics } == other && Physics.SequenceEqual(other.Physics);
}

/// <summary>What the tool that made a map says of it.</summary>
internal sealed record MapBlock
{
    public string Name { get; init; } = "";

    public string Owner { get; init; } = "";

    public string ExportedBy { get; init; } = "";

    public string Time { get; init; } = "";
}

/// <summary>What a map says of itself as it would be saved now.</summary>
/// <param name="Values">What can be changed, its extents worked out.</param>
/// <param name="Content">What's in it, as its file has it.</param>
/// <param name="FarParents">How many of its entities have their low-detail model in its parent: it can't go without.</param>
internal sealed record MapSheet(MapValues Values, IReadOnlyList<string> Content, int FarParents);
