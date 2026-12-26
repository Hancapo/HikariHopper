using System.Numerics;

namespace HikariHopper.Core;

/// <summary>A game's maps as files: how one of the user's is written, and one of the game's or a file's read.</summary>
internal abstract class MapFormat
{
    /// <summary>A map file's extension, with the dot.</summary>
    public abstract string Extension { get; }

    /// <summary>The flags an object placed in a map is given.</summary>
    public virtual uint NewFlags => 0;

    /// <summary>
    /// The file of a map as it now is. One opened from a file keeps everything in it but what was changed.
    /// </summary>
    /// <exception cref="InvalidDataException">Something in it can't be written.</exception>
    public abstract byte[] Write(EditedMap map);

    /// <summary>Reads a map file's objects, those <paramref name="find"/> knows as it stands them.</summary>
    /// <exception cref="InvalidDataException">It isn't a map, or is broken.</exception>
    public abstract MapContents Read(byte[] data, Func<uint, WorldObject?> find);
}

/// <summary>What a map file has in it: the entities that can be edited (its interiors aren't), and how many it has in all.</summary>
internal sealed record MapContents(int Count, IReadOnlyList<MapEntity> Entities);

/// <summary>An entity of a map file: its place in it, what it places and where.</summary>
/// <param name="Index">Its place among the map's entities, which other maps can know it by.</param>
/// <param name="Hash">The archetype it's of.</param>
/// <param name="Children">How many entities it takes the place of from afar.</param>
/// <param name="Parent">The entity that takes its place from afar: its map's name, by hash (0 for this one), and its place in it.</param>
internal sealed record MapEntity(int Index, uint Hash, Matrix4x4 Transform, float Distance, float ChildDistance, int Children, (uint Map, int Index)? Parent)
{
    public uint Flags { get; init; }

    public uint Tint { get; init; }

    /// <summary>How much of the place's natural and artificial light it takes, of 255; whole, what the game finds for where it stands.</summary>
    public (byte Natural, byte Artificial) Light { get; init; } = (255, 255);

    /// <summary>Its level of detail, as the game's modders call it.</summary>
    public string Level { get; init; } = "";
}

/// <summary>What a map says of one of its objects besides where it stands.</summary>
/// <param name="Distance">How far it's seen from, in metres.</param>
/// <param name="Natural">How much of the place's natural light it takes, of 255 (<see cref="MapEntity.Light"/>).</param>
/// <param name="Artificial">How much of the place's artificial light it takes, of 255.</param>
internal readonly record struct ObjectValues(float Distance, byte Natural = 255, byte Artificial = 255)
{
    public uint Flags { get; init; }

    public uint Tint { get; init; }
}
