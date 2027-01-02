using HikariHopper.Core;
using HikariHopper.Infrastructure;

namespace HikariHopper.ViewModels;

/// <summary>
/// Saves the user's maps, each to a file of its own that they picked: never into the game's archives, and only over a
/// file they were told of.
/// </summary>
internal static class MapSaving
{
    // One at a time: a second press while the place is asked for, or a file written, does nothing.
    private static bool saving;

    /// <summary>
    /// The file saving a map goes to without asking: its own, or one in the project open, when that takes no other's
    /// place; null for none.
    /// </summary>
    public static string? PlaceOf(MapEdits edits, EditedMap map)
    {
        if (FolderOf(map) is not null)
            return map.File;
        return FolderFor(edits, map) is { } folder && FileIn(edits, map, folder) is var file && !File.Exists(file) ? file : null;
    }

    /// <summary>The folder a map goes to unless another is picked: its file's, or the project's for maps; null for neither.</summary>
    public static string? FolderFor(MapEdits edits, EditedMap map) =>
        FolderOf(map) ?? (edits.Project?.MapsFolder is { } folder && Directory.Exists(folder) ? folder : null);

    /// <summary>The folder of a map's file; null for one with none, or whose folder is gone.</summary>
    public static string? FolderOf(EditedMap map) => Path.GetDirectoryName(map.File) is { Length: > 0 } own && Directory.Exists(own) ? own : null;

    /// <summary>The file a map is in <paramref name="folder"/>: called as the one it has is, or as the map.</summary>
    public static string FileIn(MapEdits edits, EditedMap map, string folder) =>
        Path.Combine(folder, Path.GetFileName(map.File) is { Length: > 0 } own ? own : map.Name + ExtensionOf(edits));

    // How a map saved there is written: for the edition the project is for, which the one it's open in needn't be.
    private static MapFormat FormatOf(MapEdits edits, string file)
    {
        GameEditionInfo edition = edits.Project is { } project && project.Has(file) ? project.EditionIn(edits.Edition) : edits.Edition;
        return edition.Game.Module.MapFormat(edition)!;
    }

    private static string ExtensionOf(MapEdits edits) => edits.Edition.Game.Module.MapFormat(edits.Edition)?.Extension ?? "";

    /// <summary>
    /// Saves a map to its file, or asks where for one without. True once it is; false when it couldn't be, which
    /// <see cref="MapEdits.Note"/> then says, or nowhere was picked.
    /// </summary>
    public static Task<bool> Save(MapEdits edits, EditedMap map) => PlaceOf(edits, map) is { } file ? Save(edits, [(map, file)]) : SaveAs(edits, map);

    /// <summary>
    /// Asks where to save a map, and what to call it, and saves it there. One the user made takes the name of its file;
    /// one opened keeps the name the game knows it by.
    /// </summary>
    public static async Task<bool> SaveAs(MapEdits edits, EditedMap map)
    {
        string extension = ExtensionOf(edits);
        if (saving || extension.Length == 0)
            return false;
        string? start = FolderFor(edits, map) ?? WorldToolSettings.MapsFolders(edits.Edition.Id).FirstOrDefault();
        saving = true;
        string file;
        try
        {
            if (await AppServices.Dialogs.PickSaveFileAsync($"Save {map.Name}", Path.GetFileName(FileIn(edits, map, "")), [new FileFilter("Map", [$"*{extension}"])], start) is not { Length: > 0 } picked)
                return false;
            file = SaveNames.WithExtension(picked, extension);
            if (SaveNames.ReplacesUnpicked(picked, file))
            {
                edits.Say($"{Path.GetFileName(file)} is already there: pick it to replace it", failed: true);
                return false;
            }
        }
        finally
        {
            saving = false;
        }
        string name = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
        if (map.Data is null && name != map.Name)
        {
            if (edits.NameProblem(map, name) is { } problem)
            {
                edits.Say($"Couldn’t save it as {name}: {char.ToLowerInvariant(problem[0])}{problem[1..]}", failed: true);
                return false;
            }
            edits.Rename(map, name);
        }
        return await Save(edits, [(map, file)]);
    }

    /// <summary>
    /// Saves the files of the project changed in tabs of their own, each as its tab does: the game's as a copy in the
    /// project. True once they all are; of the first that isn't, the note says why.
    /// </summary>
    public static async Task<bool> SaveFiles(MapEdits edits)
    {
        if (savingFiles || edits.Project is not { } project)
            return false;
        savingFiles = true;
        try
        {
            UnsavedProjectFile[] files = [.. edits.Files];
            foreach (UnsavedProjectFile file in files)
            {
                string name = ProjectFile.LeafOf(file.File.Path);
                string? problem = file.FromGame ? edits.CopyFor(file.File.Path)?.Problem : null;
                if (problem is null && await file.Save())
                    continue;
                edits.Say($"Couldn’t save {name}{(problem is null ? "" : $": {problem}")}", failed: true);
                if (problem is null)
                    file.Show();
                return false;
            }
            edits.Say($"Saved {(files.Length == 1 ? ProjectFile.LeafOf(files[0].File.Path) : $"{files.Length} files")} to {project.Name}", failed: false);
            return true;
        }
        finally
        {
            savingFiles = false;
        }
    }

    private static bool savingFiles;

    /// <summary>Saves maps to these files, over what's there.</summary>
    public static async Task<bool> Save(MapEdits edits, IReadOnlyList<(EditedMap Map, string File)> maps)
    {
        if (saving || ExtensionOf(edits).Length == 0)
            return false;
        if (maps.Count == 0)
            return true;
        foreach (var (map, file) in maps)
        {
            // Two maps in one file: the second would take the first's place.
            if (edits.Maps.FirstOrDefault(other => other != map && Same(maps.FirstOrDefault(each => each.Map == other).File ?? other.File, file)) is not { } taken)
                continue;
            edits.Say($"Couldn’t save {map.Name}: {Path.GetFileName(file)} is where {taken.Name} is saved", failed: true);
            return false;
        }
        saving = true;
        try
        {
            foreach (var (map, file) in maps)
            {
                string temporary = file + ".tmp";
                try
                {
                    // Made here, as the map can change while it's written.
                    byte[] made = FormatOf(edits, file).Write(map);
                    long revision = edits.Revision;
                    await Task.Run(() =>
                    {
                        File.WriteAllBytes(temporary, made);
                        File.Move(temporary, file, overwrite: true);
                    });
                    edits.Saved(map, file, changedSince: edits.Revision != revision);
                    WorldToolSettings.AddMapsFolder(edits.Edition.Id, Path.GetDirectoryName(file)!);
                    await KeepReplaced(edits, map, file);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException
                    or InvalidOperationException or NotSupportedException)
                {
                    Serilog.Log.Error(error, "Couldn't save the map {Map}", map.Name);
                    edits.Say($"Couldn't save {map.Name}: {error.Message}", failed: true);
                    return false;
                }
            }
            string[] folders = [.. maps.Select(each => Path.GetDirectoryName(each.File)!).Distinct(StringComparer.OrdinalIgnoreCase)];
            string saved = $"Saved {(maps.Count == 1 ? maps[0].Map.Name : $"{maps.Count} maps")} to {(folders.Length == 1 ? Shorten(folders[0], 40) : $"{folders.Length} folders")}";
            // What an object was deleted from and the map of its low-detail model only work together.
            EditedMap? left = maps.Select(each => edits.GoesWith(each.Map)).FirstOrDefault(other => other is not null);
            edits.Say(left is null ? saved : $"{saved}. Save {left.Name} too: they go together", failed: false);
            return true;
        }
        finally
        {
            saving = false;
        }
    }

    // One of the game's saved in the project under another name is still the game's: its project says which, or it would
    // open again beside it.
    private static async Task KeepReplaced(MapEdits edits, EditedMap map, string file)
    {
        if (map.Game is null || edits.Project is not { } project || !project.IsInside(file) || Same(Path.GetFileNameWithoutExtension(file), map.Name))
            return;
        ProjectSettings settings = project.SettingsIn(edits.Edition, level: null);
        string path = project.Relative(file);
        if (Same(settings.Replaces.GetValueOrDefault(path), map.Name))
            return;
        await project.Save(settings with { Replaces = new Dictionary<string, string>(settings.Replaces, StringComparer.OrdinalIgnoreCase) { [path] = map.Name } });
    }

    private static bool Same(string? file, string other) => string.Equals(file, other, StringComparison.OrdinalIgnoreCase);

    /// <summary>A folder's path in <paramref name="most"/> letters, its start and end kept.</summary>
    internal static string Shorten(string folder, int most)
    {
        folder = Path.TrimEndingDirectorySeparator(folder);
        if (folder.Length <= most)
            return folder;
        string root = Path.GetPathRoot(folder) ?? "", end = Path.GetFileName(folder);
        for (string? up = Path.GetDirectoryName(folder); up is not null && Path.GetFileName(up) is { Length: > 0 } name; up = Path.GetDirectoryName(up))
        {
            if (root.Length + 2 + name.Length + 1 + end.Length > most)
                break;
            end = Path.Combine(name, end);
        }
        return $"{root}…{Path.DirectorySeparatorChar}{end}";
    }
}
