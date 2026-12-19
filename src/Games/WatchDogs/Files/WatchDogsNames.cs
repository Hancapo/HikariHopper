using System.Diagnostics.CodeAnalysis;
using DogsFury.Hashing;

using HikariHopper.Core;

namespace HikariHopper.Games.WatchDogs;

/// <summary>
/// Watch Dogs' file names by their <see cref="FileHash"/>: its archives store only the hashes. Read from name lists, one
/// path per line (<c>;</c> starts a comment), every <c>*.filelist</c> under a folder: <c>DOGSFURY_FILELISTS</c>, else
/// the <c>filelists</c> folder beside the executable. Without lists every entry shows as its hash.
/// </summary>
public sealed class WatchDogsNames
{
    private static readonly Lazy<WatchDogsNames> Shared = new(() => Load(DefaultFolder));
    private readonly Dictionary<uint, string> paths;

    private WatchDogsNames(Dictionary<uint, string> paths) => this.paths = paths;

    /// <summary>The folder the default lists are read from.</summary>
    public static string DefaultFolder =>
        Environment.GetEnvironmentVariable("DOGSFURY_FILELISTS") is { Length: > 0 } folder ? folder
            : Path.Combine(AppContext.BaseDirectory, "filelists");

    /// <summary>The lists in <see cref="DefaultFolder"/>, read once.</summary>
    public static WatchDogsNames Default => Shared.Value;

    /// <summary>No names at all.</summary>
    public static WatchDogsNames Empty { get; } = new([]);

    public int Count => paths.Count;

    /// <summary>Every path on the lists.</summary>
    public IEnumerable<string> Paths => paths.Values;

    public static WatchDogsNames Load(string folder)
    {
        var paths = new Dictionary<uint, string>();
        if (!Directory.Exists(folder))
            return new WatchDogsNames(paths);
        foreach (string list in Directory.EnumerateFiles(folder, "*.filelist", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
            foreach (string line in File.ReadLines(list))
            {
                string path = line.Trim();
                if (path.Length > 0 && path[0] != ';')
                    paths.TryAdd(FileHash.Compute(path), path);
            }
        return new WatchDogsNames(paths);
    }

    public bool TryGetPath(uint hash, [NotNullWhen(true)] out string? path) => paths.TryGetValue(hash, out path);
}
