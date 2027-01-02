namespace HikariHopper.Core;

/// <summary>What a <see cref="WorldDlcLevel"/> takes in.</summary>
internal enum WorldDlcKind
{
    /// <summary>Every DLC pack.</summary>
    All,

    /// <summary>The base game, no DLC pack.</summary>
    Base,

    /// <summary>Every update released up to a pack, that pack's included.</summary>
    Through,
}

/// <summary>
/// A DLC level a game's world is shown at: the base game, all DLC, or every update released up to a pack, by its folder
/// (<see cref="PackName"/>). Each game's module turns it into its own library's when it builds its world.
/// </summary>
internal sealed record WorldDlcLevel
{
    private WorldDlcLevel(WorldDlcKind kind, string? packName) => (Kind, PackName) = (kind, packName);

    /// <summary>Every DLC pack.</summary>
    public static WorldDlcLevel All { get; } = new(WorldDlcKind.All, null);

    /// <summary>The base game.</summary>
    public static WorldDlcLevel Base { get; } = new(WorldDlcKind.Base, null);

    /// <summary>Every update released up to the pack in folder <paramref name="packName"/>.</summary>
    /// <exception cref="ArgumentException"><paramref name="packName"/> is empty.</exception>
    public static WorldDlcLevel Through(string packName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packName);
        return new(WorldDlcKind.Through, packName);
    }

    /// <summary>What it takes in.</summary>
    public WorldDlcKind Kind { get; }

    /// <summary>The folder of the pack it goes up to; null unless <see cref="Kind"/> is <see cref="WorldDlcKind.Through"/>.</summary>
    public string? PackName { get; }
}

/// <summary>A DLC level a world can be shown at, as its menu names it.</summary>
/// <param name="Level">The base game, all DLC, or every update released up to a pack (through its folder).</param>
/// <param name="Name">The update's name, or its pack's folder when it has none here.</param>
/// <param name="Folder">The pack's folder, shown beside the name; "" for the base game and all DLC.</param>
internal sealed record WorldLevel(WorldDlcLevel Level, string Name, string Folder)
{
    /// <summary>A level as the settings keep it: "base", "all", or the folder of the pack it goes up to.</summary>
    public static string Key(WorldDlcLevel level) => level.Kind switch
    {
        WorldDlcKind.Base => "base",
        WorldDlcKind.All => "all",
        _ => level.PackName!,
    };

    /// <summary>Whether a level kept by <see cref="Key"/> in another edition of the game is this one: its pack's folder can have the edition's own ending.</summary>
    public bool IsOf(string key) => Folder.Length > 0 && (string.Equals(key, Folder, StringComparison.OrdinalIgnoreCase) || key.StartsWith(Folder + "_", StringComparison.OrdinalIgnoreCase));

    /// <summary>A level kept by <see cref="Key"/>; the base game for none, the world's level until another is picked.</summary>
    public static WorldDlcLevel Parse(string? key) => key switch
    {
        null or "" or "base" => WorldDlcLevel.Base,
        "all" => WorldDlcLevel.All,
        _ => WorldDlcLevel.Through(key),
    };
}
