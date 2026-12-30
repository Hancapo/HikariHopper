namespace HikariHopper.Core;

/// <summary>A folder of a game's objects on the world's shelf: of other folders, or of objects.</summary>
/// <param name="name">What its objects are for, or where they're from, in plain words.</param>
/// <param name="folders">The folders in it; none for one of objects.</param>
/// <param name="objects">Its objects by name, its folders' included.</param>
internal sealed class WorldObjectFolder(string name, IReadOnlyList<WorldObjectFolder> folders, IReadOnlyList<WorldObject> objects)
{
    public string Name => name;

    public IReadOnlyList<WorldObjectFolder> Folders => folders;

    public IReadOnlyList<WorldObject> Objects => objects;

    /// <summary>The name of its icon; none for a plain folder's.</summary>
    public string? Icon { get; init; }

    /// <summary>Its icon's colour, 0xRRGGBB; of no matter with no icon.</summary>
    public uint Colour { get; init; }

    /// <summary>Whether it's by where its objects are from, and not by what they are: the two are shown apart.</summary>
    public bool BySource { get; init; }

    /// <summary>Whether its folders are the game's updates, each to be shown or not by itself.</summary>
    public bool Updates { get; init; }

    /// <summary>Other words its objects are called by, to find them by: a couch, of the sofas. In lower case, with no accents.</summary>
    public IReadOnlyList<string> Words { get; init; } = [];

    /// <summary>It with only those of its objects that are in <paramref name="these"/>, and the folders with some; null with none.</summary>
    public WorldObjectFolder? With(HashSet<WorldObject> these)
    {
        WorldObject[] left = [.. objects.Where(these.Contains)];
        return left.Length == 0 ? null : left.Length == objects.Count ? this
            : new WorldObjectFolder(name, [.. folders.Select(folder => folder.With(these)).OfType<WorldObjectFolder>()], left)
            {
                Icon = Icon, Colour = Colour, BySource = BySource, Updates = Updates, Words = Words,
            };
    }

    /// <summary>The names of the files that define its objects (GTA V's YTYPs).</summary>
    public IReadOnlyList<string> Files => field ??= [.. (folders.Count > 0 ? folders.SelectMany(folder => folder.Files)
        : objects.Select(item => item.Source).Distinct().Select(Path.GetFileName).OfType<string>().Where(file => file.Length > 0))
        .Distinct().Order(StringComparer.Ordinal)];
}
