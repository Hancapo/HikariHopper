using System.Numerics;
using HikariHopper.Rendering.World;

namespace HikariHopper.Core;

/// <summary>A game's maps as files: how one of the user's is written, and one of the game's or a file's read.</summary>
internal abstract class MapFormat
{
    /// <summary>A map file's extension, with the dot.</summary>
    public abstract string Extension { get; }

    /// <summary>What a file of a mod for the game is, by its extension in lower case, with the dot.</summary>
    public virtual ProjectFileKind KindOf(string extension) => extension == Extension ? ProjectFileKind.Map : ProjectFileKind.Other;

    /// <summary>The flags an object placed in a map is given.</summary>
    public virtual uint NewFlags => 0;

    /// <summary>What an object's flags say of it.</summary>
    public virtual MapFlags Flags => MapFlags.None;

    /// <summary>How much an object matters, by the number its map has for it: what the game loads whatever happens is the first.</summary>
    public virtual IReadOnlyList<string> Priorities => [];

    /// <summary>What a map's own flags say of it.</summary>
    public virtual IReadOnlyList<MapFlag> OwnFlags => [];

    /// <summary>The fields of a kind of thing maps have in them.</summary>
    public virtual IReadOnlyList<PartField> Fields(MapContent content) => [];

    /// <summary>What a file keeps of new values of the fields of a kind of thing: the nearest it has room for.</summary>
    public virtual IReadOnlyList<object> Kept(MapContent content, IReadOnlyList<object> before, IReadOnlyList<object> values) => values;

    /// <summary>What a map says of itself as it now is; null where its file doesn't say anything.</summary>
    public virtual MapSheet? Describe(EditedMap map) => null;

    /// <summary>The edition of the game a mod's file is made for; null when it doesn't say, or is the same for all.</summary>
    /// <exception cref="IOException">It can't be read.</exception>
    /// <exception cref="UnauthorizedAccessException">It can't be read.</exception>
    public virtual GameEditionInfo? EditionOf(string file) => null;

    /// <summary>The edition a mod for <paramref name="edition"/> can be made for instead; null where there's none.</summary>
    public virtual GameEditionInfo? ConvertsTo(GameEditionInfo edition) => null;

    /// <summary>Whether files of an extension, in lower case and with the dot, aren't the same for each edition.</summary>
    public virtual bool Converts(string extension) => false;

    /// <summary>A file that isn't the same for each edition, made for one of them; null for one that's for it already.</summary>
    /// <exception cref="Exception">It can't be: <see cref="ProblemIn"/> says why.</exception>
    public virtual byte[]? Convert(string name, byte[] data, GameEditionInfo to) => null;

    /// <summary>What's wrong with a file that couldn't be converted, in a few words.</summary>
    public virtual string ProblemIn(Exception error) => error.Message;

    /// <summary>
    /// The file of a map as it now is. One opened from a file keeps everything in it but what was changed, and the edition
    /// of the game it's for; any other is for this one.
    /// </summary>
    /// <exception cref="InvalidDataException">Something in it can't be written.</exception>
    public abstract byte[] Write(EditedMap map);

    /// <summary>Reads a map file's objects, those <paramref name="find"/> knows as it stands them.</summary>
    /// <exception cref="InvalidDataException">It isn't a map, or is broken.</exception>
    public abstract MapContents Read(byte[] data, Func<uint, WorldObject?> find);
}

/// <summary>What a map file has in it: its objects, and how many entities it has in all, the interiors it places included.</summary>
internal sealed record MapContents(int Count, IReadOnlyList<MapEntity> Entities)
{
    /// <summary>What else it has in it: its interiors, its grass.</summary>
    public IReadOnlyList<MapPart> Parts { get; init; } = [];

    /// <summary>The map with the low-detail models of its entities, by its name's hash; 0 for none.</summary>
    public uint Parent { get; init; }
}

/// <summary>An interior a map places: which, where it stands, how far what's in it is seen from, and the sets of things it starts with.</summary>
internal sealed record MapInterior(uint Hash, Vector3 Position, Quaternion Rotation, float Distance, IReadOnlyList<uint> Sets);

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

    /// <summary>How much it matters (<see cref="MapFormat.Priorities"/>).</summary>
    public int Priority { get; init; }

    /// <summary>The number its map tells it from its other objects by.</summary>
    public uint Guid { get; init; }

    /// <summary>What else it has, as it's called: a ladder, a particle effect.</summary>
    public IReadOnlyList<string> Extensions { get; init; } = [];

    /// <summary>What its map says of it, seen from <paramref name="distance"/>.</summary>
    public ObjectValues Values(float distance) => new(distance, Light.Natural, Light.Artificial)
    {
        Flags = Flags, Tint = Tint, Priority = Priority, ChildDistance = ChildDistance, Guid = Guid,
    };
}

/// <summary>What the flags of a game's map objects say.</summary>
/// <param name="Places">What the objects are seen in besides the view itself, and the flags that leave one out of it or keep it to it.</param>
/// <param name="Groups">The other flags, under what they're about.</param>
/// <param name="Kept">Those that say how the map is put together: they stay as they are.</param>
internal sealed record MapFlags(IReadOnlyList<MapFlagPlace> Places, IReadOnlyList<MapFlagGroup> Groups, uint Kept)
{
    /// <summary>Every flag on its own, the lowest bit first, as the game has them.</summary>
    public IReadOnlyList<MapFlag> All { get; } =
    [
        .. Places.SelectMany(place => new MapFlag[] { new($"{place.Name}: Hidden", place.Hidden, place.Tip, place.HiddenExact), new($"{place.Name}: Only", place.Only, place.Tip, place.OnlyExact) })
            .Concat(Groups.SelectMany(group => group.Flags)).OrderBy(flag => flag.Bit),
    ];

    public static readonly MapFlags None = new([], [], 0);

    /// <summary>Those with a name here.</summary>
    public uint Named => Places.Aggregate(0u, (all, place) => all | place.Hidden | place.Only) | Groups.SelectMany(group => group.Flags).Aggregate(0u, (all, flag) => all | flag.Bit);
}

/// <summary>Something objects are seen in: shadows, or water's reflections.</summary>
internal sealed record MapFlagPlace(string Name, uint Hidden, uint Only, string Tip, string HiddenExact, string OnlyExact);

/// <summary>Flags about the same thing.</summary>
internal sealed record MapFlagGroup(string Name, IReadOnlyList<MapFlag> Flags);

/// <summary>A flag, and what it does.</summary>
/// <param name="Exact">What the game itself calls it, without what all of its kind begin with, such as FLAG_ (<see cref="WorldToolSettings.ExactFlags"/>).</param>
internal sealed record MapFlag(string Name, uint Bit, string Tip, string Exact);

/// <summary>What a map says of one of its objects besides where it stands.</summary>
/// <param name="Distance">How far it's seen from, in metres.</param>
/// <param name="Natural">How much of the place's natural light it takes, of 255 (<see cref="MapEntity.Light"/>).</param>
/// <param name="Artificial">How much of the place's artificial light it takes, of 255.</param>
internal readonly record struct ObjectValues(float Distance, byte Natural = 255, byte Artificial = 255)
{
    public uint Flags { get; init; }

    /// <summary>The row of its model's colours it takes.</summary>
    public uint Tint { get; init; }

    /// <summary>How much it matters (<see cref="MapFormat.Priorities"/>).</summary>
    public int Priority { get; init; }

    /// <summary>For one that takes the place of others from afar, how far those are seen from.</summary>
    public float ChildDistance { get; init; }

    /// <summary>The number its map tells it from its other objects by.</summary>
    public uint Guid { get; init; }

    /// <summary>What the world shows of them where the object stands.</summary>
    public ObjectLook Look => new(Natural, Artificial, Flags, Tint);
}
