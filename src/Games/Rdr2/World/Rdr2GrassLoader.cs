using CommonFury;
using HikariHopper.Rendering.World;
using RedFury.Rpf;
using RedFury.Textures;
using RedFury.World;

namespace HikariHopper.Games.Rdr2.World;

/// <summary>Loads requested grass batches using a bounded cache of parsed YMAP resources.</summary>
/// <remarks>Single-threaded. Source archives must stay unchanged, and the borrowed catalog and read session usable,
/// for the loader's lifetime. Returned nodes own their instances.</remarks>
internal sealed class Rdr2GrassLoader
{
    private readonly RpfTextureCatalog catalog;
    private readonly Rdr2Crypto? crypto;
    private readonly RpfReadSession reads;
    private readonly long maximumCacheBytes;
    private readonly LinkedList<(TextureAssetLocation Location, Rdr2Grass.ParsedMap Map)> recent = [];
    private long cachedBytes;

    /// <summary>Retains at most eight maps and <paramref name="maximumCacheBytes"/> of decoded resource bytes, excluding
    /// parsed objects. Zero disables retention; oversized maps load uncached.</summary>
    public Rdr2GrassLoader(RpfTextureCatalog catalog, Rdr2Crypto? crypto, RpfReadSession reads,
        long maximumCacheBytes = 32L * 1024 * 1024)
    {
        ArgumentNullException.ThrowIfNull(catalog); ArgumentNullException.ThrowIfNull(reads);
        ArgumentOutOfRangeException.ThrowIfNegative(maximumCacheBytes);
        this.catalog = catalog; this.crypto = crypto; this.reads = reads;
        this.maximumCacheBytes = maximumCacheBytes;
    }

    /// <summary>Expands only the requested batch, validating its indexed identity and count; cancellation is observed at
    /// loading and expansion boundaries.</summary>
    public WorldLodNode Load(WorldLodNode node, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _ = node.Grass ?? throw new ArgumentException("Node is not a grass batch.", nameof(node));
        var location = catalog.Find(node.Id.Map, 73).LastOrDefault() ?? throw new FileNotFoundException("Grass YMAP is unavailable.");
        Rdr2Grass.ParsedMap? map = null;
        for (var entry = recent.First; entry is not null; entry = entry.Next)
        {
            if (!ReferenceEquals(entry.Value.Location, location)) continue;
            map = entry.Value.Map; recent.Remove(entry); recent.AddLast(entry); break;
        }
        if (map is null)
        {
            map = Rdr2Grass.ReadMap(node.Id.Map, location, crypto, reads);
            cancellationToken.ThrowIfCancellationRequested();
            if (map.Bytes <= maximumCacheBytes)
            {
                while (recent.Count >= 8 || cachedBytes > maximumCacheBytes - map.Bytes)
                {
                    cachedBytes -= recent.First!.Value.Map.Bytes; recent.RemoveFirst();
                }
                recent.AddLast((location, map)); cachedBytes += map.Bytes;
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        var result = map.Expand(node);
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }
}
