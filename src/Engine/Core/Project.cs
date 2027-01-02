namespace HikariHopper.Core;

/// <summary>What a file of a project is to the game, in the order they're listed.</summary>
internal enum ProjectFileKind
{
    Map,
    /// <summary>What the maps' objects are: a YTYP.</summary>
    Archetypes,
    Drawable,
    DrawableDictionary,
    Fragment,
    Textures,
    Collision,
    Navmesh,
    /// <summary>What a pack of maps needs loaded with them: a YMF.</summary>
    Manifest,
    Other,
}

/// <summary>A file of a project; <paramref name="Outside"/> for one from outside its folder.</summary>
internal sealed record ProjectFile(string Path, ProjectFileKind Kind, bool Outside = false)
{
    /// <summary>Which content it has: another when it's written again. A map has none, as it's open to be changed here.</summary>
    public (long Size, DateTime Written) Stamp { get; init; }

    /// <summary>What's in it as it's being changed, while that isn't saved; null for what the file has.</summary>
    public byte[]? Edited { get; init; }

    /// <summary>Its name, without the extension.</summary>
    public string Name { get; } = System.IO.Path.GetFileNameWithoutExtension(LeafOf(Path)) is { Length: > 0 } name ? name : LeafOf(Path);

    /// <summary>Its extension, in lower case and without the dot.</summary>
    public string Extension { get; } = System.IO.Path.GetFileNameWithoutExtension(Path).Length > 0 ? System.IO.Path.GetExtension(Path).TrimStart('.').ToLowerInvariant() : "";

    /// <summary>A file's whole name, also of one at the top of an archive ("props.rpf::sign.ytd").</summary>
    internal static string LeafOf(string path) => System.IO.Path.GetFileName(path.LastIndexOf("::", StringComparison.Ordinal) is var at and >= 0 ? path[(at + 2)..] : path);
}

/// <summary>
/// A mod's folder, open to work on what's in it. It has no list of its own: its files are the folder's, read again
/// whenever something changes there (<see cref="Stale"/>, then <see cref="Refresh"/>), and those from elsewhere its own
/// file names (<see cref="Settings"/>).
/// </summary>
internal sealed class Project : IDisposable
{
    /// <summary>The most files a mod's folder is taken to have: a whole disk picked by mistake isn't one.</summary>
    internal const int MostFiles = 20_000;

    // How long the folder is left alone before it's read again: a tool that writes many files changes it many times.
    private const int Settle = 300;

    private readonly MapFormat format;
    // Its own file, when it was the one opened: a folder can have several.
    private readonly string? chosen;
    private readonly FileSystemWatcher? watcher;
    private readonly Timer settled;

    private Project(string folder, MapFormat format, string? chosen, Contents contents)
    {
        (Folder, this.format, this.chosen) = (folder, format, chosen);
        Take(contents);
        settled = new Timer(_ => Stale?.Invoke());
        try
        {
            watcher = new FileSystemWatcher(folder) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size };
            watcher.Created += OnChange;
            watcher.Changed += OnChange;
            watcher.Deleted += OnChange;
            watcher.Renamed += OnChange;
            watcher.Error += (_, _) => Wait();
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception error) when (error is IOException or ArgumentException or PlatformNotSupportedException)
        {
            // A share that can't be watched: the project still opens, and is read again when it's shown.
            Serilog.Log.Warning(error, "Couldn't watch the project's folder");
        }
    }

    /// <summary>Its folder, whole and without a separator at the end.</summary>
    public string Folder { get; }

    /// <summary>Its name: its own file's, or its folder's.</summary>
    public string Name => Settings.Name ?? FolderName;

    /// <summary>Its folder's name.</summary>
    public string FolderName => NameOf(Folder);

    /// <summary>What a mod's folder is called: a resource's "stream" with the resource's name, as every one has its own.</summary>
    public static string NameOf(string folder) => Path.GetFileName(folder) is not { Length: > 0 } name ? folder
        : name.Equals("stream", StringComparison.OrdinalIgnoreCase) && Path.GetFileName(Path.GetDirectoryName(folder)) is { Length: > 0 } resource ? $"{resource}/{name}" : name;

    /// <summary>What its own file says; nothing without one.</summary>
    public ProjectSettings Settings { get; private set; } = new();

    /// <summary>The edition of the game its models and textures are made for; null without any, or with some for each.</summary>
    public GameEditionInfo? FilesEdition { get; private set; }

    /// <summary>The edition of the game its new files are for: its files', or the one it says, or <paramref name="shown"/>, the one it's open in.</summary>
    public GameEditionInfo EditionIn(GameEditionInfo shown) => FilesEdition ?? ProjectSettings.EditionOf(Settings.Game) ?? shown;

    /// <summary>Its own file, there or as it would be made.</summary>
    public string SettingsFile { get; private set; } = "";

    /// <summary>Whether it has a file of its own.</summary>
    public bool HasSettings { get; private set; }

    /// <summary>Its files, by kind and then by name.</summary>
    public IReadOnlyList<ProjectFile> Files { get; private set; } = [];

    /// <summary>Why some of its maps couldn't be opened, by their paths.</summary>
    public Dictionary<string, string> Problems { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Files came, went or were written in the folder. Raised on a thread of the pool's.</summary>
    public event Action? Stale;

    /// <summary>Opens a folder, or the one a project's own file is in, read off this thread.</summary>
    /// <exception cref="IOException">It can't be read, or has too much in it.</exception>
    /// <exception cref="InvalidDataException">Its own file can't be read.</exception>
    public static async Task<Project> Open(string path, MapFormat format)
    {
        path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        string? chosen = IsOwnFile(path) ? path : null;
        string folder = chosen is null ? path : Path.GetDirectoryName(path)!;
        return new Project(folder, format, chosen, await Task.Run(() => Read(folder, format, chosen)));
    }

    /// <summary>Whether a path is a project's own file, and not its folder.</summary>
    public static bool IsOwnFile(string path) => path.EndsWith(ProjectSettings.Extension, StringComparison.OrdinalIgnoreCase) && !Directory.Exists(path);

    /// <summary>
    /// Reads the folder again; whether it's other than it was. One that's gone, or can't be read, has no files; with its
    /// own file damaged since, it stays as it was read.
    /// </summary>
    public async Task<bool> Refresh()
    {
        Contents now;
        try
        {
            now = await Task.Run(() => Read(Folder, format, chosen));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Serilog.Log.Warning(error, "Couldn't read the project's folder");
            now = new(new(), SettingsFile, false, [], null);
        }
        catch (InvalidDataException error)
        {
            Serilog.Log.Warning(error, "Couldn't read the project's own file");
            return false;
        }
        if (now.Files.SequenceEqual(Files) && now.Edition == FilesEdition && now.Settings.Same(Settings) && now.HasSettings == HasSettings)
            return false;
        Take(now);
        return true;
    }

    /// <summary>Keeps <paramref name="settings"/> in its own file, made if there's none, and has the files they name.</summary>
    /// <exception cref="IOException">It can't be written.</exception>
    /// <exception cref="UnauthorizedAccessException">It can't be written.</exception>
    public async Task Save(ProjectSettings settings)
    {
        string file = SettingsFile;
        await Task.Run(() => CommonFury.IO.AtomicFile.Write(file, settings.Write()));
        (Settings, HasSettings) = (settings, true);
        await Refresh();
    }

    /// <summary>Its settings to change: for the first time, for the game and the DLC level it's open in.</summary>
    public ProjectSettings SettingsIn(GameEditionInfo edition, WorldDlcLevel? level) =>
        HasSettings ? Settings : Settings with { Game = ProjectSettings.KeyOf(EditionIn(edition)), Level = level is null ? null : WorldLevel.Key(level) };

    /// <summary>A file's path as its settings keep it: from its folder, or whole on another drive.</summary>
    public string Relative(string file) => Path.GetRelativePath(Folder, file).Replace('\\', '/');

    /// <summary>What a file of its is called in the game: its own name, or the game's file it's in the place of.</summary>
    public string MapName(ProjectFile file) => (Settings.Replaces.GetValueOrDefault(Relative(file.Path)) ?? file.Name).ToLowerInvariant();

    // What was read of the folder.
    private sealed record Contents(ProjectSettings Settings, string SettingsFile, bool HasSettings, IReadOnlyList<ProjectFile> Files, GameEditionInfo? Edition);

    private void Take(Contents contents)
    {
        (Settings, SettingsFile, HasSettings, Files, FilesEdition) = contents;
        foreach (string gone in Problems.Where(pair => pair.Value is Missing or Elsewhere || Files.All(file => !string.Equals(file.Path, pair.Key, StringComparison.OrdinalIgnoreCase))).Select(pair => pair.Key).ToArray())
            Problems.Remove(gone);
        foreach (ProjectFile file in Files)
            if (file.Outside && IsElsewhere(file.Path))
                Problems[file.Path] = Elsewhere;
            else if (file.Outside && !File.Exists(file.Path))
                Problems[file.Path] = Missing;
    }

    private const string Missing = "it isn't there", Elsewhere = "it's on another computer than the project";

    /// <summary>
    /// Whether a file is on another computer than the folder is. It isn't looked for: a project from someone else doesn't
    /// have this computer sign in to theirs.
    /// </summary>
    public bool IsElsewhere(string path) => IsElsewhere(path, Folder);

    private static bool IsElsewhere(string path, string folder) => path.StartsWith(@"\\", StringComparison.Ordinal)
        && !string.Equals(Path.GetPathRoot(path), Path.GetPathRoot(folder), StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a file is one of its own: in the folder, however deep, or one from elsewhere.</summary>
    public bool Has(string? file) => IsInside(file) || IsOutside(file);

    /// <summary>Whether a file is one of those from elsewhere.</summary>
    public bool IsOutside(string? file) => file is not null && Files.Any(own => own.Outside && string.Equals(own.Path, file, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether a file is in the folder, however deep.</summary>
    public bool IsInside(string? file) => file is not null && file.StartsWith(Path.EndsInDirectorySeparator(Folder) ? Folder : Folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <summary>Where a new map goes: beside most of the others, or in the folder a FiveM resource has for them, or at its root.</summary>
    public string MapsFolder => MostOf(ProjectFileKind.Map) ?? (Path.Combine(Folder, "stream") is var stream && Directory.Exists(stream) ? stream : Folder);

    /// <summary>Where a new file of a kind goes: beside most of the others, or with the maps.</summary>
    public string FolderOf(ProjectFileKind kind) => MostOf(kind) ?? MapsFolder;

    private string? MostOf(ProjectFileKind kind) =>
        Files.Where(file => file.Kind == kind && !file.Outside).GroupBy(file => Path.GetDirectoryName(file.Path)!, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(group => group.Count()).ThenBy(group => group.Key.Length).FirstOrDefault()?.Key;

    public void Dispose()
    {
        watcher?.Dispose();
        settled.Dispose();
        Stale = null;
    }

    private void OnChange(object sender, FileSystemEventArgs e)
    {
        if (!IsTemporary(e.Name ?? ""))
            Wait();
    }

    private void Wait()
    {
        try
        {
            settled.Change(Settle, Timeout.Infinite);
        }
        catch (ObjectDisposedException)
        {
            // Closed as the folder changed.
        }
    }

    // What a save is written to first.
    private static bool IsTemporary(string name) => name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase);

    // How many files are asked which edition they're for: a mod is for one, and the folder is read again with each change.
    private const int MostAsked = 200;

    private static GameEditionInfo? EditionOf(IEnumerable<ProjectFile> files, MapFormat format)
    {
        GameEditionInfo? found = null;
        foreach (ProjectFile file in files.Where(file => !file.Outside && file.Kind is ProjectFileKind.Drawable or ProjectFileKind.DrawableDictionary or ProjectFileKind.Fragment or ProjectFileKind.Textures).Take(MostAsked))
        {
            GameEditionInfo? edition;
            try
            {
                edition = format.EditionOf(file.Path);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Being written, or not ours to read: the others say.
                continue;
            }
            if (edition is null)
                continue;
            if (found is not null && found != edition)
                return null;
            found = edition;
        }
        return found;
    }

    private static Contents Read(string folder, MapFormat format, string? chosen)
    {
        string name = Path.GetFileName(folder) is { Length: > 0 } own ? own : "project";
        // The one opened, or the one of the folder's name, of several.
        string? kept = File.Exists(chosen) ? chosen : Directory.EnumerateFiles(folder, "*" + ProjectSettings.Extension)
            .OrderByDescending(file => string.Equals(Path.GetFileNameWithoutExtension(file), name, StringComparison.OrdinalIgnoreCase)).ThenBy(file => file, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        ProjectSettings settings;
        try
        {
            settings = kept is null ? new() : ProjectSettings.Read(kept);
        }
        catch (InvalidDataException error)
        {
            throw new InvalidDataException($"{Path.GetFileName(kept)} can't be read: {error.Message}", error);
        }
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
        };
        var files = new List<ProjectFile>();
        // Folders of tools (.git, .vs) aren't the mod's.
        var found = new System.IO.Enumeration.FileSystemEnumerable<ProjectFile>(folder, (ref System.IO.Enumeration.FileSystemEntry entry) => Of(entry.ToFullPath(), (entry.Length, entry.LastWriteTimeUtc.UtcDateTime)), options)
        {
            ShouldIncludePredicate = (ref System.IO.Enumeration.FileSystemEntry entry) => !entry.IsDirectory && !entry.FileName.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
                && !entry.FileName.EndsWith(ProjectSettings.Extension, StringComparison.OrdinalIgnoreCase),
            ShouldRecursePredicate = (ref System.IO.Enumeration.FileSystemEntry entry) => !entry.FileName.StartsWith(".") && !entry.FileName.Equals("node_modules", StringComparison.OrdinalIgnoreCase),
        };
        foreach (ProjectFile file in found)
        {
            if (files.Count == MostFiles)
                throw new IOException($"it has more than {MostFiles:N0} files");
            files.Add(file);
        }
        HashSet<string> there = new(files.Select(file => file.Path), StringComparer.OrdinalIgnoreCase);
        foreach (string outside in settings.Outside)
            if (Full(outside) is { } path && there.Add(path))
                files.Add(Of(path, StampOf(path)) with { Outside = true });
        files.Sort((a, b) => a.Kind != b.Kind ? a.Kind.CompareTo(b.Kind)
            : StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name) is var name and not 0 ? name : StringComparer.OrdinalIgnoreCase.Compare(a.Path, b.Path));
        GameEditionInfo? edition = EditionOf(files, format);
        // What its files are for counts over what it says: it was said by where the folder was opened first.
        if (edition is not null && settings.Game is not null && ProjectSettings.IsFor(settings.Game, edition))
            settings = settings with { Game = ProjectSettings.KeyOf(edition) };
        return new Contents(settings, kept ?? Path.Combine(folder, name + ProjectSettings.Extension), kept is not null, files, edition);

        ProjectFile Of(string path, (long, DateTime) stamp)
        {
            ProjectFileKind kind = format.KindOf(Path.GetExtension(path).ToLowerInvariant());
            return new ProjectFile(path, kind) { Stamp = kind == ProjectFileKind.Map ? default : stamp };
        }

        (long, DateTime) StampOf(string path) => !IsElsewhere(path, folder) && new FileInfo(path) is { Exists: true } file ? (file.Length, file.LastWriteTimeUtc) : default;

        string? Full(string path)
        {
            try
            {
                return Path.GetFullPath(path, folder);
            }
            catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return null;
            }
        }
    }
}
