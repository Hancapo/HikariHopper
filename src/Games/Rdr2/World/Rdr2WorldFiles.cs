using RedFury.Rpf;
using RedFury.Textures;
using HikariHopper.Core;

using CommonFury;

namespace HikariHopper.Games.Rdr2.World;

/// <summary>
/// Where the world's assets and maps are among the game's files: a catalog location (an RPF and the entries leading to
/// the file, through nested RPFs) as the path the explorer shows it at, each entry named as the explorer names it
/// (RedFury's name index, with its format's suffix).
/// </summary>
internal static class Rdr2WorldFiles
{
    /// <summary>The asset or map of this hash and extension (2 drawable, 3 fragment, 4 dictionary, 73 map); null when there's none.</summary>
    public static WorldFile? Locate(Rdr2WorldIndex index, uint hash, byte extension)
    {
        TextureAssetLocation? location;
        // The catalog is the streamer's worker's too, under the same lock.
        lock (index.Gate)
            location = index.Assets.Find(hash, extension).LastOrDefault();
        return location is null ? null : Locate(index.Root, location.RootPath, location.Indices, index.Crypto);
    }

    /// <summary>The file at these places in an RPF and those within it; null when it can't be read.</summary>
    public static WorldFile? Locate(string gameRoot, string rootPath, IReadOnlyList<int> indices, Rdr2Crypto crypto)
    {
        try
        {
            var parts = new List<string> { Path.GetRelativePath(gameRoot, rootPath).Replace('\\', '/') };
            RpfArchive archive = RpfArchive.Open(rootPath, crypto);
            var opened = new List<RpfArchive> { archive };
            try
            {
                long size = 0;
                for (int level = 0; level < indices.Count; level++)
                {
                    RpfEntry entry = archive.Entries[indices[level]];
                    parts.Add(NameOf(entry.Record));
                    if (level < indices.Count - 1)
                    {
                        archive = entry.OpenArchive();
                        opened.Add(archive);
                    }
                    else
                        size = (long)entry.Record.LogicalSize;
                }
                return new WorldFile(string.Join('/', parts), size);
            }
            finally
            {
                foreach (RpfArchive open in opened)
                    open.Dispose();
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or MissingRpfKeyException)
        {
            return null;
        }
    }

    /// <summary>A name the game is known to use for this hash, or the hash itself as the explorer writes it.</summary>
    public static string NameOf(uint hash) => RpfNameIndex.Default.Resolve(hash) is { Count: > 0 } names ? names[0].Name : $"0x{hash:X8}";

    // An entry's name as RedFury's ArchiveDirectory gives it: its known name (with its folders) or its hash, and its
    // format's suffix when the name lacks it.
    private static string NameOf(RpfRecord record)
    {
        string name = NameOf(record.NameHash);
        RpfFormat format = RpfFormat.Classify(record, name);
        if (!name.EndsWith(format.Suffix, StringComparison.OrdinalIgnoreCase))
            name += format.Suffix;
        return name.Replace('\\', '/').Trim('/');
    }
}
