using System.Runtime.Versioning;
using HikariHopper.Core;
using HikariHopper.Games.Gta5;
using HikariHopper.Games.Rdr2;

namespace HikariHopper;

/// <summary>
/// The games HikariHopper supports, each by its module: the one place that names them all, which registers them with the
/// shared code (GameCatalog) as the app starts. Another game is one more module here.
/// </summary>
[SupportedOSPlatform("windows")]
internal static partial class GameModules
{
    /// <summary>Registers every game's module, in the order the start page lists them; once, however often it's called.</summary>
    public static void Register()
    {
        lock (Gate)
        {
            if (registered)
                return;
            List<GameModule> games = [new Gta5Game(), new Rdr2Game(), new Games.WatchDogs.WatchDogsGame(), new Games.Witness.WitnessGame()];
            AddPrivateGames(games);
            GameCatalog.Register([.. games]);
            registered = true;
        }
    }

    /// <summary>Adds the games kept in a repository of their own, when the build includes one (PrivateGames.props).</summary>
    static partial void AddPrivateGames(List<GameModule> games);

    private static readonly Lock Gate = new();
    private static bool registered;
}
