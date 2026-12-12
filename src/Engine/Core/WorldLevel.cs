using FiveFury.Assets;

namespace HikariHopper.Core;

/// <summary>A DLC level a world can be shown at, as its menu names it.</summary>
/// <param name="Level">The base game, all DLC, or every update released up to a pack (through its folder).</param>
/// <param name="Name">The update's name, or its pack's folder when it has none here.</param>
/// <param name="Folder">The pack's folder, shown beside the name; "" for the base game and all DLC.</param>
internal sealed record WorldLevel(DlcLevel Level, string Name, string Folder)
{
    /// <summary>A level as the settings keep it: "base", "all", or the folder of the pack it goes up to.</summary>
    public static string Key(DlcLevel level) => level.Kind switch
    {
        DlcLevelKind.Base => "base",
        DlcLevelKind.All => "all",
        _ => level.PackName!,
    };

    /// <summary>A level kept by <see cref="Key"/>; the base game for none, the world's level until another is picked.</summary>
    public static DlcLevel Parse(string? key) => key switch
    {
        null or "" or "base" => DlcLevel.Base,
        "all" => DlcLevel.All,
        _ => DlcLevel.Through(key),
    };
}
