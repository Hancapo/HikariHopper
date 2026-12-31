using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using HikariHopper.Rendering.Animation;
using HikariHopper.Textures;

namespace HikariHopper.Rendering.World;

/// <summary>
/// One of the world's assets made ready for the GPU on the streamer's worker (first written for RedFury's world prototype): an
/// archetype's drawable, dictionary member or fragment read from the game's archives, as the viewer's RDR2 scene, its
/// textures bound as the game binds them, and what it costs to keep.
/// </summary>
internal sealed class WorldAsset
{
    /// <summary>
    /// An asset made ready from its scene by its game: each level's switch distance
    /// (unlimited where it's none), the bones its lights are on, what its textures hold, the dictionaries' shared with
    /// other assets, and what its game animates it with.
    /// </summary>
    internal WorldAsset(WorldAssetKey key, DrawableScene scene, float[] lodDistances, WorldLightBones lightBones,
        Func<DictionaryTexture, WorldTextureId?>? identify = null, SceneAnimation? animation = null, WorldLayout? upload = null)
    {
        Key = key;
        Scene = scene;
        LightBones = lightBones;
        LodReach2 = [.. lodDistances.Select(d => d <= 0 || d >= float.MaxValue ? float.MaxValue : d * d)];
        foreach (SurfacePart part in scene.Parts)
            if (part.Lod is >= 0 and < Lods)
            {
                LodMask |= (byte)(1 << part.Lod);
                if (part.Casts)
                    CasterLods |= (byte)(1 << part.Lod);
            }
        if (LodMask == 0)
            LodMask = 1;
        if (upload is not null && animation is not null)
            throw new ArgumentException("Moving assets must keep their vertices.", nameof(upload));
        Layout = upload ?? WorldLayout.Of(scene);
        Animation = Layout.Vertices.Length == 0 ? null : animation?.For(scene);
        (Spread, MovesWithin) = Animation?.Bones is null ? (0, CommonFury.Numerics.Aabb3.Empty) : Motion()!.Reach(scene.Origin);
        // The textures that go up with it: those its drawn surfaces bind, each by what it is.
        var ids = new Dictionary<DictionaryTexture, object>(ReferenceEqualityComparer.Instance);
        foreach (var (_, material) in Layout.Kept)
            foreach (DictionaryTexture? texture in material.BoundTextures())
                if (texture is not null && !ids.ContainsKey(texture))
                    ids.Add(texture, identify?.Invoke(texture) is { } named ? named : Contents.GetValue(texture, ContentOf));
        textureIds = ids;
        MemoryCost = Estimate(Layout, ids, lightBones.Bytes);
        Bytes = MemoryCost.Bytes;
    }

    /// <summary>The drawable levels of detail an asset has at most.</summary>
    internal const int Lods = 4;

    public WorldAssetKey Key { get; }

    /// <summary>Where compatible pieces can join this model, calculated by its game on load.</summary>
    public WorldConnector[] Connectors { get; init; } = [];

    /// <summary>
    /// What its game keeps with it beyond its model, passed through to the renderer untouched (GTA V's water quad, its
    /// rectangle on the map for the water's fine grid near the camera); null for none.
    /// </summary>
    public object? GameData { get; set; }

    /// <summary>
    /// A tree's model, as its archetype says (GTA V's IsTree): the game draws its cut-out bucket with face culling off,
    /// in one pass, the back faces lit with the front's normals.
    /// </summary>
    public bool Tree { get; init; }

    /// <summary>How its game animates it wherever it's placed, what of it moves something; null for most.</summary>
    public SceneAnimation? Animation { get; }

    /// <summary>How much farther than where it rests its animation takes it, at most, in metres.</summary>
    public float Spread { get; }

    /// <summary>The box what its bones move stays in, in its own space; empty for one whose bones stay still.</summary>
    public CommonFury.Numerics.Aabb3 MovesWithin { get; }

    /// <summary>Its vertices as its animation has them, for what draws it to write over its own; null for one that stays still.</summary>
    public VertexMotion<WorldVertex>? Motion() => Animation is null ? null : new(Scene, Animation, Layout.Rest, Vector3.Zero);

    /// <summary>
    /// Its parts and their materials; its vertices are <see cref="Layout"/>'s, moved there into the asset's own space
    /// (no longer from <see cref="DrawableScene.Origin"/>).
    /// </summary>
    public DrawableScene Scene { get; }

    /// <summary>Its surfaces laid out for the GPU, on the worker that read it.</summary>
    public WorldLayout Layout { get; }

    /// <summary>Its bones, where its lights are attached.</summary>
    public WorldLightBones LightBones { get; }

    /// <summary>Its levels of detail that have parts, a bit each.</summary>
    public byte LodMask { get; }

    /// <summary>Those of them with a part its model's render mask casts.</summary>
    public byte CasterLods { get; }

    /// <summary>Each level's switch distance, squared; unlimited where it has none.</summary>
    public float[] LodReach2 { get; }

    /// <summary>What it keeps once it's up: its geometry, and its textures, which other assets may share.</summary>
    public WorldMemoryCost MemoryCost { get; }

    /// <summary><see cref="MemoryCost"/> in bytes, shared textures counted once.</summary>
    public long Bytes { get; }

    public IReadOnlyList<string> Diagnostics => Scene.Diagnostics;

    private readonly IReadOnlyDictionary<DictionaryTexture, object> textureIds;

    /// <summary>
    /// What a texture is, for keeping it on the GPU once whichever asset read it: a dictionary's texture by the
    /// dictionary and its name (a <see cref="WorldTextureId"/>), so it's the one already up when its dictionary is read
    /// again for another asset; any other by its pixels (a <see cref="WorldTextureContent"/>). Never the object read:
    /// that kept every such texture's pixels in memory for as long as it was on the GPU, and put it up again each time
    /// it was read again (all of RDR2's are read so, and GTA V's models' own).
    /// </summary>
    public object TextureId(DictionaryTexture texture) => textureIds.TryGetValue(texture, out object? id) ? id : texture;

    // Each texture read is hashed once, however many assets bind it while it's held.
    private static readonly ConditionalWeakTable<DictionaryTexture, object> Contents = new();

    private static object ContentOf(DictionaryTexture texture) => new WorldTextureContent(System.IO.Hashing.XxHash3.HashToUInt64(texture.Data),
        texture.Name, texture.Width, texture.Height, (int)texture.Format, texture.MipCount);

    // Shared allocations are told apart by identity, so a texture several assets bind counts once: the same texture is
    // the same allocation however many times it's read. The identity is worked out from what the texture is, not kept:
    // a table of every texture seen grew for as long as the app ran, past the assets that bound them. Two textures
    // taken for one by a 64-bit hash would only be counted once.
    private static long IdentityOf(object texture)
    {
        Span<ulong> fields = stackalloc ulong[4];
        switch (texture)
        {
            case WorldTextureId id:
                fields[0] = 1;
                fields[1] = (ulong)id.Dictionary << 32 | id.Name;
                break;
            case WorldTextureContent content:
                fields[0] = 2;
                fields[1] = content.Pixels;
                fields[2] = (ulong)(uint)content.Width << 32 | (uint)content.Height;
                fields[3] = ((ulong)(uint)content.Format << 32 | (uint)content.Mips)
                    ^ System.IO.Hashing.XxHash3.HashToUInt64(System.Runtime.InteropServices.MemoryMarshal.AsBytes((content.Name ?? "").AsSpan()));
                break;
            default:
                throw new ArgumentException($"Not a texture's identity: {texture.GetType().Name}", nameof(texture));
        }
        // Identities are above nought.
        return (long)(System.IO.Hashing.XxHash3.HashToUInt64(System.Runtime.InteropServices.MemoryMarshal.AsBytes(fields)) >> 1) + 1;
    }

    // What it keeps once it's up, and no more: the vertices and indexes laid out for the GPU, each material's values,
    // and each texture's pixels on the GPU. What reading it took besides (its scene, the pixels read) goes once it's
    // up, and only the few assets read ahead of the uploads hold that meanwhile. Geometry used to count twice and
    // textures three times, so the world was charged two and a half times what it held: GTA V's reached the limit and
    // evicted while holding 1.7 GB, and RDR2's stood at it in Valentine holding 1.5 GB, its plan turning detail away.
    private static WorldMemoryCost Estimate(WorldLayout layout, Dictionary<DictionaryTexture, object> textures, long lightBytes)
    {
        long owned = (long)layout.Vertices.Length * WorldVertex.Size + (long)layout.Indices.Length * sizeof(uint)
            + (long)layout.Kept.Select(kept => kept.Part.Material).Distinct().Count() * SceneMaterial.LargestUniformBytes + lightBytes + 1024;
        // Two of the objects it read can be one texture: the larger says what it takes.
        var shared = textures.GroupBy(texture => IdentityOf(texture.Value))
            .Select(group => new WorldSharedMemory(group.Key, group.Max(texture => (long)texture.Key.Data.Length)));
        return new WorldMemoryCost(owned, shared);
    }
}

/// <summary>A texture of a texture dictionary the game streams: the dictionary's name hash and the texture's.</summary>
internal readonly record struct WorldTextureId(uint Dictionary, uint Name, int Version = 0);

/// <summary>
/// A texture no dictionary names (a model's own, or one of RDR2's, read through its binding): its pixels' hash, with
/// its name and its shape.
/// </summary>
internal readonly record struct WorldTextureContent(ulong Pixels, string? Name, int Width, int Height, int Format, int Mips);

// One set per world. The shared pool keeps a spare of each size on every thread that reads a model.
internal sealed class WorldGeometryPool
{
    internal ArrayPool<SurfaceVertex> Surfaces { get; init; } = ArrayPool<SurfaceVertex>.Create(65536, 16);
    internal ArrayPool<WorldVertex> Vertices { get; init; } = ArrayPool<WorldVertex>.Create(65536, 32);
    internal ArrayPool<uint> Indices { get; init; } = ArrayPool<uint>.Create(262144, 32);
}

/// <summary>
/// An asset's surfaces as the world draws them, laid out for the GPU: the materials its game's families draw,
/// water and glass among them, by level of detail, each level's solid surfaces first so they cast as one,
/// the indexes made the vertices' own, and the vertices in the asset's own space (the scene has them from its middle), as
/// the placements' matrices take them.
/// </summary>
internal sealed class WorldLayout(WorldGeometryPool? pool = null)
{
    /// <summary>Its surfaces, by part, with their materials.</summary>
    public List<(SurfacePart Part, SceneMaterial Material)> Kept { get; } = [];

    /// <summary>The surfaces in the order their indexes are laid out.</summary>
    public int[] Order { get; private set; } = [];

    /// <summary>Each surface's part with its indexes where they're laid out, and its middle in the asset's space.</summary>
    public SurfacePart[] Placed { get; private set; } = [];

    private WorldVertex[] vertices = [];
    private uint[] indices = [];
    private int vertexCount, indexCount;
    internal WorldGeometryPool? Pool { get; private set; } = pool;

    public ReadOnlySpan<WorldVertex> Vertices => vertices.AsSpan(0, vertexCount);
    public ReadOnlySpan<uint> Indices => indices.AsSpan(0, indexCount);

    // Motion and cloth keep this array for as long as the model is up.
    public WorldVertex[] Rest => Pool is null ? vertices : throw new InvalidOperationException("Upload vertices cannot be retained.");

    public void Release()
    {
        if (Pool is not { } storage)
            return;
        Pool = null;
        vertexCount = indexCount = 0;
        if (vertices.Length != 0)
            storage.Vertices.Return(vertices);
        if (indices.Length != 0)
            storage.Indices.Return(indices);
        vertices = [];
        indices = [];
    }

    // Whether the world draws a material yet.
    // A GTA V decal that changes only the specular of what's under it (decal_spec_only: the wet rock along a river or
    // the shore) writes no colour, and isn't drawn: drawn, it would cover what's under it in its missing diffuse's white.
    private static bool Drawn(SceneMaterial material) => material.DrawnInWorld;

    /// <summary>Lays out a scene made for one asset, whose vertices it takes and moves into the asset's space.</summary>
    public static WorldLayout Of(DrawableScene scene)
    {
        var layout = new WorldLayout();
        layout.Pack(scene, scene.Vertices, scene.Indices, false);
        return layout;
    }

    internal void Pack(DrawableScene scene, ReadOnlySpan<SurfaceVertex> source, ReadOnlySpan<uint> corners, bool rent)
    {
        if (rent && scene.Cloth is not null)
            throw new ArgumentException("Cloth must keep its vertices.", nameof(scene));
        if (!rent)
            Pool = null;
        foreach (SurfacePart part in scene.Parts)
            if (part.IndexCount > 0 && scene.Materials[part.Material] is var material && Drawn(material))
                Kept.Add((part, material));
        if (Kept.Count == 0 || source.IsEmpty)
            return;
        static int Key(SceneMaterial material) => material.AlphaMode == AlphaMode.Opaque && !material.Decal ? 0 : 1;
        Order = [.. Enumerable.Range(0, Kept.Count).OrderBy(i => Kept[i].Part.Lod).ThenBy(i => Key(Kept[i].Material))];
        indexCount = checked((int)Kept.Sum(item => (long)item.Part.IndexCount));
        indices = Pool?.Indices.Rent(indexCount) ?? new uint[indexCount];
        Placed = new SurfacePart[Kept.Count];
        uint next = 0;
        foreach (int i in Order)
        {
            SurfacePart part = Kept[i].Part;
            for (int c = 0; c < part.IndexCount; c++)
                indices[next + c] = corners[(int)part.FirstIndex + c] + (uint)part.BaseVertex;
            Placed[i] = part with { FirstIndex = next, BaseVertex = 0, Center = part.Center + scene.Origin };
            next += part.IndexCount;
        }
        vertexCount = source.Length;
        vertices = Pool?.Vertices.Rent(vertexCount) ?? new WorldVertex[vertexCount];
        for (int v = 0; v < vertexCount; v++)
            vertices[v] = new WorldVertex(source[v], scene.Origin);
    }
}
