using System.Collections.Concurrent;

namespace HikariHopper.Core;

/// <summary>What came of making a project for another edition.</summary>
/// <param name="Converted">How many of its files were made for it.</param>
/// <param name="Copied">How many went as they were: both editions read them, or they were for it already.</param>
/// <param name="Failed">Those that couldn't be made for it and were left out, by their paths, and why.</param>
internal sealed record ProjectConverted(int Converted, int Copied, IReadOnlyList<(ProjectFile File, string Problem)> Failed);

/// <summary>
/// Makes a project for the other edition of its game, in another folder: its files that each edition has in its own way,
/// converted, and the rest copied. The project itself is only read.
/// </summary>
internal static class ProjectConversion
{
    // Where the files used from other folders go in the new one's: what they're for is no longer what the others are.
    private const string OutsideFolder = "outside";

    // A file converted is in memory several times over, and the world goes on being drawn meanwhile.
    private const int MostAtOnce = 6;

    /// <summary>Where a project goes unless the user says: beside it, by its name and the edition's, or a number more where there's one.</summary>
    public static string PlaceFor(Project project, GameEditionInfo from, GameEditionInfo to)
    {
        // A resource's "stream" goes in a resource of its own.
        bool stream = Path.GetFileName(project.Folder).Equals("stream", StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(Path.GetDirectoryName(project.Folder)) is not null;
        string folder = stream ? Path.GetDirectoryName(project.Folder)! : project.Folder;
        if (Path.GetDirectoryName(folder) is not { } beside)
            return "";
        string name = Path.GetFileName(folder), was = $"_{from.Id}";
        name = $"{(name.Length > was.Length && name.EndsWith(was, StringComparison.OrdinalIgnoreCase) ? name[..^was.Length] : name)}_{to.Id}";
        string free = Path.Combine(beside, name);
        for (int number = 2; Directory.Exists(free) || File.Exists(free); number++)
            free = Path.Combine(beside, $"{name}_{number}");
        return stream ? Path.Combine(free, Path.GetFileName(project.Folder)) : free;
    }

    /// <summary>What keeps a project from being converted into a folder, as it's said; null for nothing.</summary>
    public static string? ProblemWith(Project project, string folder)
    {
        try
        {
            if (!Path.IsPathFullyQualified(folder) || Path.GetPathRoot(folder) is not { } root || !Directory.Exists(root))
                return "There’s no such drive or folder";
            folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
            if (string.Equals(folder, project.Folder, StringComparison.OrdinalIgnoreCase) || project.IsInside(folder))
                return "That’s in the project itself";
            if (File.Exists(folder))
                return "There’s already a file called that";
            return Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any() ? "That folder isn’t empty" : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return error.Message;
        }
    }

    /// <summary>
    /// Makes <paramref name="project"/> for an edition in <paramref name="folder"/>, empty or not there yet, with a file of
    /// its own. Stopped or failing halfway, what was made is taken away again.
    /// </summary>
    /// <param name="done">Told how much is done, from 0 to 1.</param>
    /// <exception cref="IOException">Something can't be written.</exception>
    /// <exception cref="UnauthorizedAccessException">Something can't be written.</exception>
    /// <exception cref="OperationCanceledException">It was stopped.</exception>
    public static async Task<ProjectConverted> Run(Project project, ProjectSettings settings, string folder, GameEditionInfo to, MapFormat format, IProgress<double>? done, CancellationToken stop)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var failed = new ConcurrentBag<(ProjectFile, string)>();
        // Those used from other folders come in with the rest. One that isn't there, or is on another computer, stays named as it was.
        var goes = new List<(ProjectFile File, string To)>();
        var outside = new List<string>();
        var moved = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        HashSet<string> taken = new(StringComparer.OrdinalIgnoreCase);
        foreach (ProjectFile file in project.Files.Where(file => !file.Outside))
            goes.Add((file, project.Relative(file.Path)));
        taken.UnionWith(goes.Select(each => each.To));
        foreach (ProjectFile file in project.Files.Where(file => file.Outside))
        {
            if (project.IsElsewhere(file.Path) || !File.Exists(file.Path))
            {
                outside.Add(Path.GetRelativePath(folder, file.Path).Replace('\\', '/'));
                moved[project.Relative(file.Path)] = outside[^1];
                continue;
            }
            string path = $"{OutsideFolder}/{ProjectFile.LeafOf(file.Path)}";
            for (int number = 2; !taken.Add(path); number++)
                path = $"{OutsideFolder}/{number}/{ProjectFile.LeafOf(file.Path)}";
            goes.Add((file, path));
            moved[project.Relative(file.Path)] = path;
        }

        // The folders made, the outermost first.
        var made = new List<string>();
        for (string? up = folder; up is not null && !Directory.Exists(up); up = Path.GetDirectoryName(up))
            made.Insert(0, up);
        long all = Math.Max(1, goes.Sum(each => Math.Max(1, each.File.Stamp.Size))), sofar = 0;
        int converted = 0, copied = 0;
        var writing = new ConcurrentBag<string>();
        try
        {
            Directory.CreateDirectory(folder);
            await Parallel.ForEachAsync(goes, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, MostAtOnce), CancellationToken = stop }, async (each, stop) =>
            {
                (ProjectFile file, string path) = each;
                string target = Path.Combine(folder, path.Replace('/', Path.DirectorySeparatorChar));
                byte[]? data = null;
                string? problem = null;
                FileStream? source = null;
                try
                {
                    source = new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.Asynchronous | FileOptions.SequentialScan);
                    if (format.Converts(Path.GetExtension(file.Path).ToLowerInvariant()))
                    {
                        byte[] was = new byte[source.Length];
                        await source.ReadExactlyAsync(was, stop);
                        data = format.Convert(ProjectFile.LeafOf(file.Path), was, to);
                        source.Position = 0;
                    }
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    Serilog.Log.Warning(error, "Couldn't convert a file of the project");
                    problem = format.ProblemIn(error);
                }
                await using (source)
                {
                    if (problem is not null)
                    {
                        failed.Add((file, problem));
                    }
                    else
                    {
                        // What can't be written stops it all: there's no room, say.
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        await using var written = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.Asynchronous);
                        writing.Add(target);
                        if (data is not null)
                            await written.WriteAsync(data, stop);
                        else
                            await source!.CopyToAsync(written, stop);
                        Interlocked.Increment(ref data is not null ? ref converted : ref copied);
                    }
                }
                done?.Report((double)Interlocked.Add(ref sofar, Math.Max(1, file.Stamp.Size)) / all);
            });
            stop.ThrowIfCancellationRequested();
            ProjectSettings own = settings with
            {
                Game = ProjectSettings.KeyOf(to),
                Outside = outside,
                Replaces = settings.Replaces.ToDictionary(pair => moved.GetValueOrDefault(pair.Key, pair.Key), pair => pair.Value, StringComparer.OrdinalIgnoreCase),
            };
            string kept = Path.Combine(folder, Path.GetFileName(folder) + ProjectSettings.Extension);
            writing.Add(kept);
            await File.WriteAllBytesAsync(kept, own.Write(), stop);
        }
        catch
        {
            TakeBack(folder, writing, made);
            throw;
        }
        return new ProjectConverted(converted, copied, [.. failed.OrderBy(each => each.Item1.Kind).ThenBy(each => each.Item1.Name, StringComparer.OrdinalIgnoreCase)]);
    }

    // Only what was written here: something else may have been put there meanwhile.
    private static void TakeBack(string folder, IEnumerable<string> written, IEnumerable<string> made)
    {
        try
        {
            foreach (string file in written)
                File.Delete(file);
            IEnumerable<string> inner = Directory.Exists(folder) ? Directory.GetDirectories(folder, "*", SearchOption.AllDirectories).OrderByDescending(each => each.Length) : [];
            foreach (string each in inner.Concat(made.Reverse()))
                if (Directory.Exists(each) && !Directory.EnumerateFileSystemEntries(each).Any())
                    Directory.Delete(each);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Serilog.Log.Warning(error, "Couldn't take back what was converted of the project");
        }
    }
}
