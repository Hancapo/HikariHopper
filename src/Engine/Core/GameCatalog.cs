using System.Numerics;
using System.Runtime.Versioning;

namespace HikariHopper.Core;

/// <summary>
/// One edition of a supported game: its id, unique across games and keyed like the settings
/// (<see cref="GameSettings"/>); its name within the game ("Legacy"); the executable that marks an installation of it;
/// where its installation's folder is kept; and the colour its game's mark is drawn in for it (#RRGGBB).
/// </summary>
public sealed record GameEditionInfo(string Id, string Title, string Executable, string SettingsKey, string MarkColour)
{
    /// <summary>The game it belongs to; set by its <see cref="GameModule"/>.</summary>
    public SupportedGame Game { get; internal set; } = null!;

    /// <summary>
    /// Its short name with the game's, as the status bar and tabs show it: "GTA V Legacy"; the game's alone for a game
    /// with one edition, whose edition has no name ("RDR2").
    /// </summary>
    public string ShortName => Title.Length > 0 ? $"{Game.ShortTitle} {Title}" : Game.ShortTitle;

    /// <summary>Its full name, as the loading screen says it: "Grand Theft Auto V Legacy", "Red Dead Redemption 2".</summary>
    public string FullName => Title.Length > 0 ? $"{Game.Title} {Title}" : Game.Title;

    /// <summary>The folder picker's title for its installation.</summary>
    public string BrowseTitle => $"Select {ShortName} Installation";
}

/// <summary>A game HikariHopper can open, with its editions in the order the launcher lists them.</summary>
public sealed record SupportedGame(string Id, string Title, string ShortTitle, IReadOnlyList<GameEditionInfo> Editions)
{
    /// <summary>
    /// Where its world's camera starts the first time it's shown, for a game whose world HikariHopper shows (its tab's
    /// World side); null for one it doesn't yet.
    /// </summary>
    public WorldLandmark? Landmark { get; init; }

    /// <summary>Whether HikariHopper shows its world.</summary>
    public bool HasWorld => Landmark is not null;

    /// <summary>The module that knows it; set by the module.</summary>
    public GameModule Module { get; internal set; } = null!;
}

/// <summary>A place in a game's world the camera starts at: its name, the camera's eye there, and where it looks.</summary>
/// <param name="Yaw">The camera's azimuth, in radians: -π/2 looks north (+Y).</param>
/// <param name="Pitch">Its elevation, in radians: above zero looks down.</param>
public sealed record WorldLandmark(string Name, Vector3 Eye, float Yaw, float Pitch);

/// <summary>One installation the start page offers to open.</summary>
/// <param name="Game">The game it belongs to.</param>
/// <param name="Edition">Its edition id, or "" for a game that has no installation set up.</param>
/// <param name="Title">The edition's name, or the folder name of a recent installation.</param>
/// <param name="Path">The installation folder, "" when not set up.</param>
public sealed record LauncherEntry(SupportedGame Game, string Edition, string Title, string Path)
{
    public bool SetUp => Path.Length > 0;
}

/// <summary>
/// The games HikariHopper can open, each from its module, as the app registers them at startup (src/GameModules.cs). The start page lists them as
/// groups, so another game is one more module, not a new layout.
/// </summary>
[SupportedOSPlatform("windows")]
public static class GameCatalog
{
    internal static string[] ArchiveExtensions { get; private set; } = [];

    /// <summary>The archives known by their whole name (<see cref="ArchiveFormat.FileName"/>).</summary>
    internal static string[] ArchiveFileNames { get; private set; } = [];
    private static IReadOnlyList<GameModule>? modules;
    private static IReadOnlyList<SupportedGame> games = [];
    private static IReadOnlyList<GameEditionInfo> editions = [];

    /// <summary>
    /// The games' modules, in the order the start page lists them: the app (src/GameModules.cs) registers every game it's
    /// built with before anything reads them, as this project knows none of them.
    /// </summary>
    public static void Register(IReadOnlyList<GameModule> all)
    {
        var formats = all.Select(module => module.Archives).GroupBy(format => format.Extension, StringComparer.OrdinalIgnoreCase);
        foreach (var group in formats)
            if (group.Count() > 1 && (group.Any(format => format.Magic is null)
                || group.Select(format => format.Magic).Distinct().Count() != group.Count()))
                throw new ArgumentException($"Ambiguous archive formats for {group.Key}", nameof(all));
        ArchiveExtensions = [.. formats.Select(group => group.Key)];
        ArchiveFileNames = [.. all.Select(module => module.Archives.FileName).OfType<string>()];
        modules = [.. all];
        games = [.. modules.Select(module => module.Game)];
        editions = [.. games.SelectMany(game => game.Editions)];
    }

    /// <summary>Every game's module, in the order the start page lists them.</summary>
    public static IReadOnlyList<GameModule> Modules =>
        modules ?? throw new InvalidOperationException("No games are registered: the app registers them at startup (GameCatalog.Register).");

    /// <summary>The games' modules registered so far, in the order the start page lists them; none before the app registers them.</summary>
    internal static IReadOnlyList<GameModule> Registered => modules ?? [];

    /// <summary>Every game, in the order the start page lists them; each its editions in the order an installation is recognised.</summary>
    public static IReadOnlyList<SupportedGame> Games => modules is null ? Modules.Select(module => module.Game).ToList() : games;

    /// <summary>Every edition of every game, in the order an installation is recognised.</summary>
    public static IReadOnlyList<GameEditionInfo> Editions => modules is null ? Games.SelectMany(game => game.Editions).ToList() : editions;

    /// <summary>The edition with id <paramref name="id"/>, or null.</summary>
    public static GameEditionInfo? Edition(string? id) => Editions.FirstOrDefault(edition => edition.Id == id);

    /// <summary>The game with id <paramref name="id"/>, or null.</summary>
    public static SupportedGame? Game(string? id) => Games.FirstOrDefault(game => game.Id == id);

    /// <summary>
    /// The start page's groups: per game, each edition whose configured path is valid, then the
    /// recent installations that aren't one of those. A game with neither gets one entry that is not
    /// set up, which points at Settings.
    /// </summary>
    public static IReadOnlyList<(SupportedGame Game, IReadOnlyList<LauncherEntry> Entries)> Launcher(
        Func<string, string> configuredPath, IEnumerable<string> recentPaths)
    {
        var groups = new List<(SupportedGame, IReadOnlyList<LauncherEntry>)>();
        string[] recents = [.. recentPaths];
        foreach (SupportedGame game in Games)
        {
            var entries = new List<LauncherEntry>();
            var shown = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (GameEditionInfo edition in game.Editions)
            {
                string path = configuredPath(edition.Id);
                if (GameSettings.IsGameRoot(path, edition.Id) && shown.Add(Normalize(path)))
                    entries.Add(new LauncherEntry(game, edition.Id, RowTitle(edition), path));
            }
            foreach (string path in recents)
            {
                string edition = GameSettings.GameEditionForPath(path);
                if (game.Editions.FirstOrDefault(candidate => candidate.Id == edition) is not { } info || !shown.Add(Normalize(path)))
                    continue;
                // Named for its edition, as a configured one is; by its folder only when that name is already taken.
                string own = RowTitle(info);
                string title = entries.Any(entry => entry.Title == own) ? System.IO.Path.GetFileName(Normalize(path)) : own;
                entries.Add(new LauncherEntry(game, edition, title, path));
            }
            if (entries.Count == 0)
                entries.Add(new LauncherEntry(game, "", "Not set up", ""));
            groups.Add((game, entries));
        }
        return groups;
    }

    private static string Normalize(string path) => System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(path));

    // A row's name: its edition's, or, for a game with one edition, Standard.
    private static string RowTitle(GameEditionInfo edition) => edition.Title.Length > 0 ? edition.Title : StandardTitle;

    // The start page's name for the one edition of a game with only one.
    private const string StandardTitle = "Standard";
}
