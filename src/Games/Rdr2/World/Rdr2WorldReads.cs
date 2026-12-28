using System.Collections.Concurrent;
using HikariHopper.Core;
using RedFury.Rpf;
using RedFury.Textures;
using RedFury.Ydd;
using RedFury.Ytd;

namespace HikariHopper.Games.Rdr2.World;

/// <summary>
/// Reads the world's assets from the game's archives on several threads at once: each read has a session of its own (one
/// is for a single thread), and the dictionaries read lately are shared, each read once however many ask for it.
/// </summary>
internal sealed class Rdr2WorldReads(RpfTextureCatalog catalog, Rdr2Crypto crypto) : IDisposable
{
    /// <summary>
    /// How much of the drawable dictionaries read lately a world keeps for its next assets, by their size unpacked. Each
    /// member is an asset of its own, and its dictionary's others are asked for close after it: Saint Denis asks for 2,345
    /// members of 297 dictionaries.
    /// </summary>
    internal const long DrawableBudget = 64L * 1024 * 1024;

    // And of the texture dictionaries: at half of it, a town read a third of them more than once.
    private const long TextureBudget = 512L * 1024 * 1024;

    private readonly RecentReads<TextureAssetLocation, Ydd> drawables = new(DrawableBudget);
    private readonly RecentReads<uint, Ytd?> textures = new(TextureBudget);

    // The sessions no read has now.
    private readonly ConcurrentBag<RpfReadSession> sessions = [];
    private volatile bool disposed;

    public RpfTextureCatalog Catalog { get; } = catalog;

    /// <summary>Reads a file; what <paramref name="read"/> returns must be its own, not borrowed from the entry.</summary>
    public T Read<T>(TextureAssetLocation location, Func<RpfEntry, T> read) => Through(session => location.Load(crypto, read, session));

    private T Through<T>(Func<RpfReadSession, T> read)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!sessions.TryTake(out RpfReadSession? session))
            session = new RpfReadSession(crypto, 16, 16L * 1024 * 1024);
        try
        {
            return read(session);
        }
        finally
        {
            sessions.Add(session);
            // Closed meanwhile: nothing takes it any more.
            if (disposed)
                CloseSessions();
        }
    }

    /// <summary>A drawable dictionary, kept for its other members.</summary>
    public Ydd Drawables(TextureAssetLocation location) =>
        drawables.Get(location, () =>
        {
            Interlocked.Increment(ref drawablesRead);
            return Read(location, entry => (Ydd.FromEntry(entry), (long)entry.Record.LogicalSize));
        });

    private int drawablesRead;

    /// <summary>How many times a drawable dictionary was read; for tests.</summary>
    internal int DrawablesRead => drawablesRead;

    /// <summary>Where the textures of an asset are looked for, as the catalog binds them.</summary>
    public TextureBindingPlan Bind(uint asset, byte extension, string root, IReadOnlyList<uint> declared)
    {
        // The catalog's own plan reads through its own session and cache, which are for one thread.
        TextureBindingPlan plan = Catalog.Bind(asset, extension, root, declared);
        return new TextureBindingPlan(Catalog.Graph, plan.BaseHashes, plan.HdHashes, Textures);
    }

    // A texture dictionary by its name; none when the game has none, or it can't be read.
    private Ytd? Textures(uint name) => textures.Get(name, () =>
    {
        if (Catalog.Find(name, 5).LastOrDefault() is not { } location)
            return (null, 0);
        try
        {
            Ytd read = Read(location, Ytd.FromEntry);
            return (read, read.Resource.Data.Length);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or NotSupportedException or ArgumentException)
        {
            return (null, 0);
        }
    });

    /// <summary>
    /// The textures of a dictionary by its name, each its data by its own name in lower case, read without keeping them;
    /// null when the game has none.
    /// </summary>
    public IReadOnlyDictionary<string, ReadOnlyMemory<byte>>? TextureData(string name)
    {
        if (Catalog.Find(RedFury.Hashing.Jenkins.Hash(name), 5).LastOrDefault() is not { } location)
            return null;
        var data = new Dictionary<string, ReadOnlyMemory<byte>>();
        foreach (RedFury.Textures.Texture texture in Read(location, Ytd.FromEntry).Textures)
            data[texture.Name.ToLowerInvariant()] = texture.Data;
        return data;
    }

    // The zones the game's ambient boxes are in are numbered, with some left out.
    private const int AmbientZones = 512;

    private static uint AmbientZone(int zone) => RedFury.Hashing.Jenkins.Hash($"amv_zone_{zone}");

    /// <summary>The game's ambient boxes: each zone's list is a .ymt beside the dictionary of its cells, by the same name.</summary>
    public IReadOnlyList<Rendering.Rdr2AmbientBox> AmbientBoxes()
    {
        const byte Metadata = 11;
        var boxes = new List<Rendering.Rdr2AmbientBox>();
        foreach (var archive in Enumerable.Range(0, AmbientZones).Select(zone => (Zone: zone, Location: Catalog.Find(AmbientZone(zone), 5).LastOrDefault()))
            .Where(zone => zone.Location is { Indices.Count: > 1 }).GroupBy(zone => string.Join('/', zone.Location!.Indices.SkipLast(1).Select(i => $"{i}").Prepend(zone.Location.RootPath))))
        {
            TextureAssetLocation first = archive.First().Location!;
            Dictionary<uint, int> zones = archive.ToDictionary(zone => AmbientZone(zone.Zone), zone => zone.Zone);
            boxes.AddRange(Through(session => session.Read(first.RootPath, [.. first.Indices.SkipLast(1)], entry =>
            {
                using RpfArchive opened = entry.OpenArchive();
                return opened.Entries.Where(own => own.Record.ExtensionId == Metadata && zones.ContainsKey(own.Record.NameHash))
                    .SelectMany(own => RedFury.Ymt.Ymt.FromEntry(own).Pso is { } list ? Rendering.Rdr2AmbientBox.Read(zones[own.Record.NameHash], list.Root) : []).ToList();
            })));
        }
        return boxes;
    }

    /// <summary>The cells of a zone's ambient boxes by their names; null when the game has none.</summary>
    public IReadOnlyDictionary<string, Rendering.Rdr2AmbientCells>? AmbientCells(int zone)
    {
        if (Catalog.Find(AmbientZone(zone), 5).LastOrDefault() is not { } location)
            return null;
        var cells = new Dictionary<string, Rendering.Rdr2AmbientCells>();
        foreach (RedFury.Textures.Texture texture in Read(location, Ytd.FromEntry).Textures)
            if (texture.Format is TextureFormat.R11G11B10Float or TextureFormat.R8G8B8A8UnormSrgb)
                cells[texture.Name] = new(texture.Width, texture.Height, Math.Max(texture.Depth, 1), texture.Format == TextureFormat.R11G11B10Float, texture.Data);
        return cells;
    }

    private void CloseSessions()
    {
        while (sessions.TryTake(out RpfReadSession? session))
            session.Dispose();
    }

    /// <summary>Closes the archives held open; those of a read still going, once it's done.</summary>
    public void Dispose()
    {
        disposed = true;
        CloseSessions();
    }
}
