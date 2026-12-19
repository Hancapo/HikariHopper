using System.Collections.Concurrent;
using DogsFury.Archives;
using DogsFury.Hashing;
using DogsFury.Worlds;

using HikariHopper.Core;

namespace HikariHopper.Games.WatchDogs;

/// <summary>
/// Reads Watch Dogs' files by path from every FAT archive of an installation: what a model needs from
/// beside it, its .xbgmip and materials, wherever they are. Patches are looked in first, as the game does. Each
/// installation's archives are opened once and kept open, shared by every reader.
/// </summary>
public sealed class WatchDogsFiles
{
    private static readonly ConcurrentDictionary<string, WatchDogsFiles> Opened = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lazy<FatArchive[]> archives;

    private readonly Lazy<IReadOnlyDictionary<uint, RoadProfile>> profiles;

    private WatchDogsFiles(string root)
    {
        archives = new(() => Open(root));
        profiles = new(() =>
        {
            try { return RoadProfile.ReadLibrary(Read); }
            catch (InvalidDataException) { return new Dictionary<uint, RoadProfile>(); }
        });
    }

    internal IReadOnlyDictionary<uint, RoadProfile> RoadProfiles => profiles.Value;

    /// <summary>The reader of the installation at <paramref name="root"/>.</summary>
    public static WatchDogsFiles ForGame(string root) => Opened.GetOrAdd(Path.GetFullPath(root), path => new WatchDogsFiles(path));

    /// <summary>The file at <paramref name="path"/>, or null when no archive holds it or it can't be read.</summary>
    public byte[]? Read(string path) => Read(FileHash.Compute(path));

    /// <summary>Whether an archive holds the file of this path hash.</summary>
    public bool Contains(uint hash) => archives.Value.Any(archive => archive.TryGetEntry(hash, out _));

    /// <summary>The size of the file of this path hash, as the archive that's read first holds it; null when none does.</summary>
    public long? SizeOf(uint hash)
    {
        foreach (FatArchive archive in archives.Value)
            if (archive.TryGetEntry(hash, out FatEntry entry))
                return entry.Size;
        return null;
    }

    /// <summary>Every file's path hash, each once, in the order the archives are read.</summary>
    public IEnumerable<FatEntry> Entries()
    {
        var seen = new HashSet<uint>();
        foreach (FatArchive archive in archives.Value)
            foreach (FatEntry entry in archive.Entries)
                if (seen.Add(entry.NameHash))
                    yield return entry;
    }

    /// <summary>The file of this path hash, or null when no archive holds it or it can't be read.</summary>
    public byte[]? Read(uint hash)
    {
        foreach (FatArchive archive in archives.Value)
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
    private static FatArchive[] Open(string root)
    {
        string data = Path.Combine(root, "data_win64");
        if (!Directory.Exists(data))
            return [];
        var opened = new List<FatArchive>();
        foreach (string fat in Directory.EnumerateFiles(data, "*.fat", SearchOption.AllDirectories)
            .OrderBy(fat => Path.GetFileName(fat).StartsWith("patch", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenByDescending(fat => Path.GetFileName(fat).StartsWith("patch", StringComparison.OrdinalIgnoreCase) ? fat : "", StringComparer.OrdinalIgnoreCase)
            .ThenBy(fat => fat, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                opened.Add(FatArchive.Open(fat));
            }
            catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
            {
            }
        }
        return [.. opened];
    }
}
