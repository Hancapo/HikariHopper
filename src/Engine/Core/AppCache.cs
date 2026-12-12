namespace HikariHopper.Core;

/// <summary>Where the app keeps what it makes from the games to read faster next time, for every game.</summary>
internal static class AppCache
{
    /// <summary>The folder: each game's texture tables and world indexes, and FiveFury's archive index; tests point it elsewhere.</summary>
    public static string Folder { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HikariHopper", "Textures");
}
