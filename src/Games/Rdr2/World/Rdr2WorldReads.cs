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
    public T Read<T>(TextureAssetLocation location, Func<RpfEntry, T> read)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!sessions.TryTake(out RpfReadSession? session))
            session = new RpfReadSession(crypto, 16, 16L * 1024 * 1024);
        try
        {
            return location.Load(crypto, read, session);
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
