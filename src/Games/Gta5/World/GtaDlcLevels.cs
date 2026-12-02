using CommonFury.Dlc;
using FiveFury.Assets;

namespace HikariHopper.Core;

/// <summary>A DLC level a world can be shown at, as its menu names it.</summary>
/// <param name="Level">What the game is opened at.</param>
/// <param name="Name">The update's name, or its pack's folder when it has none here.</param>
/// <param name="Folder">The pack's folder, shown beside the name; "" for the base game and all DLC.</param>
internal sealed record WorldLevel(DlcLevel Level, string Name, string Folder);

/// <summary>
/// The DLC levels GTA V's world can be shown at: the base game, and each content pack in the order the game loads them,
/// up to the last, which is all DLC. The patch packs (patchdayNng, patch20xx_xx) load before every content pack whatever the level, so they
/// aren't levels of their own; a pack's Enhanced companion (its folder with _g9ec), which loads right after it, goes
/// with it.
/// </summary>
internal static class GtaDlcLevels
{
    public static WorldLevel Base { get; } = new(DlcLevel.Base, "Base game", "");

    /// <summary>The levels of a mounted game, last loaded first: the content packs, the base game.</summary>
    public static IReadOnlyList<WorldLevel> Of(GameInstallation game) =>
        From(game.DlcLoadOrder.Select(pack => (pack.ListPath.TrimEnd('/').Split('/')[^1], IsContent(pack.Setup.EffectivePackType))));

    /// <summary>
    /// The levels of a load order, as each pack's folder and whether it's a content pack, last loaded first. The first,
    /// up to the last pack, mounts what all DLC does: it is all DLC, so the world goes on to a pack the game adds later.
    /// </summary>
    public static IReadOnlyList<WorldLevel> From(IEnumerable<(string Folder, bool Content)> loadOrder)
    {
        var packs = new List<WorldLevel>();
        foreach ((string folder, bool content) in loadOrder)
        {
            if (!content)
                continue;
            if (packs.Count > 0 && folder.EndsWith("_g9ec", StringComparison.OrdinalIgnoreCase)
                && string.Equals(folder[..^"_g9ec".Length], packs[^1].Folder, StringComparison.OrdinalIgnoreCase))
                packs[^1] = packs[^1] with { Level = DlcLevel.Through(folder) };
            else
                packs.Add(new WorldLevel(DlcLevel.Through(folder), Names.GetValueOrDefault(folder, folder), folder));
        }
        packs.Reverse();
        if (packs.Count > 0)
            packs[0] = packs[0] with { Level = DlcLevel.All };
        return [.. packs, Base];
    }

    private static bool IsContent(DlcPackType type) => type.Value is "EXTRACONTENT_COMPAT_PACK" or "EXTRACONTENT_PAID_PACK";

    /// <summary>A level as the settings keep it: "base", "all", or the folder of the pack it goes up to.</summary>
    public static string Key(DlcLevel level) => level.Kind switch
    {
        DlcLevelKind.Base => "base",
        DlcLevelKind.All => "all",
        _ => level.PackName!,
    };

    /// <summary>A level kept by <see cref="Key"/>; all DLC for none.</summary>
    public static DlcLevel Parse(string? key) => key switch
    {
        null or "" or "all" => DlcLevel.All,
        "base" => DlcLevel.Base,
        _ => DlcLevel.Through(key),
    };

    // The updates' names, by their pack's folder; a pack without one here shows its folder.
    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["mpbeach"] = "Beach Bum",
        ["mpchristmas"] = "Holiday Gifts",
        ["mpvalentines"] = "Valentine's Day Massacre Special",
        ["mpbusiness"] = "The Business Update",
        ["mpbusiness2"] = "The High Life",
        ["mphipster"] = "I'm Not a Hipster",
        ["mpindependence"] = "Independence Day Special",
        ["mppilot"] = "San Andreas Flight School",
        ["mplts"] = "Last Team Standing",
        ["mpchristmas2"] = "Festive Surprise",
        ["mpheist"] = "Heists",
        ["mpluxe"] = "Ill-Gotten Gains Part 1",
        ["mpluxe2"] = "Ill-Gotten Gains Part 2",
        ["mpreplay"] = "Rockstar Editor",
        ["mplowrider"] = "Lowriders",
        ["mphalloween"] = "Halloween Surprise",
        ["mpapartment"] = "Executives and Other Criminals",
        ["mpxmas_604490"] = "Festive Surprise 2015",
        ["mpjanuary2016"] = "January 2016 Update",
        ["mpvalentines2"] = "Be My Valentine",
        ["mplowrider2"] = "Lowriders: Custom Classics",
        ["mpexecutive"] = "Further Adventures in Finance and Felony",
        ["mpstunt"] = "Cunning Stunts",
        ["mpbiker"] = "Bikers",
        ["mpimportexport"] = "Import/Export",
        ["mpspecialraces"] = "Special Vehicle Circuit",
        ["mpgunrunning"] = "Gunrunning",
        ["mpsmuggler"] = "Smuggler's Run",
        ["mpchristmas2017"] = "The Doomsday Heist",
        ["mpassault"] = "Super Sport Series",
        ["mpbattle"] = "After Hours",
        ["mpchristmas2018"] = "Arena War",
        ["mpvinewood"] = "The Diamond Casino & Resort",
        ["mpheist3"] = "The Diamond Casino Heist",
        ["mpsum"] = "Los Santos Summer Special",
        ["mpheist4"] = "The Cayo Perico Heist",
        ["mptuner"] = "Los Santos Tuners",
        ["mpsecurity"] = "The Contract",
        ["mpg9ec"] = "Expanded & Enhanced",
        ["mpsum2"] = "The Criminal Enterprises",
        ["mpchristmas3"] = "Los Santos Drug Wars",
        ["mp2023_01"] = "San Andreas Mercenaries",
        ["mp2023_02"] = "The Chop Shop",
        ["mp2024_01"] = "Bottom Dollar Bounties",
        ["mp2024_02"] = "Agents of Sabotage",
        ["mp2025_01"] = "Money Fronts",
    };
}
