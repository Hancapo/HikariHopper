using HikariHopper.Core;
using HikariHopper.Infrastructure;

namespace HikariHopper.ViewModels;

/// <summary>
/// Saves the user's maps, each to the file it has, or one of its name in a folder they pick, kept for the next time: never into the
/// game's own archives, and never over a file that isn't the map's.
/// </summary>
internal static class MapSaving
{
    // One at a time: a second press while the folder is asked for, or a file written, does nothing.
    private static bool saving;

    /// <summary>
    /// Saves <paramref name="maps"/>, asking for the folder when there's none yet, or with <paramref name="elsewhere"/>
    /// for another. True once they all are; false when one couldn't be, which <see cref="MapEdits.Note"/> then says, or
    /// no folder was picked.
    /// </summary>
    public static async Task<bool> Save(MapEdits edits, IReadOnlyList<EditedMap> maps, bool elsewhere = false)
    {
        if (saving || edits.Edition.Game.Module.MapFormat(edits.Edition) is not { } format)
            return false;
        if (maps.Count == 0)
            return true;
        string extension = format.Extension;
        saving = true;
        try
        {
            // One that has a file already goes back to it.
            static string? Own(EditedMap map) => Path.GetDirectoryName(map.File) is { Length: > 0 } own && Directory.Exists(own) ? own : null;
            string folder = WorldToolSettings.MapsFolder(edits.Edition.Id);
            if (elsewhere || !Directory.Exists(folder) && maps.Any(map => Own(map) is null))
            {
                if (await AppServices.Dialogs.PickFolderAsync("Save maps to", Directory.Exists(folder) ? folder : null) is not { Length: > 0 } picked)
                    return false;
                folder = picked;
                WorldToolSettings.SetMapsFolder(edits.Edition.Id, folder);
            }
            string last = folder;
            foreach (EditedMap map in maps)
            {
                string into = elsewhere ? folder : Own(map) ?? folder;
                last = into;
                string file = Path.Combine(into, map.Name + extension);
                if (File.Exists(file) && !string.Equals(file, map.File, StringComparison.OrdinalIgnoreCase))
                {
                    edits.Say($"{map.Name}{extension} is already in {FolderName(into)}: {(map.Data is null ? "rename the map" : "open that one instead")}, or save it in another folder", failed: true);
                    return false;
                }
                string temporary = file + ".tmp";
                try
                {
                    // Made here, as the map can change while it's written.
                    byte[] made = format.Write(map);
                    long revision = edits.Revision;
                    await Task.Run(() =>
                    {
                        File.WriteAllBytes(temporary, made);
                        File.Move(temporary, file, overwrite: true);
                    });
                    edits.Saved(map, file, changedSince: edits.Revision != revision);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException
                    or InvalidOperationException or NotSupportedException)
                {
                    Serilog.Log.Error(error, "Couldn't save the map {Map}", map.Name);
                    edits.Say($"Couldn't save {map.Name}: {error.Message}", failed: true);
                    return false;
                }
            }
            edits.Say(maps.Count == 1 ? $"Saved {maps[0].Name} to {FolderName(last)}" : $"Saved {maps.Count} maps to {FolderName(last)}", failed: false);
            return true;
        }
        finally
        {
            saving = false;
        }
    }

    private static string FolderName(string folder) => Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)) is { Length: > 0 } name ? name : folder;
}
