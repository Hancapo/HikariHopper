using CommonFury.Dlc;
using FiveFury.Assets;

namespace HikariHopper.Core;

/// <summary>A DLC level a world can be shown at, as its menu names it.</summary>
/// <param name="Level">The base game, all DLC, or every update released up to a pack (through its folder).</param>
/// <param name="Name">The update's name, or its pack's folder when it has none here.</param>
/// <param name="Folder">The pack's folder, shown beside the name; "" for the base game and all DLC.</param>
internal sealed record WorldLevel(DlcLevel Level, string Name, string Folder);

/// <summary>
/// The DLC levels GTA V's world can be shown at: the base game, then each update in the order they came out, each with
/// every update before it, up to the latest, which is all DLC. The updates came out in the order the game loads their
/// packs, except the story mode upgrade (spupgrade), which came out after Last Team Standing and loads after every
/// other pack. The patch packs (patchdayNng, patch20xx_xx) load before every content pack whatever the level, so they
/// aren't levels of their own and every level has them; a pack's Enhanced companion (its folder with _g9ec), which
/// loads right after it, goes with it.
/// </summary>
internal static class GtaDlcLevels
{
    public static WorldLevel Base { get; } = new(DlcLevel.Base, "Base game", "");

    /// <summary>A mounted game's packs in its load order: each one's folder, and whether it's a content pack.</summary>
    public static IReadOnlyList<(string Folder, bool Content)> LoadOrder(GameInstallation game) =>
        [.. game.DlcLoadOrder.Select(pack => (pack.ListPath.TrimEnd('/').Split('/')[^1], IsContent(pack.Setup.EffectivePackType)))];

    /// <summary>
    /// The levels of a load order, oldest first: the base game, then each update. The latest mounts what all DLC does:
    /// it is all DLC, so the world goes on to an update the game adds later.
    /// </summary>
    public static IReadOnlyList<WorldLevel> From(IEnumerable<(string Folder, bool Content)> loadOrder)
    {
        List<string[]> updates = Released(loadOrder);
        var levels = new List<WorldLevel> { Base };
        for (int i = 0; i < updates.Count; i++)
            levels.Add(new WorldLevel(i == updates.Count - 1 ? DlcLevel.All : DlcLevel.Through(updates[i][^1]),
                Names.GetValueOrDefault(updates[i][0], updates[i][0]), updates[i][0]));
        return levels;
    }

    /// <summary>
    /// The packs a level that goes up to <paramref name="through"/> mounts, from the game's load order: every patch pack,
    /// and the content packs of the updates released up to that one; null when it names no update of the game.
    /// </summary>
    public static IReadOnlyList<string>? Packs(string through, IReadOnlyList<(string Folder, bool Content)> loadOrder)
    {
        List<string[]> updates = Released(loadOrder);
        int last = updates.FindIndex(update => update.Contains(through, StringComparer.OrdinalIgnoreCase));
        if (last < 0)
            return null;
        var later = new HashSet<string>(updates.Skip(last + 1).SelectMany(update => update), StringComparer.OrdinalIgnoreCase);
        return [.. loadOrder.Select(pack => pack.Folder).Where(folder => !later.Contains(folder))];
    }

    // The updates in the order they came out, each as its content packs' folders (a pack, then its Enhanced companion).
    private static List<string[]> Released(IEnumerable<(string Folder, bool Content)> loadOrder)
    {
        var updates = new List<List<string>>();
        foreach ((string folder, bool content) in loadOrder)
        {
            if (!content)
                continue;
            if (updates.Count > 0 && folder.EndsWith("_g9ec", StringComparison.OrdinalIgnoreCase)
                && string.Equals(folder[..^"_g9ec".Length], updates[^1][0], StringComparison.OrdinalIgnoreCase))
                updates[^1].Add(folder);
            else
                updates.Add([folder]);
        }
        foreach ((string late, string after) in ReleasedAfter)
        {
            int at = updates.FindIndex(update => string.Equals(update[0], late, StringComparison.OrdinalIgnoreCase));
            if (at < 0)
                continue;
            List<string> moved = updates[at];
            updates.RemoveAt(at);
            int before = updates.FindIndex(update => string.Equals(update[0], after, StringComparison.OrdinalIgnoreCase));
            // Where it loads, in a game without the update it came out after.
            updates.Insert(before < 0 ? at : before + 1, moved);
        }
        return [.. updates.Select(update => update.ToArray())];
    }

    // The updates the game loads out of the order they came out in, by their pack's folder: the one each came out after.
    private static readonly (string Late, string After)[] ReleasedAfter = [("spupgrade", "mplts")];

    private static bool IsContent(DlcPackType type) => type.Value is "EXTRACONTENT_COMPAT_PACK" or "EXTRACONTENT_PAID_PACK";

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
        // No update came out under this name: a small pack between Gunrunning and Smuggler's Run, named for its folder.
        ["mpairraces"] = "Air Races",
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
        ["mp2025_02"] = "A Safehouse in the Hills",
        ["mp2026_01"] = "The Kortz Center Heist",
        ["spupgrade"] = "Story Mode Upgrade",
    };
}
