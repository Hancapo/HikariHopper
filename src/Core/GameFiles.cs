using System.Text;

namespace HikariHopper.Core;

/// <summary>Files of a game, read from its folder and its archives: GTA V's timecycle, its water, a model's textures.</summary>
internal static class GameFiles
{
    /// <summary>A file of the game by its path from the game folder, RPFs included, read with a reader of its own.</summary>
    public static byte[] Read(LoadedGame game, string path)
    {
        string[] parts = path.Split('/');
        int first = Array.FindIndex(parts, part => part.EndsWith(".rpf", StringComparison.OrdinalIgnoreCase));
        if (first < 0 || first == parts.Length - 1)
            return File.ReadAllBytes(Path.Combine([game.Root, .. parts]));
        var reader = new RpfProvider();
        try
        {
            reader.ApplyLoadedGame(game);
            reader.OpenArchive(Path.Combine([game.Root, .. parts[..(first + 1)]]));
            EntryRecord record = reader.ArchiveEntryFromRoot(string.Join('/', parts[(first + 1)..]))
                ?? throw new FileNotFoundException($"{parts[^1]} is no longer in {parts[first]}");
            return reader.ReadEntryBytes(record);
        }
        finally
        {
            reader.Close();
        }
    }

    /// <summary>
    /// A text file from the first of <paramref name="places"/> that has it (an archive in the game folder and the file's
    /// path in it): the update's, say, before the base game's; null when none has it.
    /// </summary>
    public static string? ReadText(LoadedGame game, IEnumerable<(string Archive, string Path)> places)
    {
        foreach (var (archive, path) in places)
        {
            if (!File.Exists(Path.Combine(game.Root, archive)))
                continue;
            var reader = new RpfProvider();
            try
            {
                reader.ApplyLoadedGame(game);
                reader.OpenArchive(Path.Combine(game.Root, archive));
                if (reader.ArchiveEntryFromRoot(path) is { } entry)
                    return Encoding.UTF8.GetString(reader.ReadEntryBytes(entry));
            }
            finally
            {
                reader.Close();
            }
        }
        return null;
    }
}
