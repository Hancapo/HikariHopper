using HikariHopper.Rendering.World;
using RedFury.Rpf;
using RedFury.Textures;
using HikariHopper.Core;
using HikariHopper.Games.Rdr2;
using HikariHopper.Games.Rdr2.Rendering;

using RedFury.World;

namespace HikariHopper.Games.Rdr2.World;

/// <summary>Red Dead Redemption 2's world: its catalog of the base map (Rdr2WorldCatalog), and the archives its assets are read from.</summary>
/// <param name="Assets">The archives the world's assets and textures are found in, scanned.</param>
/// <param name="Reads">The archives held open for reading them.</param>
/// <param name="Crypto">The game's keys, which they're read with.</param>
internal sealed class Rdr2WorldIndex(string root, int mapCount, WorldLodGraph lod, RpfTextureCatalog assets, RpfReadSession reads, Rdr2Crypto crypto)
    : WorldIndex(root, mapCount, lod)
{
    public override GameModule Module => GameCatalog.Modules.OfType<global::HikariHopper.Games.Rdr2.Rdr2Game>().First();

    public RpfTextureCatalog Assets { get; } = assets;

    public RpfReadSession Reads { get; } = reads;

    public Rdr2Crypto Crypto { get; } = crypto;

    /// <summary>The game's files by their virtual paths, its update's over its base's; none for an index made without them.</summary>
    public WorldGameSource? Sources { get; init; }

    // What the assets are read through, apart from Reads, which is for one thread at a time.
    private readonly Rdr2WorldReads assetReads = new(assets, crypto);

    /// <summary>What's in the interiors: where each placement is among its interior's objects.</summary>
    public IReadOnlyDictionary<WorldEntityId, int> Interiors { get; init; } = new Dictionary<WorldEntityId, int>();

    /// <summary>The interiors placed, with their rooms.</summary>
    public IReadOnlyList<Rdr2PlacedInterior> Rooms { get; init; } = [];

    /// <summary>The models of the objects the game animates by itself.</summary>
    public IReadOnlyDictionary<WorldAssetKey, WorldMovingObject> Moving { get; init; } = new Dictionary<WorldAssetKey, WorldMovingObject>();

    public override bool IsInInterior(WorldLodNode node) => Interiors.ContainsKey(node.Id);

    // Marks them for the shader (World/world_instances.hlsl's instance_room): their light is an interior's.
    public override System.Numerics.Vector2? AmbientOf(WorldLodNode node) => IsInInterior(node) ? System.Numerics.Vector2.One : null;

    public override string? PlacementDetail(WorldLodNode node) => Interiors.ContainsKey(node.Id) ? "interior" : null;

    public override bool LoadsConcurrently => true;

    public override WorldAsset LoadAsset(WorldAssetKey key) => Rdr2WorldAssets.Load(key, assetReads, Moving.TryGetValue(key, out WorldMovingObject own) ? own : null);

    public override Func<WorldLodNode, CancellationToken, WorldLodNode>? CreateGrass()
    {
        var loader = new Rdr2GrassLoader(Assets, Crypto, Reads);
        return loader.Load;
    }

    public override WorldFile? Locate(uint hash, byte extension) => Rdr2WorldFiles.Locate(this, hash, extension);

    public override string NameOf(uint hash) => Rdr2WorldFiles.NameOf(hash);

    // Its sky, as its files set it; none for an index made without them.
    public override HikariHopper.Rendering.World.WorldEnvironment CreateEnvironment() => new Rdr2WorldEnvironment(() =>
        Sources is { } sources
            ? Rendering.Rdr2Sky.Read(sources.Read, () => Rendering.Rdr2SkyDome.Read(sources, Crypto), () => Rendering.Rdr2Grading.Read(sources, Crypto),
                () => Rendering.Rdr2Clouds.Read(sources, Crypto, Rendering.Rdr2Sky.Weather),
                () => new Rdr2Interiors(Rooms, Rdr2Interiors.ReadModifiers(sources.Read)))
            : null, new Rendering.Rdr2AmbientFiles(assetReads.TextureData) { Boxes = assetReads.AmbientBoxes, Zone = assetReads.AmbientCells });

    protected override void Close()
    {
        assetReads.Dispose();
        lock (Gate)
            Reads.Dispose();
    }

    /// <summary>HikariHopper's RDR2 world cache format; RedFury checks its own inside the file.</summary>
    private const string CacheVersion = "hh-rdr2-world-2";

    /// <summary>The index of the RDR2 game at <paramref name="root"/>: read from the cache, or made and cached.</summary>
    public static Rdr2WorldIndex Build(string root, Rdr2Crypto crypto, Action<WorldProgress> report, CancellationToken cancellation)
    {
        report(new WorldProgress("Reading the game's content", null));
        // Read while the game's archives are found, as neither needs the other: it's checked against the files alone.
        string fingerprint = GameWorld.Fingerprint(root, $"{CacheVersion}|{crypto.KeyCount}"), cache = GameWorld.CachePath(root, "world");
        Task<Rdr2WorldCatalog?> cached = Task.Run(() => ReadCache(cache, fingerprint), cancellation);
        WorldGameSource sources = WorldGameSource.ForGame(root, crypto);
        var reads = new RpfReadSession(crypto);
        try
        {
            return Build(root, crypto, sources, reads, cached, cache, fingerprint, report, cancellation);
        }
        catch
        {
            reads.Dispose();
            throw;
        }
    }

    // The world's cache; none when there is none for the game as it is.
    private static Rdr2WorldCatalog? ReadCache(string cache, string fingerprint)
    {
        if (!File.Exists(cache))
            return null;
        try
        {
            return Rdr2WorldCatalog.ReadCache(cache, fingerprint);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or OverflowException
            or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static Rdr2WorldIndex Build(string root, Rdr2Crypto crypto, WorldGameSource sources, RpfReadSession reads,
        Task<Rdr2WorldCatalog?> cached, string cache, string fingerprint, Action<WorldProgress> report, CancellationToken cancellation)
    {
        RpfTextureCatalog assets = sources.CreateBaseCatalog(readSession: reads);
        // The archives' scan is the index's and the streaming's alike.
        Task scanning = Task.Run(() => assets.Scan(cancellation), cancellation);
        if (!cached.IsCompleted)
            report(new WorldProgress("Reading the world from the cache", null));
        Rdr2WorldCatalog? catalog = cached.GetAwaiter().GetResult();
        if (catalog is null)
        {
            report(new WorldProgress("Scanning the game's archives", null));
            scanning.GetAwaiter().GetResult();
            catalog = Rdr2WorldCatalog.LoadMetadata(assets.Assets(74), assets.Assets(73), [.. sources.Diagnostics, .. assets.Diagnostics], crypto,
                message => report(WorldProgress.From(message)), cancellation);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
                catalog.SaveCache(cache, fingerprint);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
            }
        }
        scanning.GetAwaiter().GetResult();
        report(new WorldProgress("Ready", 1));
        return new Rdr2WorldIndex(root, catalog.MapCount, catalog.Lod, assets, reads, crypto) { Sources = sources, Interiors = catalog.Interiors, Rooms = catalog.Rooms, Moving = catalog.Moving };
    }
}
