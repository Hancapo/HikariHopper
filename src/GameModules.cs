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
internal static class GameModules
{
    /// <summary>Registers every game's module, in the order the start page lists them; once, however often it's called.</summary>
    public static void Register()
    {
        lock (Gate)
        {
            if (registered)
                return;
            GameCatalog.Register([new Gta5Game(), new Rdr2Game(), new Games.WatchDogs.WatchDogsGame(), new Games.Witness.WitnessGame()]);
            registered = true;
        }
    }

    private static readonly Lock Gate = new();
    private static bool registered;
}
