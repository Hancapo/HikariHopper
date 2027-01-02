using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CommonFury.Numerics;
using HikariHopper.Core;
using HikariHopper.Rendering.Animation;
using HikariHopper.Rendering.Cloth;
using HikariHopper.Rendering.World;
using HikariHopper.Gpu;
using HikariHopper.Textures;
using Buffer = HikariHopper.Gpu.Buffer;

namespace HikariHopper.Rendering;

// A game's world (first written for RedFury's world prototype): the streamed assets, each uploaded once and drawn once
// per placement in view with its material family's pipelines. The covered placements' matrices stay on the GPU per asset; when the view
// changes, the camera's and the due shadow cascades' culls only write the indexes of the placements each sees, grouped
// by the drawable level of detail each is at. The streamer (WorldStreamer) says what's covered and hands over the assets
// it read; this keeps them within the budget. Drawing is in ViewportRenderer.WorldDraws.cs, the sun's shadow in
// ViewportRenderer.WorldShadows.cs.
internal sealed unsafe partial class ViewportRenderer
{
    private sealed class WorldGpuAsset
    {
        internal WorldGpuAsset(WorldAsset source)
        {
            Aabb3 box = source.Scene.Box;
            Key = source.Key;
            Connectors = source.Connectors;
            Corners = box.IsEmpty ? [] : [.. Enumerable.Range(0, 8).Select(i => new Vector3(
                (i & 1) == 0 ? box.Minimum.X : box.Maximum.X,
                (i & 2) == 0 ? box.Minimum.Y : box.Maximum.Y,
                (i & 4) == 0 ? box.Minimum.Z : box.Maximum.Z))];
            GameData = source.GameData;
            MemoryCost = source.MemoryCost;
            LodMask = source.LodMask;
            CasterLods = source.CasterLods;
            LightBones = source.LightBones;
            LodReach2 = source.LodReach2;
            Meshes = [];
            DepthRuns = [];
            Sources = new();
            Placements = [];
            if (source.Scene.Cloth is { Moves: true } sheet && source.Layout.Vertices.Length > 0)
                Cloth = new WorldCloth(sheet, source.Layout.Rest, source.Scene.Origin);
            (Motion, MovesFor, Spread) = (source.Motion(), source.Animation?.Bones?.Duration ?? 0, Math.Max(source.Spread, Cloth?.Sheet.Spread ?? 0));
            MovesWithin = source.MovesWithin;
            Varies = MovesFor > 0 ? source.Animation!.Varies : null;
            Copies = Cloth is null && Varies is null ? null : new(SamePlacement.Instance);
        }

        /// <summary>
        /// One placement of an asset drawn with vertices of its own (ViewportRenderer.WorldCopies.cs): the rest of what it
        /// draws with is the asset's.
        /// </summary>
        internal WorldGpuAsset(WorldGpuAsset whole)
        {
            Whole = whole;
            (Key, Connectors, Corners, GameData, MemoryCost, LodMask, CasterLods, LightBones, LodReach2) = (whole.Key, whole.Connectors,
                whole.Corners, whole.GameData, whole.MemoryCost, whole.LodMask, whole.CasterLods, whole.LightBones, whole.LodReach2);
            (Meshes, DepthRuns, Sources, Placements, CastsShadows, SubSampled, Id) = (whole.Meshes, whole.DepthRuns, whole.Sources, whole.Placements,
                whole.CastsShadows, whole.SubSampled, whole.Id);
        }

        // The asset a placement drawn on its own is of; null for an asset. And an asset's cloth, if it moves, and its
        // placements drawn on their own; null for one that has none.
        internal readonly WorldGpuAsset? Whole;
        internal readonly WorldCloth? Cloth;

        // Its vertices as its game's animation has them, for how long its bones' clip is (nought for one that only moves its
        // textures), and how far past its placements' spheres it or its cloth goes.
        internal VertexMotion<WorldVertex>? Motion { get; init; }

        internal float MovesFor { get; init; }

        // When its vertices were last written as its game animates it; null for not yet.
        internal double? PosedAt { get; set; }

        internal float Spread { get; init; }

        // The box what its bones move stays in, in its own space.
        internal CommonFury.Numerics.Aabb3 MovesWithin { get; }

        // How its placements' paces differ, for one whose aren't all the same; and a placement's own: how many seconds of
        // the clip go by in one, and how far into it, in seconds, it began.
        internal readonly ClipVariation? Varies;
        internal (float Rate, float Start) Pace { get; init; } = (1, 0);

        internal readonly Dictionary<(WorldLodNode Node, int Instance), WorldCopy>? Copies;

        internal readonly WorldAssetKey Key;
        internal readonly WorldConnector[] Connectors;

        // Its box's corners, in its own space: none of an empty one.
        internal readonly Vector3[] Corners;
        internal readonly object? GameData;
        internal WorldMemoryCost MemoryCost;
        internal readonly byte LodMask;

        // Its levels whose models cast, which says the level each placement casts at (WorldLodSelection.ShadowLevel).
        internal readonly byte CasterLods;
        internal readonly WorldLightBones LightBones;
        internal readonly float[] LodReach2;

        internal WorldSlice? Vertices;

        // What a placement drawn on its own has of its asset as that has it now: its indexes, its placements' matrices and
        // whether any is mirrored.
        private WorldSlice? indices;
        private BindGroup? sourceGroup;
        private bool reflected;

        internal ref WorldSlice? Indices => ref (Whole ?? this).indices;

        internal ref BindGroup? SourceGroup => ref (Whole ?? this).sourceGroup;

        internal ref bool Reflected => ref (Whole ?? this).reflected;

        // Its surfaces, laid out by level of detail with each level's solid ones together, and those runs of solid
        // surfaces, each drawn as one in the shadow.
        internal readonly List<WorldMesh> Meshes;
        internal readonly List<WorldDepthRun> DepthRuns;
        internal readonly List<object> Textures = [];

        // The descriptors its materials take.
        internal uint Descriptors;
        internal bool CastsShadows;

        // Whether it has an RDR2 cut-out drawn with sub-sampled alpha, which the frame then puts together
        // (MaterialFamily.CombinesInPass).
        internal bool SubSampled;

        // The covered placements' matrices (a storage buffer, and the group reading it), and the indexes of those the
        // camera sees and of those casting into each cascade.
        internal WorldSlice? SourceInstances, Instances, ShadowInstances;
        internal readonly WorldInstanceBuffer Sources;

        // Which placement each of Sources is: its node, and which of its instances (-1 for a node without any).
        internal readonly List<(WorldLodNode Node, int Instance)> Placements;

        // The nodes its storage holds, in the cull set's order, with each one's first row, and this coverage's (by their
        // index in the cull set).
        internal readonly List<WorldLodNode> SourceNodes = [];
        internal readonly List<int> SourceFirsts = [];
        internal readonly List<int> NextNodes = [];

        // Where each covered node's placements are in its storage, which stay put while it's covered; the gaps nodes no
        // longer covered left, refilled first; the rows in use, gaps included; the rows live, and how many are mirrored;
        // and whether a node's fade began since its rows were written.
        internal readonly Dictionary<WorldLodNode, WorldSourceSlot> Slots = new(ReferenceEqualityComparer.Instance);
        internal readonly List<(int First, int Count)> Gaps = [];
        internal int SourceRows, LiveSources, ReflectedSources;
        internal bool FadeChanged;

        // Its number in the picking pass, from 1.
        internal int Id;
        internal long SourceRevision = -1;
        internal int Capacity, ShadowCapacity;
        internal readonly WorldInstanceIndices Data = new(), ShadowData = new();

        // Whether the indexes go to the GPU whether or not they changed: a new buffer holds none.
        internal bool Rewrite, RewriteShadow;

        // The range of each level of detail's placements in Data, and in ShadowData per cascade (cascade * Lods + level).
        internal readonly int[] LodStart = new int[WorldAsset.Lods], LodCount = new int[WorldAsset.Lods];
        internal readonly int[] ShadowStart = new int[WorldShadowCascades.Count * WorldAsset.Lods];
        internal readonly int[] ShadowCount = new int[WorldShadowCascades.Count * WorldAsset.Lods];

        // Each level's scratch while a view's placements are gathered.
        internal readonly WorldInstanceIndices[] Buckets = [new(), new(), new(), new()];
        internal bool Listed, Gathered;

        // Its draws of the solid surfaces, the decals and the casters, written when it's first listed and when what they
        // draw with changes; and whether any material of them doesn't rest where shaders read it (BindGroup.Rests).
        internal WorldDraw[][]? Draws;
        internal bool Restless;

        // When the coverage last held it: the oldest go first when room is needed.
        internal long Used;

        // When the cut last asked for it, on the streamer's clock: one it left behind is let go after a while.
        internal double Wanted;

        /// <summary>The level a placement is drawn at; <paramref name="reach"/> is how far its own nearest level goes, nought for the asset's.</summary>
        internal int Level(float distance2, float reach = 0) => WorldLodSelection.Level(LodMask, LodReach2, Scaled(distance2, reach));

        internal int ShadowLevel(float distance2, float reach = 0) => WorldLodSelection.ShadowLevel(LodMask, CasterLods, LodReach2, Scaled(distance2, reach));

        private float Scaled(float distance2, float reach) =>
            reach > 0 && LodReach2[0] < float.MaxValue ? distance2 * LodReach2[0] / (reach * reach) : distance2;
    }

    // A covered node's rows in its asset's storage, the fade they were written with, and the update that last saw it.
    private struct WorldSourceSlot
    {
        internal int First, Count, Reflected;
        internal (float Start, float Direction) Fade;
        internal long Seen;
    }

    // A surface of an asset: its part (with indexes into the asset's vertices as they are), and how it's drawn.
    // Night-only: a _geomnightonly shader's, gone by day (SceneMaterial.NightOnly), which the shadow's draws leave
    // out, day and night. Culls its back: a tree's foliage or stand-in, and glass, blended with its back culled as the
    // game draws it (a building's inside has glass of its own).
    private readonly record struct WorldMesh(SurfacePart Part, BindGroup Material, WorldSlice Uniforms, AlphaMode Mode, bool DoubleSided, bool Decal,
        MaterialFamily Family, bool NightOnly = false, bool CullsBack = false, bool Modulates = false, bool OverWater = false, bool OnGround = false)
    {
        internal int Level => Part.Lod is >= 0 and < WorldAsset.Lods ? Part.Lod : 0;

        // Drawn into the main view, as its model's render mask has it (a tree's shadow proxy isn't).
        internal bool Opaque => Mode != AlphaMode.Blend && Part.Shown;

        internal bool Blended => Mode == AlphaMode.Blend && !Decal && Part.Shown;

        // Water: drawn after the copy of the scene behind it.
        internal bool Water => Family.Water;

        // Solid without a cut-out: casts without its material, beside the others of its level.
        // Each only where its model's render mask casts it (a tree's shadow proxy does, the tree it stands in for doesn't).
        internal bool Caster => Mode == AlphaMode.Opaque && !Decal && !NightOnly && Part.Casts;

        // A cut-out that casts through its material.
        internal bool MaskedCaster => Mode == AlphaMode.Mask && !NightOnly && Part.Casts;
    }

    // Adjacent solid surfaces of a level, cast into the shadow as one draw.
    private readonly record struct WorldDepthRun(int Level, uint FirstIndex, uint IndexCount);

    // A blended surface of one placement in view, and its distance from the camera, squared: drawn far to near.
    private readonly record struct WorldBlendedDraw(WorldGpuAsset Asset, WorldMesh Mesh, uint Instance, float Distance);

    private readonly Dictionary<WorldAssetKey, WorldGpuAsset> worldAssets = [];

    // The assets' buffers, in shared pages by usage: vertices and placements' indexes, indexes, placements' matrices,
    // and materials' values.
    private WorldBufferPages? worldVertexPages, worldIndexPages, worldStoragePages, worldUniformPages;

    // Copied from, too, but for the materials' values: what a page still holds is moved to the others (CompactWorldBuffers).
    private WorldBufferPages VertexPages => worldVertexPages ??= new(device, BufferUsage.Vertex | BufferUsage.CopyDst | BufferUsage.CopySrc, WorldPageBytes);

    private WorldBufferPages IndexPages => worldIndexPages ??= new(device, BufferUsage.Index | BufferUsage.CopyDst | BufferUsage.CopySrc, WorldPageBytes);

    private WorldBufferPages StoragePages => worldStoragePages ??= new(device, BufferUsage.Storage | BufferUsage.CopyDst | BufferUsage.CopySrc, WorldPageBytes);

    private WorldBufferPages UniformPages => worldUniformPages ??= new(device, BufferUsage.Uniform | BufferUsage.CopyDst, 1024 * 1024);

    /// <summary>How big the pages of the assets' vertices, indexes and placements are; smaller for tests, before the first asset.</summary>
    internal ulong WorldPageBytes { get; set; } = WorldBufferPages.DefaultPageBytes;

    /// <summary>The GPU memory the world's buffer pages take, what's used of it, and how many buffers they are.</summary>
    internal (ulong Bytes, ulong Used, int Buffers) WorldBufferMemory
    {
        get
        {
            WorldBufferPages?[] all = [worldVertexPages, worldIndexPages, worldStoragePages, worldUniformPages];
            ulong bytes = 0, used = 0;
            int buffers = 0;
            foreach (WorldBufferPages? pages in all)
                if (pages is not null)
                    (bytes, used, buffers) = (bytes + pages.Bytes, used + pages.UsedBytes, buffers + pages.Buffers);
            return (bytes, used, buffers);
        }
    }
    // The world's textures on the GPU by what they are (WorldAsset.TextureId), not by the object read: the pixels read
    // go once they're up, as nothing here holds them, and a texture read again is the one up. Each with how many
    // assets bind it; one that can't be drawn has no GPU texture and reads as missing.
    private sealed class WorldTexture(HikariHopper.Gpu.Texture? gpu)
    {
        internal readonly HikariHopper.Gpu.Texture? Gpu = gpu;
        internal readonly TextureView? View = gpu is null ? null : ShapedView(gpu);
        internal TextureView? Srgb;
        internal int Users;
    }

    private readonly Dictionary<object, WorldTexture> worldTextures = [];

    /// <summary>The world's textures on the GPU.</summary>
    internal int WorldTextureCount => worldTextures.Count;
    private readonly WorldCullSet worldCull = new();
    private WorldSelection worldSelection = new([], []);
    private WorldGpuAsset?[] worldNodeAsset = [];
    private bool[] worldNodeCasts = [];

    // The covered nodes whose assets move and cast: listed for every cascade, which can cast them again at any time.
    private readonly List<int> worldNodesMoving = [];
    // How far each covered node's cloth can blow out of its sphere; nought for most.
    private float[] worldNodeSpread = [];
    // Each covered node's first row in its asset's storage: its placements' rows follow, as its entries do.
    private int[] worldNodeRow = [];

    // What each volume sees: the camera, then each cascade.
    private readonly List<int>[] worldVisible = [.. Enumerable.Range(0, 1 + WorldShadowCascades.Count).Select(_ => new List<int>())];
    private readonly List<WorldGpuAsset> listedAssets = [], gatheredAssets = [];
    private bool worldSourcesDirty = true, worldNodeAssetsDirty = true, worldVisibilityDirty = true;
    private long worldSourceBuilds, worldClock;
    private (Vector3 Eye, Vector3 Forward, float TanHalf, int Width, int Height, Vector3 Sun, bool Shadows) worldView;
    private BindGroupLayout? worldInstanceLayout, worldEmptyLayout;
    private BindGroup? worldEmptyGroup;
    private RenderPipeline? worldShadow;

    // River and shore foam, drawn over all the water as the game draws it after its rivers.
    private readonly List<WorldBlendedDraw> worldBlendedDraws = [], worldWaterDraws = [], worldRiverFoamDraws = [], worldShoreFoamDraws = [];
    private bool worldShown;
    private int worldAssetIds;

    /// <summary>
    /// Whether this view shows a world: the scene is then drawn relative to the camera, the backdrop's grid and floor
    /// go, and the world's assets are drawn.
    /// </summary>
    public bool WorldShown
    {
        get => worldShown;
        set
        {
            worldShown = value;
            if (!value)
            {
                ClearWorld();
                // Outside a world, GLOBAL's timecycle again.
                SetTimecyclePlace(null);
            }
            if (worldPasses?.KeyAt(Hours, Sky) is not null)
                SetTime(Hours);
        }
    }

    /// <summary>Fills <paramref name="into"/> with the assets uploaded: what <see cref="IsWorldReady"/> says of each.</summary>
    public void CopyWorldReady(HashSet<WorldAssetKey> into)
    {
        into.Clear();
        foreach (WorldAssetKey key in worldAssets.Keys)
            into.Add(key);
    }

    /// <summary>
    /// Fills <paramref name="into"/> with the assets uploaded and the one on its way up. A set that's kept, as the streamer
    /// asks ten times a second: one made each time for a city's assets was most of what the world allocated while nothing
    /// was loading.
    /// </summary>
    public void CopyWorldResident(HashSet<WorldAssetKey> into)
    {
        into.Clear();
        foreach (WorldAssetKey key in worldAssets.Keys)
            if (!worldOutdated.Contains(key))
                into.Add(key);
        if (pendingWorld is { } pending)
            into.Add(pending.Source.Key);
    }

    /// <summary>Changes whenever what <see cref="CopyWorldResident"/> gives does.</summary>
    public long WorldResidentRevision { get; private set; }

    /// <summary>Changes whenever the assets uploaded do: which <see cref="IsWorldReady"/> says yes to.</summary>
    public long WorldReadyRevision { get; private set; }

    /// <summary>Changes whenever what an uploaded asset costs to keep does (<see cref="ObserveWorldMemory"/>).</summary>
    public long WorldMemoryRevision { get; private set; }

    /// <summary>Whether an asset is uploaded and can be drawn.</summary>
    public bool IsWorldReady(WorldAssetKey key) => worldAssets.ContainsKey(key);

    /// <summary>The model's box in its own space, once its geometry has streamed in; its pivot, of one with none.</summary>
    public (Vector3 Least, Vector3 Most)? WorldBox(WorldAssetKey key) => worldAssets.GetValueOrDefault(key) is not { } asset ? null
        : asset.Corners is [var least, .., var most] ? (least, most) : (Vector3.Zero, Vector3.Zero);

    /// <summary>
    /// How far a model standing somewhere reaches from a point, along a surface with this normal: the same however it's
    /// turned there. None of it until its geometry has streamed in.
    /// </summary>
    public float WorldReach(WorldAssetKey key, Matrix4x4 at, Vector3 from, Vector3 normal)
    {
        float reach = 0;
        foreach (Vector3 corner in worldAssets.GetValueOrDefault(key)?.Corners ?? [])
        {
            Vector3 to = Vector3.Transform(corner, at) - from;
            reach = Math.Max(reach, (to - normal * Vector3.Dot(to, normal)).Length());
        }
        return reach;
    }

    public WorldConnector[] WorldConnectors(WorldAssetKey key) => worldAssets.GetValueOrDefault(key)?.Connectors ?? [];

    /// <summary>The ends of pieces drawn in the last frame, excluding the preview itself.</summary>
    public void GatherConnectors(WorldLodNode carried, List<WorldConnector> into)
    {
        into.Clear();
        foreach (WorldGpuAsset asset in listedAssets)
        {
            if (asset.Connectors.Length == 0)
                continue;
            foreach (uint row in asset.Data.Values.AsSpan(0, asset.Data.Count))
            {
                var (node, instance) = asset.Placements[(int)row];
                if (node is null || ReferenceEquals(node, carried))
                    continue;
                Matrix4x4 at = WorldTransformOf(node, instance);
                foreach (WorldConnector end in asset.Connectors)
                    into.Add(end.Transformed(at));
            }
        }
    }

    /// <summary>Tells what each uploaded asset costs to keep, with its placements' storage.</summary>
    public void ObserveWorldMemory(Action<WorldAssetKey, WorldMemoryCost> observe)
    {
        foreach (var (key, asset) in worldAssets)
            observe(key, asset.MemoryCost);
    }

    /// <summary>An uploaded asset's bones, where its lights are attached; null when it isn't uploaded.</summary>
    public WorldLightBones? WorldAssetLightBones(WorldAssetKey key) => worldAssets.TryGetValue(key, out WorldGpuAsset? asset) ? asset.LightBones : null;

    // Running totals (as RedFury's world prototype kept them), so the budget's checks never add up every asset: shared textures
    // are counted once, at the largest size any holder said, for as long as one holds them.
    private long worldOwnedBytes, worldSharedBytes;
    private readonly Dictionary<long, (long Bytes, int Holders)> worldShared = [];

    /// <summary>What the uploaded assets cost, shared textures counted once, with their placements' storage.</summary>
    public long WorldBytes => worldOwnedBytes + worldSharedBytes;

    /// <summary>The placements the camera saw in the last frame.</summary>
    public int WorldDrawnCount { get; private set; }

    private void ChargeWorldMemory(WorldMemoryCost cost)
    {
        worldOwnedBytes += cost.OwnedBytes;
        foreach (WorldSharedMemory item in cost.Shared)
        {
            var (bytes, holders) = worldShared.GetValueOrDefault(item.Identity);
            if (item.Bytes > bytes)
            {
                worldSharedBytes += item.Bytes - bytes;
                bytes = item.Bytes;
            }
            worldShared[item.Identity] = (bytes, holders + 1);
        }
    }

    private void ReleaseWorldMemory(WorldMemoryCost cost)
    {
        worldOwnedBytes -= cost.OwnedBytes;
        foreach (WorldSharedMemory item in cost.Shared)
        {
            var (bytes, holders) = worldShared[item.Identity];
            if (holders > 1)
                worldShared[item.Identity] = (bytes, holders - 1);
            else
            {
                worldShared.Remove(item.Identity);
                worldSharedBytes -= bytes;
            }
        }
    }

    // What's charged once an asset not yet uploaded is.
    private long ProposedWorldBytes(WorldAsset asset)
    {
        long total = WorldBytes + asset.MemoryCost.OwnedBytes;
        foreach (WorldSharedMemory item in asset.MemoryCost.Shared)
            total += Math.Max(0, item.Bytes - worldShared.GetValueOrDefault(item.Identity).Bytes);
        return total;
    }

    // An asset's placements' storage, owned by it: its charge follows its capacity, not what's in view.
    private static long InstanceBytes(WorldGpuAsset asset) => asset.Capacity * 132L + asset.ShadowCapacity * 4L;

    /// <summary>
    /// Puts an asset the streamer read on its way to the GPU, within <paramref name="budget"/>: the least recently
    /// covered assets not in <paramref name="protectedAssets"/> go to make room. False when there isn't room even so,
    /// or another asset is on its way (<see cref="ProcessWorldUploads"/> takes it the rest of the way).
    /// </summary>
    /// <exception cref="NotSupportedException">The GPU can't bind as many textures as one of the asset's materials reads (MaterialFamily.Supported).</exception>
    public bool AddWorldAsset(WorldAsset asset, IReadOnlySet<WorldAssetKey> protectedAssets, long budget)
    {
        if (worldAssets.ContainsKey(asset.Key) && !worldOutdated.Contains(asset.Key) || pendingWorld?.Source.Key == asset.Key)
            return true;
        // Nearly out of descriptors, it waits for those left behind to go, as it does for room in the budget.
        if (pendingWorld is not null || asset.Bytes > budget || device.Heaps.Taken > WorldDescriptorsMost)
            return false;
        if (ProposedWorldBytes(asset) > budget)
            foreach (var pair in worldAssets.Where(p => !protectedAssets.Contains(p.Key)).OrderBy(p => p.Value.Used).ToArray())
            {
                RemoveWorldAsset(pair.Key);
                if (ProposedWorldBytes(asset) <= budget)
                    break;
            }
        // With no room for both, the one it takes the place of goes first.
        if (ProposedWorldBytes(asset) > budget && worldOutdated.Contains(asset.Key))
            RemoveWorldAsset(asset.Key);
        if (ProposedWorldBytes(asset) > budget)
            return false;
        if (asset.Layout.Kept.Exists(kept => !FamilyOf(kept.Material).Supported))
            throw new NotSupportedException("This GPU can't bind as many textures as the asset's materials read.");
        CreateWorldPipelines();
        ChargeWorldMemory(asset.MemoryCost);
        BeginWorldUpload(asset);
        return true;
    }

    // The assets the cut left behind, the longest left first, as the streamer last asked (QueueWorldReleases), and how
    // far through them the frames since have got.
    private readonly List<WorldGpuAsset> worldLeft = [];
    private int worldLeftNext;
    private double worldLeftBefore = double.NegativeInfinity, worldWantedNow;

    /// <summary>The assets let go for having been left behind (<see cref="ReleaseWorldAssets"/>).</summary>
    public long WorldReleased { get; private set; }

    /// <summary>
    /// The assets up that the cut no longer asks for and nothing draws, at the last line-up: those waiting their time
    /// to be let go.
    /// </summary>
    public int WorldLeftBehind { get; private set; }

    /// <summary>
    /// Says the cut asks for these assets at <paramref name="now"/>, in seconds on the streamer's clock: those it stops
    /// asking for are kept from then for as long as the streamer says (<see cref="QueueWorldReleases"/>).
    /// </summary>
    public void KeepWorldAssets(IReadOnlyList<WorldAssetKey> wanted, double now)
    {
        worldWantedNow = now;
        for (int i = 0; i < wanted.Count; i++)
            if (worldAssets.TryGetValue(wanted[i], out WorldGpuAsset? asset))
                asset.Wanted = now;
    }

    /// <summary>
    /// The descriptors taken past which the assets left behind go without waiting (<see cref="QueueWorldReleases"/>), and
    /// past which none is put up. The cut asks for up to 180,000 in GTA V's city, and thirty seconds' flight over it left
    /// a million behind: every one there is, which no budget in bytes sees coming.
    /// </summary>
    internal uint WorldDescriptorsKept { get; set; } = ShaderHeaps.ViewCount / 2;

    internal uint WorldDescriptorsMost { get; set; } = ShaderHeaps.ViewCount / 10 * 9;

    /// <summary>
    /// Lines up the assets the cut hasn't asked for since <paramref name="before"/>, the longest left first, for
    /// <see cref="ReleaseWorldAssets"/> to let go a few a frame; how many there are. Short of descriptors, those it has
    /// asked for since but doesn't now are lined up after them, as many as it takes.
    /// </summary>
    public int QueueWorldReleases(double before)
    {
        worldLeft.Clear();
        worldLeftNext = 0;
        long excess = (long)device.Heaps.Taken - WorldDescriptorsKept;
        // What's lined up went unasked for before this: it stays if it's asked for from here on.
        worldLeftBefore = excess > 0 ? Math.Max(before, worldWantedNow) : before;
        int behind = 0;
        foreach (WorldGpuAsset asset in worldAssets.Values)
        {
            if (asset.Wanted < worldLeftBefore)
                worldLeft.Add(asset);
            if (asset.Wanted < worldWantedNow && asset.Slots.Count == 0 && !asset.Listed)
                behind++;
        }
        WorldLeftBehind = behind;
        worldLeft.Sort(static (a, b) => a.Wanted.CompareTo(b.Wanted));
        if (excess > 0)
        {
            int going = 0;
            for (; going < worldLeft.Count && (excess > 0 || worldLeft[going].Wanted < before); going++)
                excess -= worldLeft[going].Descriptors;
            worldLeft.RemoveRange(going, worldLeft.Count - going);
        }
        return worldLeft.Count;
    }

    /// <summary>
    /// Lets go of the next assets lined up, for <paramref name="ticks"/> of the stopwatch at most (one at least): their
    /// buffers' ranges, and the textures no other asset binds. One the cut asked for again meanwhile stays, and so does
    /// one still drawn (fading out, say), until it's lined up again. How many went.
    /// </summary>
    public int ReleaseWorldAssets(long ticks)
    {
        if (worldLeftNext >= worldLeft.Count)
            return 0;
        long until = System.Diagnostics.Stopwatch.GetTimestamp() + ticks;
        int released = 0;
        while (worldLeftNext < worldLeft.Count)
        {
            WorldGpuAsset asset = worldLeft[worldLeftNext++];
            if (asset.Wanted >= worldLeftBefore || asset.Slots.Count > 0 || asset.Listed
                || !worldAssets.TryGetValue(asset.Key, out WorldGpuAsset? resident) || !ReferenceEquals(resident, asset))
                continue;
            RemoveWorldAsset(asset.Key);
            released++;
            if (System.Diagnostics.Stopwatch.GetTimestamp() >= until)
                break;
        }
        if (worldLeftNext >= worldLeft.Count)
            worldLeft.Clear();
        WorldReleased += released;
        return released;
    }

    // The ranges moved out of a page, given back once the copies are on their way.
    private readonly List<(WorldBufferPages Pages, WorldSlice Slice)> worldMovedSlices = [];

    /// <summary>The bytes <see cref="CompactWorldBuffers"/> has moved out of pages it emptied.</summary>
    public long WorldBytesCompacted { get; private set; }

    /// <summary>
    /// Empties the emptiest page of the vertices', the indexes' and the placements' into the free room of their others,
    /// <paramref name="bytes"/> and <paramref name="assets"/> a call at most, so the page goes back to the system: the
    /// GPU copies each range, the asset reads it where it is now, and its draws are written again. Called while
    /// nothing else is going on (the camera still, nothing uploading, nothing left to let go); how many bytes it moved.
    /// </summary>
    public long CompactWorldBuffers(long bytes, int assets)
    {
        long moved = 0;
        int movedAssets = 0;
        CommandEncoder? encoder = null;
        for (int kind = 0; kind < 3 && moved < bytes && movedAssets < assets; kind++)
        {
            WorldBufferPages? pages = kind switch { 0 => worldVertexPages, 1 => worldIndexPages, _ => worldStoragePages };
            if (pages?.Sparsest() is not { } page)
                continue;
            bool stuck = false, more = false;
            int before = movedAssets;
            foreach (WorldGpuAsset asset in worldAssets.Values)
            {
                if (moved >= bytes || movedAssets >= assets)
                {
                    more = true;
                    break;
                }
                bool any = kind switch
                {
                    0 => Move(ref asset.Vertices) | Move(ref asset.Instances) | Move(ref asset.ShadowInstances),
                    1 => Move(ref asset.Indices),
                    _ => Move(ref asset.SourceInstances),
                };
                if (!any)
                    continue;
                movedAssets++;
                // Its placements are read where they are now, and its draws read its ranges as they were.
                ForgetWorldDraws(asset);
                if (kind == 2 && asset.SourceInstances is { } sources)
                {
                    asset.SourceGroup?.Dispose();
                    asset.SourceGroup = device.CreateBindGroup(new BindGroupDescriptor
                    {
                        Layout = worldInstanceLayout!,
                        Entries =
                        [
                            new BindGroupEntry { Binding = 0, Buffer = sources.Buffer, Offset = sources.Offset, Size = sources.Size },
                        ],
                    });
                }
            }
            // What stays in it has nowhere to go, or isn't an asset's yet (one on its way up): another time.
            if (stuck || !more && movedAssets == before)
                pages.Stick(page);

            bool Move(ref WorldSlice? slice)
            {
                if (slice is not { } range || !ReferenceEquals(range.Buffer, page))
                    return false;
                if (pages.Move(range.Size, page) is not { } target)
                {
                    stuck = true;
                    return false;
                }
                encoder ??= device.CreateCommandEncoder();
                encoder.Value.CopyBufferToBuffer(range.Buffer, range.Offset, target.Buffer, target.Offset, (range.Size + 3) & ~3UL);
                worldMovedSlices.Add((pages, range));
                slice = target;
                moved += (long)range.Size;
                return true;
            }
        }
        if (encoder is null)
            return 0;
        // The copies go before the ranges they read are given back: an emptied page is destroyed.
        queue.Submit(encoder.Value.Finish());
        foreach (var (pages, slice) in worldMovedSlices)
            pages.Free(slice);
        worldMovedSlices.Clear();
        WorldBytesCompacted += moved;
        return moved;
    }

    /// <summary>
    /// What the streamer selected: the placements covered (drawn when in view and uploaded), the others kept for the
    /// time being. Placements change storage only when the coverage does.
    /// </summary>
    public void SetWorldSelection(WorldSelection selection)
    {
        worldClock++;
        // The same coverage is common while assets come in or the camera only turns.
        if (!worldSelection.Coverage.SequenceEqual(selection.Coverage, ReferenceEqualityComparer.Instance))
        {
            StartWorldFades(worldSelection.Coverage, selection.Coverage);
            worldSelection = selection;
            UpdateWorldCoverage();
        }
        worldSelection = selection;
        foreach (WorldLodNode node in selection.Coverage)
            if (worldAssets.TryGetValue(node.Asset, out WorldGpuAsset? asset))
                asset.Used = worldClock;
    }

    /// <summary>
    /// The ambient scales, natural and artificial, of a placement inside an interior, as the world's index has them;
    /// null outside. Set before the first selection.
    /// </summary>
    public Func<WorldLodNode, Vector2?>? WorldAmbient
    {
        get => worldCull.Ambient;
        set => worldCull.Ambient = value;
    }

    /// <summary>What stands in for a placement from farthest, whose place the pace it moves at is by; itself without.</summary>
    public Func<WorldLodNode, WorldLodNode>? WorldRoot { get; set; }

    /// <summary>Each placement's ambient scales, natural and artificial, taken as it's first prepared; whole without.</summary>
    public Func<WorldLodNode, Vector2>? WorldAmbientScale
    {
        get => worldCull.AmbientScale;
        set => worldCull.AmbientScale = value;
    }

    /// <summary>The look of the placements that have another than the world has for them, taken as each is prepared.</summary>
    public Func<WorldLodNode, ObjectLook?>? WorldLook
    {
        get => worldCull.Look;
        set => worldCull.Look = value;
    }

    // GTA's level of detail fades (Scene/light.hlsl's lod_fade_keeps): the placements that came into the coverage fade in, and
    // those that left it stay drawn for the fade, fading out, in the same moment, so a model and the ones replacing it
    // share their pixels as one gives way to the other. When each began on the light's clock, and which way; those
    // fading out, when they began; and how long a fade is, as the shaders have it.
    private readonly Dictionary<WorldLodNode, (float Start, float Direction)> worldFades = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<WorldLodNode, double> worldFadingOut = new(ReferenceEqualityComparer.Instance);
    internal const double LodFadeSeconds = .4;

    // The fades' clock, in seconds since the renderer was made (Scene/light.hlsl's clock.y): it doesn't wrap, so a fade done
    // stays done, and a float of it keeps to a hundredth of a second for days.
    private readonly System.Diagnostics.Stopwatch lodFadeClock = System.Diagnostics.Stopwatch.StartNew();

    private double lodFadeTime => lodFadeClock.Elapsed.TotalSeconds;

    /// <summary>The placements fading out of the coverage, still drawn.</summary>
    internal int WorldFadingOut => worldFadingOut.Count;

    // A coverage change's fades: none for the first coverage (nothing was shown to fade from), nor for grass, which
    // fades with distance of its own.
    // Filled again at each: a few thousand placements, up to ten times a second.
    private readonly HashSet<WorldLodNode> fadeBefore = new(ReferenceEqualityComparer.Instance), fadeAfter = new(ReferenceEqualityComparer.Instance);

    private void StartWorldFades(IReadOnlyList<WorldLodNode> before, IReadOnlyList<WorldLodNode> after)
    {
        if (before.Count == 0)
            return;
        double now = lodFadeTime;
        HashSet<WorldLodNode> was = fadeBefore, kept = fadeAfter;
        was.Clear();
        kept.Clear();
        was.UnionWith(before);
        kept.UnionWith(after);
        foreach (WorldLodNode node in after)
            if (!was.Contains(node) && !IsGrass(node))
            {
                worldFadingOut.Remove(node);
                worldFades[node] = ((float)now, 1);
                MarkFade(node);
            }
        foreach (WorldLodNode node in before)
            if (!kept.Contains(node) && !IsGrass(node) && worldAssets.ContainsKey(node.Asset))
            {
                worldFadingOut[node] = now;
                worldFades[node] = ((float)now, -1);
                MarkFade(node);
            }

        // Its asset's storage holds the node's rows with the fade they had.
        void MarkFade(WorldLodNode node)
        {
            if (worldAssets.TryGetValue(node.Asset, out WorldGpuAsset? asset))
                asset.FadeChanged = true;
        }

        static bool IsGrass(WorldLodNode node) => node.Grass is not null || node.Instances is [{ Grass: not null }, ..];
    }

    // The assets the coverage drawn places: one put up ahead of it changes nothing that's drawn.
    private readonly HashSet<WorldAssetKey> worldCovered = [];

    // The coverage drawn: the selection's, and those fading out of it while their fade lasts.
    private void UpdateWorldCoverage()
    {
        worldVisibilityDirty = worldSourcesDirty = worldNodeAssetsDirty = true;
        worldCull.Update(worldFadingOut.Count == 0 ? worldSelection.Coverage : [.. worldSelection.Coverage, .. worldFadingOut.Keys]);
        worldCovered.Clear();
        foreach (WorldLodNode node in worldCull.Nodes)
            worldCovered.Add(node.Asset);
    }

    // Those faded out go; those faded in need nothing more (their pixels are all drawn, and the clock doesn't wrap).
    private void EndWorldFades()
    {
        if (worldFades.Count == 0)
            return;
        double now = lodFadeTime;
        bool ended = false;
        foreach (var (node, (start, direction)) in worldFades)
        {
            if (now - start < LodFadeSeconds)
                continue;
            worldFades.Remove(node);
            if (direction < 0 && worldFadingOut.Remove(node))
                ended = true;
        }
        if (ended)
            UpdateWorldCoverage();
    }

    // A placement's normal matrix with its level of detail fade in the lanes the normals don't read (WorldCullSet).
    private Matrix4x4 WithWorldFade(Matrix4x4 normal, WorldLodNode node)
    {
        if (normal.M43 > .5f || !worldFades.TryGetValue(node, out var fade))
            return normal;
        normal.M14 = fade.Start;
        normal.M24 = fade.Direction;
        return normal;
    }

    /// <summary>
    /// Lets go of the assets that are other than they were, and of the one on its way up if it's one. Those drawn stay as they
    /// were until they're up again (<see cref="DropOutdatedWorldAssets"/>).
    /// </summary>
    public void ForgetWorldAssets(Func<WorldAssetKey, bool> changed)
    {
        if (WorldUploadKey is { } uploading && changed(uploading))
            CancelWorldUpload();
        foreach (WorldAssetKey key in worldAssets.Keys.Where(changed).ToArray())
            if (worldAssets[key] is { Slots.Count: 0, Listed: false })
                RemoveWorldAsset(key);
            else if (worldOutdated.Add(key))
                WorldResidentRevision++;
    }

    // Those drawn as they were until they're up as they are now: nothing is gone from the view meanwhile.
    private readonly HashSet<WorldAssetKey> worldOutdated = [];

    /// <summary>Lets go of those drawn as they were that can't be had as they are now.</summary>
    public void DropOutdatedWorldAssets(IReadOnlySet<WorldAssetKey> failed)
    {
        if (worldOutdated.Count > 0)
            foreach (WorldAssetKey key in worldOutdated.Where(failed.Contains).ToArray())
                RemoveWorldAsset(key);
    }

    /// <summary>Lets go of every asset: another world, or none.</summary>
    public void ClearWorld()
    {
        CancelWorldUpload();
        worldFades.Clear();
        worldFadingOut.Clear();
        foreach (WorldAssetKey key in worldAssets.Keys.ToArray())
            RemoveWorldAsset(key);
        worldLeft.Clear();
        worldLeftNext = 0;
        worldSelection = new WorldSelection([], []);
        // Another world, or none: what the session moved goes with it.
        worldMoves.Clear();
        worldTwinMoves.Clear();
        worldMovedAssets.Clear();
        WorldMovesRevision++;
        worldCull.Moves = null;
        worldCull.Update([]);
        worldCovered.Clear();
        ForgetOcclusion();
        localLights = [];
        localShadows.Clear();
        listedAssets.Clear();
        worldBlendedDraws.Clear();
        worldWaterDraws.Clear();
        worldRiverFoamDraws.Clear();
        worldShoreFoamDraws.Clear();
        worldCopyPages?.Clear();
        WorldWind = ClothWind.Heading * ClothWind.Breeze;
        worldPicks = [];
        WorldDrawnCount = 0;
        worldNodeAssetsDirty = worldSourcesDirty = worldVisibilityDirty = true;
        foreach (WorldBufferPages? pages in new[] { worldVertexPages, worldIndexPages, worldStoragePages, worldUniformPages })
            pages?.Clear();
        ShowWorldPasses(null);
    }

    /// <summary>The material groups an asset up draws with, and whether each samples with the surface sampler now.</summary>
    internal IEnumerable<(BindGroup Group, bool Current)> WorldMaterialGroups(WorldAssetKey key) =>
        worldAssets.TryGetValue(key, out WorldGpuAsset? asset)
            ? asset.Meshes.Select(mesh => (mesh.Material, groupMakings.TryGetValue(mesh.Material, out GroupMaking? making)
                && making.Entries.Any(entry => ReferenceEquals(entry.Sampler, surfaceSampler))))
            : [];

    // The world's material groups made again with another surface sampler (a change of anisotropy), each once, and the
    // draws that bind them written again; what's on its way up makes its groups once it's up, with the new one.
    private void ResampleWorldGroups(Sampler from, Sampler to)
    {
        var made = new Dictionary<BindGroup, BindGroup>(ReferenceEqualityComparer.Instance);
        foreach (WorldGpuAsset asset in worldAssets.Values)
        {
            bool changed = false;
            for (int i = 0; i < asset.Meshes.Count; i++)
            {
                WorldMesh mesh = asset.Meshes[i];
                if (!made.TryGetValue(mesh.Material, out BindGroup? group))
                    made[mesh.Material] = group = Resampled(mesh.Material, from, to);
                if (ReferenceEquals(group, mesh.Material))
                    continue;
                asset.Meshes[i] = mesh with { Material = group };
                changed = true;
            }
            if (changed)
                ForgetWorldDraws(asset);
        }
        foreach (var (group, resampled) in made)
            if (!ReferenceEquals(group, resampled))
                group.Dispose();
        // The blended surfaces' draws, listed with their groups, are listed again.
        worldVisibilityDirty = true;
    }

    private void RemoveWorldAsset(WorldAssetKey key)
    {
        if (!worldAssets.Remove(key, out WorldGpuAsset? asset))
            return;
        worldOutdated.Remove(key);
        WorldResidentRevision++;
        WorldReadyRevision++;
        // One with no rows in the coverage drawn, and in no view's lists, changes nothing that's drawn: letting go of
        // the assets left behind doesn't have every frame they go in cull the world again.
        if (asset.Slots.Count > 0 || asset.Listed)
        {
            worldNodeAssetsDirty = worldSourcesDirty = worldVisibilityDirty = true;
            listedAssets.Remove(asset);
        }
        ReleaseWorldMemory(asset.MemoryCost);
        ForgetCopies(asset);
        // Its groups' descriptors go back with it: left to the finalizers, which wait for a collection, a long flight
        // used up every one the GPU has.
        asset.SourceGroup?.Dispose();
        asset.SourceGroup = null;
        foreach (WorldMesh mesh in asset.Meshes)
            mesh.Material.Dispose();
        // Its ranges of the pages go back now.
        FreeSlice(VertexPages, asset.Vertices);
        FreeSlice(IndexPages, asset.Indices);
        FreeSlice(StoragePages, asset.SourceInstances);
        FreeSlice(VertexPages, asset.Instances);
        FreeSlice(VertexPages, asset.ShadowInstances);
        foreach (WorldSlice uniforms in asset.Meshes.Select(mesh => mesh.Uniforms).Distinct())
            UniformPages.Free(uniforms);
        foreach (object id in asset.Textures)
            if (worldTextures.TryGetValue(id, out WorldTexture? texture) && --texture.Users <= 0)
            {
                // The asset on its way up counted on it being there, and didn't put it up itself: it's kept for it.
                // Destroyed now, that asset would be drawn without it for as long as it's up.
                if (pendingWorld is { } pending && pending.Ids.Contains(id))
                    pending.Adopted.Add(id);
                else
                    ForgetWorldTexture(id);
            }
    }
    private static void FreeSlice(WorldBufferPages pages, WorldSlice? slice)
    {
        if (slice is { } range)
            pages.Free(range);
    }

    private static void SetSlice(RenderPassEncoder pass, uint slot, WorldSlice slice) => pass.SetVertexBuffer(slot, slice.Buffer, slice.Offset, slice.Size);

    private static void SetIndexSlice(RenderPassEncoder pass, WorldSlice slice) => pass.SetIndexBuffer(slice.Buffer, IndexFormat.Uint32, slice.Offset, slice.Size);

    // A texture no asset binds any more, off the GPU.
    private void ForgetWorldTexture(object id)
    {
        if (worldTextures.Remove(id, out WorldTexture? texture))
            texture.Gpu?.Destroy();
    }

    // An asset's textures, as the material groups look them up, while its groups are made: the objects it read stand
    // for the textures up by what they are, and are let go after.
    private void LendWorldTextures(WorldAsset asset, IEnumerable<DictionaryTexture> read)
    {
        foreach (DictionaryTexture texture in read)
        {
            WorldTexture? up = worldTextures.GetValueOrDefault(asset.TextureId(texture));
            textures[texture] = up?.View;
            if (up?.Gpu is { } gpu)
                uploadedOf[texture] = gpu;
            if (up?.Srgb is { } srgb)
                srgbViews[texture] = srgb;
        }
    }

    private void ReturnWorldTextures(WorldAsset asset, IEnumerable<DictionaryTexture> read)
    {
        foreach (DictionaryTexture texture in read)
        {
            // An sRGB view made meanwhile (RDR2's colour slots) stays with the texture.
            if (srgbViews.Remove(texture, out TextureView? srgb) && worldTextures.GetValueOrDefault(asset.TextureId(texture)) is { Srgb: null } up)
                up.Srgb = srgb;
            textures.Remove(texture);
            uploadedOf.Remove(texture);
        }
    }

    // The covered placements' matrices into each asset's storage, when the coverage or the assets changed. Each covered
    // node keeps its rows while it stays covered: a node coming in takes a gap one going left, or rows at the end, and
    // only its rows, and those whose fade changed, are written and uploaded. An asset with a city's placements of one
    // tree or rock no longer rewrites all of them when one joins or leaves. Its storage is laid out again, without gaps,
    // once they are half of it.
    private void UpdateWorldSources()
    {
        WorldCullSet set = worldCull;
        if (worldNodeRow.Length < set.Nodes.Length)
            worldNodeRow = new int[set.Nodes.Length];
        foreach (WorldGpuAsset asset in worldAssets.Values)
            asset.NextNodes.Clear();
        for (int n = 0; n < set.Nodes.Length; n++)
            if (worldAssets.TryGetValue(set.Nodes[n].Asset, out WorldGpuAsset? asset))
                asset.NextNodes.Add(n);
        long seen = ++worldSourceUpdates;
        foreach (WorldGpuAsset asset in worldAssets.Values)
        {
            // The same nodes in the same order, written with the fades as they are: only the nodes are mapped again.
            if (asset.SourceRevision >= 0 && !asset.FadeChanged && SameNodes(asset))
            {
                for (int k = 0; k < asset.NextNodes.Count; k++)
                    worldNodeRow[asset.NextNodes[k]] = asset.SourceFirsts[k];
                continue;
            }
            worldSourceRanges.Clear();
            // Half of it gaps: laid out again from the start.
            if (asset.SourceRows > 64 && asset.SourceRows > 2 * asset.LiveSources)
            {
                asset.Slots.Clear();
                asset.Gaps.Clear();
                asset.Placements.Clear();
                asset.Sources.Truncate(0);
                asset.SourceRows = asset.LiveSources = asset.ReflectedSources = 0;
            }
            // Those still covered stay, their rows written again only for a fade that changed; the others come in.
            worldAddedNodes.Clear();
            foreach (int n in asset.NextNodes)
            {
                WorldLodNode node = set.Nodes[n];
                ref WorldSourceSlot slot = ref CollectionsMarshal.GetValueRefOrNullRef(asset.Slots, node);
                if (Unsafe.IsNullRef(ref slot))
                {
                    worldAddedNodes.Add(n);
                    continue;
                }
                slot.Seen = seen;
                var fade = worldFades.GetValueOrDefault(node);
                if (slot.Fade != fade)
                {
                    slot.Fade = fade;
                    WorldCullSet.PreparedNode block = set.Blocks[n];
                    for (int i = 0; i < slot.Count; i++)
                        asset.Sources.Set(slot.First + i, block.World[i], WithWorldFade(block.Normal[i], node));
                    worldSourceRanges.Add((slot.First, slot.Count));
                }
            }
            // Those no longer covered leave their rows as a gap.
            if (asset.Slots.Count > asset.NextNodes.Count - worldAddedNodes.Count)
            {
                worldRemovedNodes.Clear();
                foreach (var (node, slot) in asset.Slots)
                    if (slot.Seen != seen)
                        worldRemovedNodes.Add(node);
                foreach (WorldLodNode node in worldRemovedNodes)
                {
                    asset.Slots.Remove(node, out WorldSourceSlot slot);
                    asset.LiveSources -= slot.Count;
                    asset.ReflectedSources -= slot.Reflected;
                    for (int i = 0; i < slot.Count; i++)
                        asset.Placements[slot.First + i] = (null!, -1);
                    if (slot.Count > 0)
                        asset.Gaps.Add((slot.First, slot.Count));
                }
            }
            foreach (int n in worldAddedNodes)
            {
                WorldLodNode node = set.Nodes[n];
                WorldCullSet.PreparedNode block = set.Blocks[n];
                int first = TakeGap(asset, block.Count);
                var fade = worldFades.GetValueOrDefault(node);
                asset.Slots.Add(node, new WorldSourceSlot { First = first, Count = block.Count, Reflected = block.Reflected, Fade = fade, Seen = seen });
                asset.Sources.Reserve(first + block.Count);
                asset.Placements.EnsureCapacity(first + block.Count);
                while (asset.Placements.Count < first + block.Count)
                    asset.Placements.Add((null!, -1));
                for (int i = 0; i < block.Count; i++)
                {
                    asset.Sources.Set(first + i, block.World[i], WithWorldFade(block.Normal[i], node));
                    asset.Placements[first + i] = (node, block.Index[i]);
                }
                asset.LiveSources += block.Count;
                asset.ReflectedSources += block.Reflected;
                if (block.Count > 0)
                    worldSourceRanges.Add((first, block.Count));
            }
            // The nodes mapped to their rows, and the order kept for the next update.
            asset.SourceNodes.Clear();
            asset.SourceFirsts.Clear();
            foreach (int n in asset.NextNodes)
            {
                WorldLodNode node = set.Nodes[n];
                int first = asset.Slots[node].First;
                asset.SourceNodes.Add(node);
                asset.SourceFirsts.Add(first);
                worldNodeRow[n] = first;
            }
            int count = asset.SourceRows;
            bool replaced = count > asset.Capacity;
            if (replaced)
            {
                int capacity = Math.Max(16, count);
                ForgetWorldDraws(asset);
                FreeSlice(StoragePages, asset.SourceInstances);
                FreeSlice(VertexPages, asset.Instances);
                SetInstanceCharge(asset, capacity, asset.ShadowCapacity);
                asset.Data.Reserve(capacity);
                WorldSlice sources = StoragePages.Allocate((ulong)capacity * 128);
                asset.SourceInstances = sources;
                asset.SourceGroup?.Dispose();
                asset.SourceGroup = device.CreateBindGroup(new BindGroupDescriptor
                {
                    Layout = worldInstanceLayout!,
                    Entries =
                    [
                        new BindGroupEntry { Binding = 0, Buffer = sources.Buffer, Offset = sources.Offset, Size = sources.Size },
                    ],
                });
                asset.Instances = VertexPages.Allocate((ulong)capacity * 4);
                asset.Data.Unwritten();
                asset.Rewrite = true;
                worldVisibilityDirty = true;
                // New storage holds nothing yet: all of it goes up.
                worldSourceRanges.Clear();
                if (count > 0)
                    worldSourceRanges.Add((0, count));
            }
            // Only the rows written, a run of adjacent ones at a time.
            worldSourceRanges.Sort();
            for (int r = 0; r < worldSourceRanges.Count;)
            {
                var (first, length) = worldSourceRanges[r++];
                while (r < worldSourceRanges.Count && worldSourceRanges[r].First <= first + length)
                {
                    length = Math.Max(length, worldSourceRanges[r].First + worldSourceRanges[r].Count - first);
                    r++;
                }
                queue.WriteBuffer(asset.SourceInstances!.Value.Buffer, asset.SourceInstances.Value.Offset + (ulong)first * 128,
                    (ReadOnlySpan<Matrix4x4>)asset.Sources.Matrices.AsSpan(first * 2, length * 2));
            }
            bool reflected = asset.ReflectedSources > 0;
            if (asset.Reflected != reflected)
            {
                asset.Reflected = reflected;
                ForgetWorldDraws(asset);
            }
            asset.FadeChanged = false;
            asset.SourceRevision = ++worldSourceBuilds;
        }
        worldSourcesDirty = false;

        // Whether an asset's nodes this time are the ones its storage holds, in its order.
        bool SameNodes(WorldGpuAsset asset)
        {
            if (asset.NextNodes.Count != asset.SourceNodes.Count)
                return false;
            for (int i = 0; i < asset.NextNodes.Count; i++)
                if (!ReferenceEquals(set.Nodes[asset.NextNodes[i]], asset.SourceNodes[i]))
                    return false;
            return true;
        }
    }

    /// <summary>An uploaded asset's rows in use, gaps included, and those live; for tests.</summary>
    internal (int Rows, int Live) WorldSourceRows(WorldAssetKey key) =>
        worldAssets.TryGetValue(key, out WorldGpuAsset? asset) ? (asset.SourceRows, asset.LiveSources) : default;

    /// <summary>
    /// How many of an uploaded asset's placements the camera drew at a level of detail last time they were culled, and
    /// how many the cascades culled then cast at it; for tests.
    /// </summary>
    internal (int View, int Cast) WorldPlacementsAt(WorldAssetKey key, int level)
    {
        if (!worldAssets.TryGetValue(key, out WorldGpuAsset? asset))
            return default;
        int cast = 0;
        for (int c = 0; c < WorldShadowCascades.Count; c++)
            cast += asset.ShadowCount[c * WorldAsset.Lods + level];
        return (asset.LodCount[level], cast);
    }

    /// <summary>The row a covered node's first placement is in, and its normal matrix there; for tests.</summary>
    internal (int Row, Matrix4x4 Normal) WorldSourceRow(WorldLodNode node)
    {
        WorldGpuAsset asset = worldAssets[node.Asset];
        int row = asset.Slots[node].First;
        return (row, asset.Sources.Matrices[row * 2 + 1]);
    }

    /// <summary>
    /// Whether every covered placement's entry reads its own world matrix from its asset's storage, and its rows name
    /// it; for tests.
    /// </summary>
    internal bool WorldSourcesMatchCoverage()
    {
        WorldCullSet set = worldCull;
        for (int n = 0; n < set.Nodes.Length; n++)
        {
            if (!worldAssets.TryGetValue(set.Nodes[n].Asset, out WorldGpuAsset? asset))
                continue;
            WorldCullSet.PreparedNode block = set.Blocks[n];
            for (int i = 0; i < block.Count; i++)
            {
                uint row = (uint)(worldNodeRow[n] + i);
                if (asset.Sources.Matrices[row * 2] != block.World[i] || !ReferenceEquals(asset.Placements[(int)row].Node, set.Nodes[n]))
                    return false;
            }
        }
        return true;
    }

    // Rows for a node coming in: the first gap it fits, what it leaves of it kept, or rows at the end.
    private static int TakeGap(WorldGpuAsset asset, int count)
    {
        if (count == 0)
            return 0;
        for (int g = 0; g < asset.Gaps.Count; g++)
        {
            var (first, length) = asset.Gaps[g];
            if (length < count)
                continue;
            if (length == count)
                asset.Gaps.RemoveAt(g);
            else
                asset.Gaps[g] = (first + count, length - count);
            return first;
        }
        int end = asset.SourceRows;
        asset.SourceRows += count;
        return end;
    }

    // Scratch for the updates above.
    private readonly List<(int First, int Count)> worldSourceRanges = [];
    private readonly List<int> worldAddedNodes = [];
    private readonly List<WorldLodNode> worldRemovedNodes = [];
    private long worldSourceUpdates;

    // An asset's charge with its placements' storage at these capacities.
    private void SetInstanceCharge(WorldGpuAsset asset, int capacity, int shadowCapacity)
    {
        long before = InstanceBytes(asset);
        asset.Capacity = capacity;
        asset.ShadowCapacity = shadowCapacity;
        long change = InstanceBytes(asset) - before;
        if (change == 0)
            return;
        WorldMemoryRevision++;
        worldOwnedBytes += change;
        asset.MemoryCost = new WorldMemoryCost(asset.MemoryCost.OwnedBytes + change, asset.MemoryCost.Shared);
    }

    private readonly WorldNearFirst nearFirst = new();

    // How many bands of the view the depth of the last frames is carried over in (WorldOcclusion).
    private const int HidingBands = 4;

    // About how many placements a core takes at a time: few, as those in view, which take longest, are mostly together.
    private const int CameraRun = 8192, MostCameraRuns = 64;

    // What each run has in view, put together in order.
    private List<int>[] cameraRuns = [];

    // The placements the camera sees: the nodes in runs of about as many placements each, across the cores.
    private void CullToCamera(Vector3 eye, CameraFrustum frustum, WorldOcclusion? hidden)
    {
        WorldCullSet set = worldCull;
        int count = set.Nodes.Length, entries = count == 0 ? 0 : set.First[count - 1] + set.Count[count - 1];
        int runs = Math.Clamp(entries / CameraRun, 1, MostCameraRuns);
        if (cameraRuns.Length < runs)
            cameraRuns = [.. cameraRuns, .. Enumerable.Range(0, runs - cameraRuns.Length).Select(_ => new List<int>())];
        List<int> visible = worldVisible[0];
        visible.Clear();
        QuietWait.For(runs, run =>
        {
            List<int> output = run == 0 ? visible : cameraRuns[run];
            output.Clear();
            for (int n = NodeAt(run), end = NodeAt(run + 1); n < end; n++)
            {
                if (worldNodeAsset[n] is not { Capacity: > 0 } || set.Count[n] == 0)
                    continue;
                if (worldNodeSpread[n] > 0)
                    WorldCulling.Camera(set, n, worldNodeSpread[n], eye, frustum, output, hidden);
                else if (frustum.IsVisible(set.Center[n], set.Radius[n]))
                    WorldCulling.Camera(set, set.First[n], set.Count[n], eye, frustum, output, hidden);
            }
        });
        for (int run = 1; run < runs; run++)
            visible.AddRange(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(cameraRuns[run]));

        // The first node of a run: the first to start at or past its share of the placements.
        int NodeAt(int run)
        {
            if (run == runs)
                return count;
            int share = (int)((long)entries * run / runs), low = 0, high = count;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (set.First[middle] < share)
                    low = middle + 1;
                else
                    high = middle;
            }
            return low;
        }
    }

    // Which covered placements the camera and each due cascade see, by asset and level of detail: only when the view,
    // the coverage, the assets or the cascades changed.
    private void UpdateWorldVisibility(ShadowCascade[] cascades, bool shadows)
    {
        EndWorldFades();
        if (worldSourcesDirty)
            UpdateWorldSources();
        Vector3 eye = Camera.Eye, forward = Camera.Forward;
        var view = (eye, forward, Camera.TanHalf, width, height, key.Direction, shadows);
        bool rest = !worldVisibilityDirty && worldView == view;
        // A cascade due without its casters' lists forces an update that culls it.
        for (int c = 0; c < WorldShadowCascades.Count; c++)
            if (shadows && shadowRenderNow[c] && !cascadeListsValid[c])
                worldVisibilityDirty = true;
        ReadOcclusionDepth();
        if (!worldVisibilityDirty && worldView == view)
        {
            if (!OcclusionSettles)
                return;
        }
        else
            hidingUpdate++;
        worldView = view;
        worldVisibilityDirty = false;
        WorldCullSet set = worldCull;
        // Which uploaded asset each covered node draws: that changes with the coverage and the uploads, not the view.
        if (worldNodeAssetsDirty)
        {
            if (worldNodeAsset.Length < set.Nodes.Length)
            {
                worldNodeAsset = new WorldGpuAsset?[set.Nodes.Length];
                worldNodeCasts = new bool[set.Nodes.Length];
                worldNodeSpread = new float[set.Nodes.Length];
            }
            worldNodesMoving.Clear();
            for (int n = 0; n < set.Nodes.Length; n++)
            {
                WorldGpuAsset? resident = worldAssets.GetValueOrDefault(set.Nodes[n].Asset);
                worldNodeAsset[n] = resident;
                worldNodeCasts[n] = resident is { CastsShadows: true };
                worldNodeSpread[n] = resident?.Spread ?? 0;
                if (resident is { CastsShadows: true, MovesFor: > 0 })
                    worldNodesMoving.Add(n);
            }
            // Past the coverage's nodes, a bigger coverage's assets would stay in memory through this array once let go.
            Array.Clear(worldNodeAsset, set.Nodes.Length, worldNodeAsset.Length - set.Nodes.Length);
            worldNodeAssetsDirty = false;
            worldCastersRevision++;
        }
        var frustum = new CameraFrustum(eye, forward, Camera.TanHalf, Aspect);
        // Each cascade is a volume of its own, culled at once. Casters are culled against
        // their cascade's light volume, not the camera: what's behind or beside the view still shadows what's in it.
        // Only the cascades rendered this frame are culled; the others hold no lists until they're due again, unless the
        // view is at rest: theirs are as good as they were. What moves is listed for them all.
        int casting = shadows ? cascades.Length : 0;
        for (int c = 0; c < WorldShadowCascades.Count; c++)
            cascadeListsValid[c] = shadows && (shadowRenderNow[c] || rest && cascadeListsValid[c]);
        // What the last frames' depth says is hidden from here is worked out beside them, a band of the view at a time.
        bool occluding = OcclusionCulling && hidingHeld >= 0;
        int bands = occluding && hiding.Begin(OcclusionViewNow) ? HidingBands : 0;
        QuietWait.For(bands + casting, job =>
        {
            if (job < bands)
            {
                hiding.Carry(job, bands);
                return;
            }
            int c = job - bands;
            List<int> output = worldVisible[1 + c];
            output.Clear();
            if (!cascadeListsValid[c])
            {
                foreach (int n in worldNodesMoving)
                    Cast(n, cascades[c]);
                return;
            }
            for (int n = 0; n < set.Nodes.Length; n++)
                if (worldNodeAsset[n] is not null)
                    Cast(n, cascades[c]);

            void Cast(int n, ShadowCascade cascade)
            {
                // What's fading out casts no longer: the models replacing it do.
                if (worldNodeCasts[n] && worldNodeAsset[n]!.Capacity > 0 && set.Count[n] > 0 && cascade.Intersects(set.Center[n] - eye, set.Radius[n]) && !worldFadingOut.ContainsKey(set.Nodes[n]))
                    WorldCulling.Cascade(set, set.First[n], set.Count[n], eye, cascade, output);
            }
        });
        if (occluding)
            hiding.Finish();
        hidingCulledWith = occluding ? hidingHeld : -1;
        CullToCamera(eye, frustum, occluding ? hiding : null);
        nearFirst.Order(set, worldVisible[0], eye);
        // Only the assets listed last time hold ranges.
        foreach (WorldGpuAsset asset in listedAssets)
        {
            asset.Data.Begin();
            asset.ShadowData.Begin();
            asset.Listed = false;
            Array.Clear(asset.LodStart);
            Array.Clear(asset.LodCount);
            Array.Clear(asset.ShadowStart);
            Array.Clear(asset.ShadowCount);
        }
        listedAssets.Clear();
        clothCopiesListed = motionCopiesListed = 0;
        Gather(worldVisible[0], -1);
        if (shadows)
            for (int c = 0; c < cascades.Length; c++)
                Gather(worldVisible[1 + c], c);
        int drawn = 0;
        worldBlendedDraws.Clear();
        worldWaterDraws.Clear();
        worldRiverFoamDraws.Clear();
        worldShoreFoamDraws.Clear();
        foreach (WorldGpuAsset asset in listedAssets)
        {
            if ((asset.Data.Changed || asset.Rewrite) && asset.Data.Count > 0)
            {
                queue.WriteBuffer(asset.Instances!.Value.Buffer, asset.Instances.Value.Offset, (ReadOnlySpan<uint>)asset.Data.Values.AsSpan(0, asset.Data.Count));
                asset.Data.Written();
                asset.Rewrite = false;
            }
            if (asset.ShadowData.Count > asset.ShadowCapacity)
            {
                // Each cascade lists a covered placement once at most: room for the whole coverage in every cascade
                // keeps turning the camera from growing many assets at once.
                FreeSlice(VertexPages, asset.ShadowInstances);
                SetInstanceCharge(asset, asset.Capacity, Math.Max(16, Math.Max(asset.ShadowData.Count, asset.Capacity * WorldShadowCascades.Count)));
                asset.ShadowInstances = VertexPages.Allocate((ulong)asset.ShadowCapacity * 4);
                asset.Draws = null;
                asset.ShadowData.Unwritten();
                asset.RewriteShadow = true;
            }
            if ((asset.ShadowData.Changed || asset.RewriteShadow) && asset.ShadowData.Count > 0)
            {
                queue.WriteBuffer(asset.ShadowInstances!.Value.Buffer, asset.ShadowInstances.Value.Offset, (ReadOnlySpan<uint>)asset.ShadowData.Values.AsSpan(0, asset.ShadowData.Count));
                asset.ShadowData.Written();
                asset.RewriteShadow = false;
            }
            drawn += asset.Data.Count;
            // Each blended surface once per placement in view, to be sorted by its distance.
            foreach (WorldMesh mesh in asset.Meshes)
                if (mesh.Blended)
                    for (int i = asset.LodStart[mesh.Level], end = i + asset.LodCount[mesh.Level]; i < end; i++)
                    {
                        Vector3 center = Vector3.Transform(mesh.Part.Center, asset.Sources.Matrices[asset.Data.Values[i] * 2]);
                        (mesh.OnGround ? worldShoreFoamDraws : mesh.OverWater ? worldRiverFoamDraws : mesh.Water ? worldWaterDraws : worldBlendedDraws).Add(
                            new WorldBlendedDraw(asset, mesh, (uint)i, Vector3.DistanceSquared(center, eye)));
                    }
        }
        worldBlendedDraws.Sort(static (a, b) => b.Distance.CompareTo(a.Distance));
        worldWaterDraws.Sort(static (a, b) => b.Distance.CompareTo(a.Distance));
        worldRiverFoamDraws.Sort(static (a, b) => b.Distance.CompareTo(a.Distance));
        worldShoreFoamDraws.Sort(static (a, b) => b.Distance.CompareTo(a.Distance));
        WorldDrawnCount = drawn;
        ListWorldDraws();

        // Buckets a volume's entries by level of detail and puts them after each touched asset's camera list (cascade
        // -1) or shadow list.
        void Gather(List<int> entries, int cascade)
        {
            gatheredAssets.Clear();
            // A batch's placements mostly follow one another: what they share is looked up once.
            int last = -1, firstRow = 0;
            float reach = 0;
            WorldGpuAsset shared = null!;
            foreach (int entry in entries)
            {
                int node = set.Node[entry];
                bool another = node != last;
                if (another)
                {
                    last = node;
                    shared = worldNodeAsset[node]!;
                    firstRow = worldNodeRow[node] - set.First[node];
                    reach = set.Nodes[node].LevelReach;
                }
                WorldGpuAsset asset = shared;
                uint row = (uint)(firstRow + entry);
                if (asset.Copies is not null)
                {
                    asset = Copied(asset, set.Nodes[node], set.Instance[entry], row, set.R[entry],
                        Vector3.Distance(new Vector3(set.X[entry], set.Y[entry], set.Z[entry]), eye), cascade >= 0);
                    another = true;
                }
                if (another && !asset.Gathered)
                {
                    asset.Gathered = true;
                    gatheredAssets.Add(asset);
                }
                if (another && !asset.Listed)
                {
                    asset.Listed = true;
                    listedAssets.Add(asset);
                }
                float x = set.X[entry] - eye.X, y = set.Y[entry] - eye.Y, z = set.Z[entry] - eye.Z;
                float distance2 = x * x + y * y + z * z;
                // A cascade's casters at the level the shadow takes, which isn't always the one in view.
                asset.Buckets[cascade < 0 ? asset.Level(distance2, reach) : asset.ShadowLevel(distance2, reach)].Add(row);
            }
            foreach (WorldGpuAsset asset in gatheredAssets)
            {
                asset.Gathered = false;
                if (cascade < 0)
                    Flush(asset, asset.Data, asset.LodStart, asset.LodCount, 0);
                else
                    Flush(asset, asset.ShadowData, asset.ShadowStart, asset.ShadowCount, cascade * WorldAsset.Lods);
            }
            // Not held until the next view: an asset let go meanwhile would stay in memory through this list.
            gatheredAssets.Clear();
        }

        static void Flush(WorldGpuAsset asset, WorldInstanceIndices destination, int[] start, int[] count, int offset)
        {
            for (int level = 0; level < WorldAsset.Lods; level++)
            {
                WorldInstanceIndices bucket = asset.Buckets[level];
                start[offset + level] = destination.Count;
                count[offset + level] = bucket.Count;
                destination.Add(bucket.Values.AsSpan(0, bucket.Count));
                bucket.Begin();
            }
        }
    }
}
