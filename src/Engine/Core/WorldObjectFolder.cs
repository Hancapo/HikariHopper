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

    /// <summary>The names of the files that define its objects (GTA V's YTYPs).</summary>
    public IReadOnlyList<string> Files => field ??= [.. (folders.Count > 0 ? folders.SelectMany(folder => folder.Files)
        : objects.Select(item => item.Source).Distinct().Select(Path.GetFileName).OfType<string>().Where(file => file.Length > 0))
        .Distinct().Order(StringComparer.Ordinal)];
}
