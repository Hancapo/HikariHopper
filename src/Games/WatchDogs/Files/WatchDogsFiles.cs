using System.Collections.Concurrent;
using DogsFury.Archives;
using DogsFury.Hashing;
using DogsFury.Worlds;

using HikariHopper.Core;

namespace HikariHopper.Games.WatchDogs;

/// <summary>
/// Reads Watch Dogs' files by path from every FAT archive of an installation: what a model needs from
/// beside it, its .xbgmip and materials, wherever they are. Patches are looked in first, as the game does. Each
/// set of archives is shared while its FAT indexes and DAT files stay the same.
/// </summary>
public sealed class WatchDogsFiles
{
    private static readonly ConcurrentDictionary<string, WatchDogsFiles> Opened = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lazy<(string Path, FatArchive Archive)[]> archives;
    private readonly int archiveCount;

    private readonly Lazy<IReadOnlyDictionary<uint, RoadProfile>> profiles;

    private WatchDogsFiles(string root, string[] paths, string fingerprint)
    {
        Fingerprint = fingerprint;
        archiveCount = paths.Length;
        archives = new(() => Open(root, paths));
        profiles = new(() =>
        {
            try { return RoadProfile.ReadLibrary(Read); }
            catch (InvalidDataException) { return new Dictionary<uint, RoadProfile>(); }
        });
    }

    internal IReadOnlyDictionary<uint, RoadProfile> RoadProfiles => profiles.Value;
    internal string Fingerprint { get; }
    internal bool Complete => archives.Value.Length == archiveCount;

    /// <summary>Share one snapshot between models and the world. Existing streamers can finish using the old one.</summary>
    public static WatchDogsFiles ForGame(string root)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        string data = Path.Combine(root, "data_win64");
        string[] paths = Directory.Exists(data) ? Directory.GetFiles(data, "*.fat", SearchOption.AllDirectories) : [];
        var payloads = paths.Select(path => Path.ChangeExtension(path, ".dat")).Where(File.Exists);
        string fingerprint = GameWorld.Fingerprint(root, "watchdogs", paths.Concat(payloads));
        return Opened.AddOrUpdate(root, _ => new WatchDogsFiles(root, paths, fingerprint),
            (_, current) => current.Fingerprint == fingerprint && (!current.archives.IsValueCreated || current.Complete)
                ? current : new WatchDogsFiles(root, paths, fingerprint));
    }

    /// <summary>The file at <paramref name="path"/>, or null when no archive holds it or it can't be read.</summary>
    public byte[]? Read(string path) => Read(FileHash.Compute(path));

    /// <summary>Whether an archive holds the file of this path hash.</summary>
    public bool Contains(uint hash) => archives.Value.Any(item => item.Archive.TryGetEntry(hash, out _));

    /// <summary>The entry in the same archive that supplies its bytes, including any patch override.</summary>
    internal WorldFile? Locate(uint hash, WatchDogsNames names)
    {
        if (!names.TryGetPath(hash, out string? path))
            return null;
        foreach (var (fat, archive) in archives.Value)
            if (archive.TryGetEntry(hash, out FatEntry entry))
                return new WorldFile($"{fat}/{path.Replace('\\', '/')}", entry.Size);
        return null;
    }

    /// <summary>The size of the file of this path hash, as the archive that's read first holds it; null when none does.</summary>
    public long? SizeOf(uint hash)
    {
        foreach (var (_, archive) in archives.Value)
            if (archive.TryGetEntry(hash, out FatEntry entry))
                return entry.Size;
        return null;
    }

    /// <summary>Every file's path hash, each once, in the order the archives are read.</summary>
    public IEnumerable<FatEntry> Entries() => archives.Value.SelectMany(item => item.Archive.Entries).DistinctBy(entry => entry.NameHash);

    // Walk the DAT files in storage order. Media and shader packs contain no world geometry.
    internal IEnumerable<FatEntry> WorldEntries()
    {
        var seen = new HashSet<uint>();
        foreach (var (path, archive) in archives.Value)
        {
            string name = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
            if (name is "sound" or "videos" or "shaders" or "shadersobj" || name.StartsWith("sound_", StringComparison.Ordinal))
                continue;
            foreach (FatEntry entry in archive.EntriesInDataOrder())
                if (seen.Add(entry.NameHash))
                    yield return entry;
        }
    }

    /// <summary>The file of this path hash, or null when no archive holds it or it can't be read.</summary>
    public byte[]? Read(uint hash)
    {
        foreach (var (_, archive) in archives.Value)
        {
            if (!archive.TryGetEntry(hash, out _))
                continue;
            try
            {
                return archive.Read(hash);
            }
            catch (Exception error) when (error is InvalidDataException or NotSupportedException or IOException)
            {
                return null;
            }
        }
        return null;
    }

    // The patches first (the newest first), then the rest by name.
    private static (string, FatArchive)[] Open(string root, string[] paths)
    {
        var opened = new List<(string, FatArchive)>();
        foreach (string fat in paths
            .OrderBy(fat => Path.GetFileName(fat).StartsWith("patch", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenByDescending(fat => Path.GetFileName(fat).StartsWith("patch", StringComparison.OrdinalIgnoreCase) ? fat : "", StringComparer.OrdinalIgnoreCase)
            .ThenBy(fat => fat, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                opened.Add((Path.GetRelativePath(root, fat).Replace('\\', '/'), FatArchive.Open(fat)));
            }
            catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
            {
            }
        }
        return [.. opened];
    }
}
