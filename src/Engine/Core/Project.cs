namespace HikariHopper.Core;

/// <summary>What a file of a project is to the game, in the order they're listed.</summary>
internal enum ProjectFileKind
{
    Map,
    /// <summary>What the maps' objects are: a YTYP.</summary>
    ObjectTypes,
    Model,
    Textures,
    Collision,
    Navmesh,
    Other,
}

/// <summary>A file of a project.</summary>
internal sealed record ProjectFile(string Path, ProjectFileKind Kind)
{
    /// <summary>Its name, without the extension.</summary>
    public string Name { get; } = System.IO.Path.GetFileNameWithoutExtension(Path) is { Length: > 0 } name ? name : System.IO.Path.GetFileName(Path);

    /// <summary>Its extension, in lower case and without the dot.</summary>
    public string Extension { get; } = System.IO.Path.GetFileNameWithoutExtension(Path).Length > 0 ? System.IO.Path.GetExtension(Path).TrimStart('.').ToLowerInvariant() : "";
}

/// <summary>
/// A mod's folder, open to work on what's in it. It has no list of its own: its files are the folder's, read again
/// whenever something changes there (<see cref="Stale"/>, then <see cref="Refresh"/>).
/// </summary>
internal sealed class Project : IDisposable
{
    /// <summary>The most files a mod's folder is taken to have: a whole disk picked by mistake isn't one.</summary>
    internal const int MostFiles = 20_000;

    // How long the folder is left alone before it's read again: a tool that writes many files changes it many times.
    private const int Settle = 300;

    private readonly MapFormat format;
    private readonly FileSystemWatcher? watcher;
    private readonly Timer settled;

    private Project(string folder, MapFormat format, IReadOnlyList<ProjectFile> files)
    {
        (Folder, this.format, Files) = (folder, format, files);
        settled = new Timer(_ => Stale?.Invoke());
        try
        {
            watcher = new FileSystemWatcher(folder) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName };
            watcher.Created += OnChange;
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

    /// <summary>Its name: its folder's.</summary>
    public string Name => Path.GetFileName(Folder) is { Length: > 0 } name ? name : Folder;

    /// <summary>Its files, by kind and then by name.</summary>
    public IReadOnlyList<ProjectFile> Files { get; private set; }

    /// <summary>Why some of its maps couldn't be opened, by their paths.</summary>
    public Dictionary<string, string> Problems { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Files came or went in the folder. Raised on a thread of the pool's.</summary>
    public event Action? Stale;

    /// <summary>Opens a folder, read off this thread.</summary>
    /// <exception cref="IOException">It can't be read, or has too much in it.</exception>
    public static async Task<Project> Open(string folder, MapFormat format)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        return new Project(folder, format, await Task.Run(() => Read(folder, format)));
    }

    /// <summary>Reads the folder again; whether its files are others now. One that's gone, or can't be read, has none.</summary>
    public async Task<bool> Refresh()
    {
        IReadOnlyList<ProjectFile> now;
        try
        {
            now = await Task.Run(() => Read(Folder, format));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Serilog.Log.Warning(error, "Couldn't read the project's folder");
            now = [];
        }
        if (now.SequenceEqual(Files))
            return false;
        Files = now;
        foreach (string gone in Problems.Keys.Except(now.Select(file => file.Path), StringComparer.OrdinalIgnoreCase).ToArray())
            Problems.Remove(gone);
        return true;
    }

    /// <summary>Whether a file is in the folder, however deep.</summary>
    public bool Has(string? file) => file is not null && file.StartsWith(Path.EndsInDirectorySeparator(Folder) ? Folder : Folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <summary>Where a new map goes: beside most of the others, or in the folder a FiveM resource has for them, or at its root.</summary>
    public string MapsFolder =>
        Files.Where(file => file.Kind == ProjectFileKind.Map).GroupBy(file => Path.GetDirectoryName(file.Path)!, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(group => group.Count()).ThenBy(group => group.Key.Length).FirstOrDefault()?.Key
        ?? (Path.Combine(Folder, "stream") is var stream && Directory.Exists(stream) ? stream : Folder);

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

    private static List<ProjectFile> Read(string folder, MapFormat format)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
        };
        var files = new List<ProjectFile>();
        // Folders of tools (.git, .vs) aren't the mod's.
        var found = new System.IO.Enumeration.FileSystemEnumerable<string>(folder, (ref System.IO.Enumeration.FileSystemEntry entry) => entry.ToFullPath(), options)
        {
            ShouldIncludePredicate = (ref System.IO.Enumeration.FileSystemEntry entry) => !entry.IsDirectory && !entry.FileName.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase),
            ShouldRecursePredicate = (ref System.IO.Enumeration.FileSystemEntry entry) => !entry.FileName.StartsWith(".") && !entry.FileName.Equals("node_modules", StringComparison.OrdinalIgnoreCase),
        };
        foreach (string file in found)
        {
            if (files.Count == MostFiles)
                throw new IOException($"it has more than {MostFiles:N0} files");
            files.Add(new ProjectFile(file, format.KindOf(Path.GetExtension(file).ToLowerInvariant())));
        }
        files.Sort((a, b) => a.Kind != b.Kind ? a.Kind.CompareTo(b.Kind)
            : StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name) is var name and not 0 ? name : StringComparer.OrdinalIgnoreCase.Compare(a.Path, b.Path));
        return files;
    }
}
