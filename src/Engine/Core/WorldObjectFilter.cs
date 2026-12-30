namespace HikariHopper.Core;

/// <summary>What an object can have that it's looked for by.</summary>
[Flags]
internal enum ObjectTraits : byte
{
    None = 0,

    /// <summary>Lights of its own.</summary>
    Lights = 1,

    /// <summary>Its own collision, rather than a map's or none.</summary>
    Collision = 2,

    /// <summary>Pieces that break off or move.</summary>
    Breaks = 4,

    /// <summary>It's only there at some hours.</summary>
    Hours = 8,
}

/// <summary>
/// Which of a game's objects are wanted: by how large they are, what they have, and where they're from. It leaves none out
/// until something's chosen.
/// </summary>
internal sealed class WorldObjectFilter
{
    // Where each size but the first starts: a model's longest side, in metres.
    private static readonly float[] Steps = [.5f, 2, 10, 50];

    /// <summary>How many sizes there are: under half a metre, up to 2, 10 and 50, and over.</summary>
    public const int Sizes = 5;

    /// <summary>Which size a model this long is.</summary>
    public static int SizeOf(float length) => Steps.Count(step => length >= step);

    /// <summary>The sizes wanted; any for none.</summary>
    public SortedSet<int> Size { get; } = [];

    /// <summary>What they're all to have.</summary>
    public ObjectTraits Traits { get; set; }

    /// <summary>Where those left out are from, by the paths of <see cref="Sources"/>.</summary>
    public HashSet<string> Without { get; } = new(StringComparer.Ordinal);

    /// <summary>Whether it leaves none out.</summary>
    public bool IsEmpty => Size.Count == 0 && Traits == ObjectTraits.None && Without.Count == 0;

    public void Clear()
    {
        Size.Clear();
        Traits = ObjectTraits.None;
        Without.Clear();
    }

    /// <summary>
    /// Where a world's objects are from: the mod open beside it, if there's one, each of its folders of that, and in the
    /// one of its updates each of them, by its path ("DLC/Heists").
    /// </summary>
    public static IReadOnlyList<(string Path, WorldObjectFolder Folder)> Sources(IReadOnlyList<WorldObjectFolder> folders, WorldObjectFolder? project) =>
        [.. project is null ? [] : new[] { (project.Name, project) }, .. folders.Where(folder => folder.BySource).SelectMany(folder => folder.Updates && folder.Folders.Count > 0
            ? folder.Folders.Select(inside => (PathOf(folder, inside), inside)) : [(folder.Name, folder)])];

    internal static string PathOf(WorldObjectFolder folder, WorldObjectFolder inside) => $"{folder.Name}/{inside.Name}";

    /// <summary>
    /// The objects it lets through, in their order. A part of it can be passed over, to count what each choice of that
    /// part would let through.
    /// </summary>
    public IReadOnlyList<WorldObject> Of(IReadOnlyList<WorldObject> objects, WorldIndex world, WorldObjectFolder? project, bool size = true, bool traits = true, bool sources = true)
    {
        size &= Size.Count > 0;
        traits &= Traits != ObjectTraits.None;
        // By which object it is, not what it says: two would be compared by all of it.
        HashSet<WorldObject>? without = sources && Without.Count > 0 ? new(ReferenceEqualityComparer.Instance) : null;
        if (without is not null)
            foreach ((string path, WorldObjectFolder folder) in Sources(world.ObjectFolders, project))
                if (Without.Contains(path))
                    without.UnionWith(folder.Objects);
        if (!size && !traits && without is null)
            return objects;
        var through = new List<WorldObject>();
        foreach (WorldObject item in objects)
        {
            if (without?.Contains(item) == true)
                continue;
            if (size || traits)
            {
                (int its, ObjectTraits has) = world.TraitsOf(item);
                if (size && !Size.Contains(its) || traits && (has & Traits) != Traits)
                    continue;
            }
            through.Add(item);
        }
        return through;
    }
}
