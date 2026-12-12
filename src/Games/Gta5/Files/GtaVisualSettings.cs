using HikariHopper.Core;

namespace HikariHopper.Games.Gta5.Files;

/// <summary>GTA V's visualsettings.dat, as the game has it in its archives: the update's copy over the base game's.</summary>
internal static class GtaVisualSettings
{
    // Where the file is: in the update, then in the base game.
    private static readonly (string Archive, string Path)[] Places = [("update/update.rpf", "common/data/visualsettings.dat"), ("common.rpf", "data/visualsettings.dat")];

    /// <summary>The settings of the GTA V game <paramref name="game"/>; null when its file can't be read.</summary>
    public static VisualSettings? Read(LoadedGame game)
    {
        try
        {
            return GameFiles.ReadText(game, Places) is { } text ? VisualSettings.Parse(text) : null;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException
            or ArgumentException or EndOfStreamException)
        {
            return null;
        }
    }
}
