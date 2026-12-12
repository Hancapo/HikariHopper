using System.Runtime.Versioning;
using HikariHopper.Core;
using HikariHopper.Games.Gta5;
using HikariHopper.Games.Rdr2;

namespace HikariHopper.Games;

/// <summary>
/// The games HikariHopper supports, each by its module: the one place that names them all. Another game is one more
/// module here.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class GameModules
{
    /// <summary>Every game's module, in the order the start page lists them.</summary>
    public static IReadOnlyList<GameModule> All { get; } = [new Gta5.Gta5Game(), new Rdr2.Rdr2Game()];
}
