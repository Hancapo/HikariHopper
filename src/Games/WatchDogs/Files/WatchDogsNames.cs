using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using DogsFury.Hashing;

namespace HikariHopper.Games.WatchDogs;

/// <summary>
/// Watch Dogs' file names by their <see cref="FileHash"/>. Local lists take precedence over the built-in paths.
/// </summary>
public sealed class WatchDogsNames
{
    private static readonly Lazy<WatchDogsNames> Shared = new(() => WithBuiltInNames(DefaultFolder));
    private readonly Dictionary<uint, string> paths;

    private WatchDogsNames(Dictionary<uint, string> paths) => this.paths = paths;

    /// <summary>Optional local lists, one archive path per line.</summary>
    public static string DefaultFolder =>
        Environment.GetEnvironmentVariable("DOGSFURY_FILELISTS") is { Length: > 0 } folder ? folder
            : Path.Combine(AppContext.BaseDirectory, "filelists");

    /// <summary>The combined name lists, read once when Watch Dogs is first opened.</summary>
    public static WatchDogsNames Default => Shared.Value;

    /// <summary>No names at all.</summary>
    public static WatchDogsNames Empty { get; } = new([]);

    public int Count => paths.Count;

    /// <summary>Every path on the lists.</summary>
    public IEnumerable<string> Paths => paths.Values;

    internal static WatchDogsNames WithBuiltInNames(string folder)
    {
        var names = Load(folder);
        using var stream = typeof(WatchDogsNames).Assembly.GetManifestResourceStream("WatchDogs.FileLists.zip")!;
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        foreach (var entry in zip.Entries.OrderBy(e => e.FullName, StringComparer.OrdinalIgnoreCase))
        {
            using var reader = new StreamReader(entry.Open());
            names.Add(reader);
        }
        return names;
    }

    public static WatchDogsNames Load(string folder)
    {
        var names = new WatchDogsNames([]);
        if (!Directory.Exists(folder))
            return names;
        foreach (string list in Directory.EnumerateFiles(folder, "*.filelist", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
        {
            using var reader = File.OpenText(list);
            names.Add(reader);
        }
        return names;
    }

    private void Add(TextReader reader)
    {
        while (reader.ReadLine() is { } line)
        {
            string path = line.Trim();
            if (path.Length > 0 && path[0] != ';' && path.All(char.IsAscii))
                paths.TryAdd(FileHash.Compute(path), path);
        }
    }

    public bool TryGetPath(uint hash, [NotNullWhen(true)] out string? path) => paths.TryGetValue(hash, out path);
}
