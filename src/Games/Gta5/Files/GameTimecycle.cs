using System.Collections.Concurrent;
using System.Globalization;
using System.Numerics;
using System.Xml;
using CommonFury.Hashing;
using HikariHopper.Rendering;
using HikariHopper.Core;

namespace HikariHopper.Games.Gta5.Files;

/// <summary>
/// A timecycle box as one of GTA V's maps places it (a map's timeCycleModifiers): the modifier it applies, by its name's
/// hash, its corners in the world, its strength in percent, the range it fades out over around it, and the hours it's in
/// force (none where the start and end are the same).
/// </summary>
internal readonly record struct TimecycleBox(uint Name, Vector3 Min, Vector3 Max, float Percentage, float Range, int StartHour, int EndHour, uint Map = 0);

/// <summary>
/// GTA V's timecycle, as the game has it in its archives: clear weather's (w_extrasunny.xml: each of its regions, GLOBAL
/// first, each field at the timecycle's thirteen keyframes) and the modifiers areas and interior rooms apply over it
/// (timecycle_mods_1.xml to _4), the update's copies over the base game's. Read once per game folder, in the
/// background, a second or so.
/// </summary>
internal sealed class GameTimecycle
{
    private static readonly ConcurrentDictionary<string, Lazy<GameTimecycle?>> Shared = new(StringComparer.OrdinalIgnoreCase);

    private GameTimecycle(IReadOnlyList<(string Name, Dictionary<string, float[]> Fields)> regions, Dictionary<uint, TimecycleModifier> modifiers) =>
        (Regions, Modifiers) = (regions, modifiers);

    /// <summary>Clear weather's GLOBAL region: its fields, each at the keyframes.</summary>
    public IReadOnlyDictionary<string, float[]> Weather => Regions[0].Fields;

    /// <summary>
    /// Clear weather's regions in the order its file has them, GLOBAL first: the game takes them by their place (its
    /// region boxes blend the second, URBAN, over the first).
    /// </summary>
    public IReadOnlyList<(string Name, Dictionary<string, float[]> Fields)> Regions { get; }

    /// <summary>The modifiers, by their name's hash.</summary>
    public IReadOnlyDictionary<uint, TimecycleModifier> Modifiers { get; }

    // Where the files are: in the update, then in the base game.
    private static readonly (string Archive, string Folder)[] Places = [("update/update.rpf", "common/data/timecycle/"), ("common.rpf", "data/timecycle/")];

    /// <summary>The timecycle of the GTA V game <paramref name="game"/>, shared; null when its files can't be read.</summary>
    public static GameTimecycle? ForGame(LoadedGame game) =>
        Shared.GetOrAdd(Path.TrimEndingDirectorySeparator(Path.GetFullPath(game.Root)), _ => new Lazy<GameTimecycle?>(() => Read(game))).Value;

    /// <summary>A timecycle of this GLOBAL region (and these other regions) and these modifiers; for tests.</summary>
    internal static GameTimecycle From(Dictionary<string, float[]> weather, Dictionary<uint, TimecycleModifier> modifiers,
        params (string Name, Dictionary<string, float[]> Fields)[] regions) =>
        new([("GLOBAL", weather), .. regions], modifiers);

    /// <summary>A timecycle of a weather file's regions and these modifiers; for tests.</summary>
    internal static GameTimecycle From(string weather, Dictionary<uint, TimecycleModifier> modifiers) => new(TimecycleXml.ParseRegions(weather), modifiers);

    /// <summary>Forgets every shared instance; for tests.</summary>
    internal static void ForgetAll() => Shared.Clear();

    /// <summary>The regions of a weather's file (<c>w_rain.xml</c>), GLOBAL first; null when it can't be read.</summary>
    public static IReadOnlyList<(string Name, Dictionary<string, float[]> Fields)>? ReadWeather(LoadedGame game, string file)
    {
        try
        {
            return ReadText(game, file) is { } text ? TimecycleXml.ParseRegions(text) : null;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or XmlException or UnauthorizedAccessException
            or NotSupportedException or ArgumentException or EndOfStreamException)
        {
            return null;
        }
    }

    private static GameTimecycle? Read(LoadedGame game)
    {
        try
        {
            string? weather = ReadText(game, "w_extrasunny.xml");
            if (weather is null)
                return null;
            var modifiers = new Dictionary<uint, TimecycleModifier>();
            int order = 0;
            for (int i = 1; i <= 4; i++)
                if (ReadText(game, $"timecycle_mods_{i}.xml") is { } text)
                    foreach (var (name, flags, fields) in TimecycleXml.ParseModifiers(text))
                        modifiers[new Hash32(name.ToLowerInvariant()).Value] = new TimecycleModifier(order++, flags, fields) { Name = name };
            return new GameTimecycle(TimecycleXml.ParseRegions(weather), modifiers);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or XmlException or UnauthorizedAccessException
            or NotSupportedException or ArgumentException or EndOfStreamException)
        {
            return null;
        }
    }

    // A timecycle file: the update's, else the base game's; null when neither has it.
    private static string? ReadText(LoadedGame game, string name) =>
        GameFiles.ReadText(game, Places.Select(place => (place.Archive, place.Folder + name)));
}
