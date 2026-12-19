using System.Buffers.Binary;
using System.Numerics;
using CommonFury.Numerics;
using DogsFury.Archives;
using DogsFury.Hashing;
using DogsFury.Models;
using DogsFury.Objects;
using DogsFury.Worlds;
using HikariHopper.Core;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;
using WorldEntity = DogsFury.Worlds.WorldEntity;

namespace HikariHopper.Games.WatchDogs;

/// <summary>Indexes the city's loading units, world-space batch meshes, terrain and roads.</summary>
internal sealed class WatchDogsWorldIndex(string root, int mapCount, WorldLodGraph lod, WatchDogsFiles files, WatchDogsNames names,
    List<BatchMaterial[]> variants)
    : WorldIndex(root, mapCount, lod)
{
    // The world loading units' magic, "BASE".
    private const uint UnitMagic = 0x42415345;

    private const string CacheVersion = "hh-watchdogs-world-16";

    // Where a model without level-of-detail distances is drawn up to.
    private const float DefaultReach = 300;

    // Keep the banks and roads under the skyline when the camera is high above the city.
    private const float GroundReach = 4300;

    // The key's extension distinguishes the wall layout from ordinary XBGs and the two road formats.
    private const byte ModelAsset = 2, TerrainAsset = 3, RoadAsset = 4, TreeAsset = 5, DetailedRoadAsset = 6, WallAsset = 7, RoofAsset = 8;

    // windy_city.game.xml's world descriptor: the grid's corner is WorldOffsetX/Y below the origin, and it counts 64 by
    // 80 cells of 64 m; a sector file covers 4 by 4 of them, numbered by its first.
    private static readonly Vector2 GridCorner = new(-2048, -2560);
    private const int GridColumns = 64, GridRows = 80;

    private readonly WatchDogsShaderFiles shared = new(files.Read);

    private readonly System.Collections.Concurrent.ConcurrentDictionary<uint, BuildingPalette[]> palettes = new();

    private BuildingPalette[] Palette(uint hash)
    {
        if (files.Read(hash) is not { } data)
            return [];
        try { return BuildingPalette.Read(data); }
        catch (InvalidDataException) { return []; }
    }

    public override bool LoadsConcurrently => true;

    public override GameModule Module => GameCatalog.Game(WatchDogsGame.Id)!.Module;

    public override WorldEnvironment CreateEnvironment() => new WatchDogsWorldEnvironment(shared.Environment);

    public override WorldAsset LoadAsset(WorldAssetKey key)
    {
        byte[] data = files.Read(key.Hash) ?? throw new FileNotFoundException($"Watch Dogs has no file {NameOf(key.Hash)}.");
        string name = names.TryGetPath(key.Hash, out string? path) ? Path.GetFileName(path) : $"{key.Hash:X8}";
        var shaders = shared.ForAsset();
        DrawableScene scene;
        float[] distances = [];
        try
        {
            switch (key.Extension)
            {
                case TreeAsset:
                    scene = WatchDogsScene.ReadTree(name, RealTreeFile.Read(data), files.Read, shaders);
                    break;
                case TerrainAsset:
                    int cell = (int)key.Member;
                    scene = WatchDogsScene.ReadTerrain(name, TerrainSector.Read(data), GridCorner + new Vector2(cell % GridColumns, cell / GridColumns) * 64,
                        $@"worlds\windy_city\generated\sdat\atlas{cell}_diffuse_high.xbt", shaders);
                    break;
                case DetailedRoadAsset:
                    scene = WatchDogsScene.ReadDetailedRoad(name, HighResolutionRoadFile.Read(data), files, shaders, path);
                    break;
                case RoadAsset:
                    var road = LowResolutionRoadFile.Read(data);
                    scene = WatchDogsScene.ReadRoad(name, road, [.. road.Materials.Select(material => names.TryGetPath(material, out string? named) ? named : null)],
                        files.Read, shaders);
                    break;
                default:
                    // These meshes carry road dirt and leaf litter on textured quads. Their materials
                    // often omit the descriptor's BlendingType even though the diffuse alpha is coverage.
                    bool decal = path?.Contains(@"\_decal\", StringComparison.OrdinalIgnoreCase) == true;
                    var palette = key.Extension is WallAsset or RoofAsset ? palettes.GetOrAdd(key.Member, Palette) : null;
                    var overrides = key.Extension == ModelAsset && key.Member != 0 ? variants[(int)key.Member - 1] : null;
                    scene = WatchDogsScene.Read(name, data, files.Read, out distances, shaders, decal, key.Extension == WallAsset,
                        palette, overrides, files.Read);
                    break;
            }
        }
        catch (InvalidDataException error)
        {
            throw new NotSupportedException($"{name} couldn't be read: {error.Message}", error);
        }
        if (key.Extension != ModelAsset)
            foreach (WatchDogsSurface surface in scene.Materials.OfType<WatchDogsSurface>())
                surface.Environment = shared.Environment;
        var known = new Dictionary<HikariHopper.Textures.DictionaryTexture, WorldTextureId>(ReferenceEqualityComparer.Instance);
        foreach (var (texturePath, texture) in shaders.Loaded)
            known[texture] = new WorldTextureId(0, FileHash.Compute(texturePath));
        Array.Resize(ref distances, WorldAsset.Lods);
        return new WorldAsset(key, scene, distances,
            WorldLightBones.Empty, texture => known.TryGetValue(texture, out WorldTextureId id) ? id : null);
    }

    public override Func<WorldLodNode, CancellationToken, WorldLodNode>? CreateGrass() => null;

    // The explorer's paths for the game's files aren't worked out yet.
    public override WorldFile? Locate(uint hash, byte extension) => null;

    public override string NameOf(uint hash) => names.TryGetPath(hash, out string? path) ? path : $"{hash:X8}";

    /// <summary>The index of the Watch Dogs game at <paramref name="root"/>: read from the cache, or made and cached.</summary>
    public static WatchDogsWorldIndex Build(string root, WatchDogsKeys keys, Action<WorldProgress> report, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        WatchDogsFiles files = WatchDogsFiles.ForGame(root);
        WatchDogsNames names = keys.Names;
        string fingerprint = GameWorld.Fingerprint(root, CacheVersion), cache = GameWorld.CachePath(root, "watchdogs-world");
        if (File.Exists(cache))
        {
            report(new WorldProgress("Reading the world from the cache", null));
            try
            {
                var (units, nodes, cachedVariants) = ReadCache(cache, fingerprint);
                report(new WorldProgress("Ready", 1));
                return new WatchDogsWorldIndex(root, units, new WorldLodGraph(nodes), files, names, cachedVariants);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or EndOfStreamException or ArgumentException
                or UnauthorizedAccessException)
            {
            }
        }
        var (unitCount, placed, variants) = Place(files, names, report, cancellation);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
            WriteCache(cache, fingerprint, unitCount, placed, variants);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }
        report(new WorldProgress("Ready", 1));
        return new WatchDogsWorldIndex(root, unitCount, new WorldLodGraph(placed), files, names, variants);
    }

    // A model's box and how far it's drawn, read once per model.
    private readonly record struct ModelExtent(Vector3 Min, Vector3 Max, float Reach);

    // Every placement of every world loading unit: the units are the archives' files that start with their magic (the
    // name lists name about two thirds of them), each entity numbered by its place in its unit.
    private static (int Units, List<WorldLodNode> Nodes, List<BatchMaterial[]> Variants) Place(WatchDogsFiles files, WatchDogsNames names, Action<WorldProgress> report,
        CancellationToken cancellation)
    {
        report(new WorldProgress("Finding the world's loading units", null));
        List<FatEntry> candidates = [.. files.Entries().Where(entry => entry.Size >= 8
            && (!names.TryGetPath(entry.NameHash, out string? path) || path.EndsWith(".data.fcb", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".xbg", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".cbatch", StringComparison.OrdinalIgnoreCase)))];
        var extents = new Dictionary<uint, ModelExtent?>();
        var byNode = new Dictionary<uint, HashSet<uint>>();
        var unresolved = new List<(WorldEntityId Id, Matrix4x4 Transform, GraphicReference Graphic)>();
        ModelExtent? Extent(uint hash, bool tree = false, byte[]? bytes = null)
        {
            if (extents.TryGetValue(hash, out ModelExtent? known))
                return known;
            ModelExtent? read = null;
            if ((bytes ?? files.Read(hash)) is { } data && (tree || WatchDogsScene.IsXbg(data)))
            {
                try
                {
                    if (tree)
                    {
                        RealTreeFile foliage = RealTreeFile.Read(data);
                        read = new ModelExtent(foliage.BoundsMin, foliage.BoundsMax, 200);
                    }
                    else
                    {
                        XbgFile model = XbgFile.Read(data);
                        foreach (string name in model.NodeNames)
                        {
                            uint key = NameHash.Compute(name);
                            if (!byNode.TryGetValue(key, out var models))
                                byNode[key] = models = [];
                            models.Add(hash);
                        }
                        float reach = model.Lods.Count > 0 ? model.Lods.Max(level => level.Distance) : 0;
                        read = new ModelExtent(model.BoundsMin, model.BoundsMax, reach > 0 ? reach : DefaultReach);
                    }
                }
                catch (InvalidDataException)
                {
                }
            }
            extents[hash] = read;
            return read;
        }

        var nodes = new List<WorldLodNode>();
        // The Digital Trips have their own scenery, including floating flowers over the streets in Psychedelic.
        bool InCity(uint model) => !names.TryGetPath(model, out string? path)
            || !(path.StartsWith(@"graphics\editor\", StringComparison.OrdinalIgnoreCase)
                || path.StartsWith(@"graphics\objects\_pills\", StringComparison.OrdinalIgnoreCase));

        // A model may have different finishes in different batches. Share an asset only for identical bindings.
        var variants = new List<BatchMaterial[]>();
        var variantIds = new Dictionary<BatchMaterial[], uint>(EqualityComparer<BatchMaterial[]>.Create(
            (a, b) => a.AsSpan().SequenceEqual(b), bindings =>
            {
                var hash = new HashCode();
                foreach (var binding in bindings)
                    hash.Add(binding);
                return hash.ToHashCode();
            }));
        uint Variant(BatchMaterial[] bindings)
        {
            if (bindings.Length == 0)
                return 0;
            if (!variantIds.TryGetValue(bindings, out uint id))
            {
                variants.Add(bindings);
                variantIds.Add(bindings, id = (uint)variants.Count);
            }
            return id;
        }

        var walls = new Dictionary<uint, int>();
        var facades = new Dictionary<uint, List<int>>();
        void Add(WorldEntityId id, Matrix4x4 transform, uint model, byte kind = ModelAsset, uint palette = 0)
        {
            if (!InCity(model))
                return;
            if (Extent(model) is not { } extent)
                return;
            Vector3 middle = (extent.Min + extent.Max) / 2;
            float radius = Vector3.Distance(extent.Min, extent.Max) / 2 * Scale(transform);
            if (kind == WallAsset)
                walls.Add(id.Map, nodes.Count);
            nodes.Add(new WorldLodNode(id, null, new WorldAssetKey(model, kind, palette), transform,
                Vector3.Transform(middle, transform), radius, extent.Reach, 0, 0));
        }

        int units = 0;
        for (int i = 0; i < candidates.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (i % 2000 == 0)
                report(new WorldProgress("Reading the world's loading units", (double)i / candidates.Count));
            uint unit = candidates[i].NameHash;
            if (extents.GetValueOrDefault(unit) is not null || files.Read(unit) is not { Length: >= 8 } data)
                continue;
            uint magic = BinaryPrimitives.ReadUInt32LittleEndian(data);
            if (magic == WatchDogsScene.Magic)
            {
                Extent(unit, bytes: data);
                continue;
            }
            if (magic == 0x42544348 && data.Length >= 12 && data[8] != (byte)BatchKind.Physics)
            {
                try
                {
                    BatchFile batch = BatchFile.Read(data);
                    if (batch.ReadBuildingTile() is { } tile)
                    {
                        var placement = Matrix4x4.CreateTranslation(tile.Origin);
                        Add(new WorldEntityId(unit, -2), placement, tile.Walls, WallAsset, tile.Palette);
                        Add(new WorldEntityId(unit, -1), placement, tile.Roofs, RoofAsset, tile.Palette);
                    }
                    List<int>? children = null;
                    if (batch.Kind == BatchKind.BuildingHighResolution)
                    {
                        uint compound = batch.ReadBuildingHeader().Compound;
                        if (!facades.TryGetValue(compound, out children))
                            facades.Add(compound, children = []);
                    }
                    int ordinal = 0;
                    foreach (BatchMeshGroup group in batch.ReadMeshGroups())
                    {
                        var groupId = new WorldEntityId(unit, ordinal++);
                        if (group.Instances.Length > 0 && InCity(group.Model) && Extent(group.Model, group.IsTree) is { } extent)
                        {
                            children?.Add(nodes.Count);
                            nodes.Add(PlaceGroup(groupId, group, extent, children is not null, Variant(group.Overrides)));
                        }
                    }
                }
                catch (InvalidDataException)
                {
                    // Other batches and the pre-merged building tiles can still be displayed.
                }
                continue;
            }
            if (magic != UnitMagic)
                continue;
            IReadOnlyList<WorldEntity> entities;
            try
            {
                entities = WorldEntity.ReadAll(WluFile.Read(data));
            }
            catch (InvalidDataException)
            {
                continue;
            }
            units++;
            for (int index = 0; index < entities.Count; index++)
            {
                WorldEntity entity = entities[index];
                if (entity.Transform is not { } transform)
                    continue;
                var id = new WorldEntityId(unit, index);
                if (entity.ClassName == "CBatchMeshEntity")
                    continue;
                if (entity.Model is { } model)
                    Add(id, transform, model);
                else if (entity.Archetype is not null && entity.Graphic is { NodeHashes.Count: > 0 } graphic)
                    unresolved.Add((id, transform, graphic));
            }
        }
        // Replace the walls only once the whole set of detailed pieces can draw. Roofs stay at both levels.
        foreach (var (compound, children) in facades)
        {
            if (children.Count == 0 || !walls.TryGetValue(compound, out int wall))
                continue;
            var parent = nodes[wall];
            nodes[wall] = parent with { ExpectedChildren = children.Count, ChildDistance = 220 };
            foreach (int child in children)
                nodes[child] = nodes[child] with { Parent = parent.Id, Distance = parent.Distance };
        }

        // The archetype definitions are absent. Infer a static model only when all node names and both
        // local bounds agree with exactly one installed XBG. Never substitute a guess for a direct reference.
        foreach (var (id, transform, graphic) in unresolved)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!byNode.TryGetValue(graphic.NodeHashes[0], out var candidatesByName))
                continue;
            uint? match = null;
            foreach (uint candidate in candidatesByName)
            {
                if (extents[candidate] is not { } extent)
                    continue;
                float error = Vector3.Distance(graphic.Min, extent.Min) + Vector3.Distance(graphic.Max, extent.Max);
                if (!float.IsFinite(error) || error > .01f
                    || !graphic.NodeHashes.All(hash => byNode.TryGetValue(hash, out var set) && set.Contains(candidate)))
                    continue;
                if (match.HasValue)
                {
                    match = null;
                    break;
                }
                match = candidate;
            }
            if (match.HasValue)
                Add(id, transform, match.Value);
        }
        PlaceGround(files, names, nodes, report, cancellation);
        return (units, nodes, variants);
    }

    private static float Scale(Matrix4x4 transform) =>
        MathF.Max(new Vector3(transform.M11, transform.M12, transform.M13).Length(),
        MathF.Max(new Vector3(transform.M21, transform.M22, transform.M23).Length(), new Vector3(transform.M31, transform.M32, transform.M33).Length()));

    // Keep each source range together for instanced drawing. The packed translations already include the tile origin.
    private static WorldLodNode PlaceGroup(WorldEntityId id, BatchMeshGroup group, ModelExtent extent, bool building, uint variant)
    {
        Vector3 middle = (extent.Min + extent.Max) / 2;
        float radius = Vector3.Distance(extent.Min, extent.Max) / 2;
        Vector3 min = new(float.PositiveInfinity), max = new(float.NegativeInfinity);
        float largest = 0;
        var instances = new WorldInstance[group.Instances.Length];
        for (int i = 0; i < instances.Length; i++)
        {
            Matrix3x4 rows = group.Instances[i];
            Matrix4x4 transform = TransformMath.FromPackedBasis(rows);
            Vector3 center = Vector3.Transform(middle, transform);
            float size = radius * Scale(transform);
            instances[i] = new WorldInstance(rows, center, size);
            min = Vector3.Min(min, center);
            max = Vector3.Max(max, center);
            largest = MathF.Max(largest, size);
        }
        // Keep small props local. The merged tiles supply the distant skyline.
        float reach = building ? 450 : Math.Clamp(MathF.Min(extent.Reach, largest * 60), 40, 350);
        bool single = instances.Length == 1;
        return new WorldLodNode(id, null, new WorldAssetKey(group.Model, group.IsTree ? TreeAsset : ModelAsset, variant), single ? instances[0].Transform : Matrix4x4.Identity,
            (min + max) / 2, Vector3.Distance(min, max) / 2 + largest, reach, 0, 0)
        {
            Instances = single ? [] : instances,
            EntityFlags = !building && largest < 1 ? 2u : 0,
        };
    }

    // The terrain's sectors, found by their file names' numbers, and the road meshes, by the name lists; each is placed
    // where its world-space geometry is, as its own root.
    private static void PlaceGround(WatchDogsFiles files, WatchDogsNames names, List<WorldLodNode> nodes, Action<WorldProgress> report,
        CancellationToken cancellation)
    {
        report(new WorldProgress("Placing the terrain and the roads", null));
        for (int row = 0; row < GridRows; row += 4)
            for (int column = 0; column < GridColumns; column += 4)
            {
                int cell = row * GridColumns + column;
                uint hash = FileHash.Compute($@"worlds\windy_city\generated\sdat\sd{cell}.sdhr");
                if (!files.Contains(hash))
                    continue;
                // The ground lies within about 100 m of the city's streets (64 m up); the sector's box is a guess
                // within that, refined when it loads.
                Vector3 center = new(GridCorner + new Vector2(column + 2, row + 2) * 64, 64);
                nodes.Add(new WorldLodNode(new WorldEntityId(hash, 0), null, new WorldAssetKey(hash, TerrainAsset, (uint)cell), Matrix4x4.Identity,
                    center, 128 * MathF.Sqrt(2) + 100, GroundReach, 0, 0));
            }
        foreach (FatEntry entry in files.Entries())
        {
            cancellation.ThrowIfCancellationRequested();
            if (!names.TryGetPath(entry.NameHash, out string? path))
                continue;
            bool detailed = path.EndsWith(".hgfx", StringComparison.OrdinalIgnoreCase);
            if ((!detailed && !path.EndsWith(".lgfx", StringComparison.OrdinalIgnoreCase)) || files.Read(entry.NameHash) is not { } data)
                continue;
            Vector3 min, max;
            try
            {
                if (detailed)
                {
                    var road = HighResolutionRoadFile.Read(data);
                    (min, max) = WatchDogsScene.RoadBounds(road, files.RoadProfiles);
                    if (min.X > max.X)
                        continue;
                }
                else
                {
                    var road = LowResolutionRoadFile.Read(data);
                    if (road.VertexCount == 0)
                        continue;
                    (min, max) = (road.BoundsMin, road.BoundsMax);
                }
            }
            catch (InvalidDataException)
            {
                continue;
            }
            // Junction meshes, curbs and paint sit over the merged road bed.
            var key = new WorldAssetKey(entry.NameHash, detailed ? DetailedRoadAsset : RoadAsset);
            nodes.Add(new WorldLodNode(new WorldEntityId(entry.NameHash, 0), null, key, Matrix4x4.Identity,
                (min + max) / 2, Vector3.Distance(min, max) / 2, detailed ? 300 : GroundReach, 0, 0));
        }
    }

    private static void WriteCache(string path, string fingerprint, int units, List<WorldLodNode> nodes, List<BatchMaterial[]> variants)
    {
        string temporary = path + ".tmp";
        using (var writer = new BinaryWriter(File.Create(temporary)))
        {
            writer.Write(fingerprint);
            writer.Write(units);
            writer.Write(variants.Count);
            foreach (var bindings in variants)
            {
                writer.Write(bindings.Length);
                foreach (var binding in bindings)
                {
                    writer.Write(binding.Slot);
                    writer.Write(binding.FileHash);
                }
            }
            writer.Write(nodes.Count);
            foreach (WorldLodNode node in nodes)
            {
                writer.Write(node.Id.Map);
                writer.Write(node.Id.Index);
                writer.Write(node.Asset.Hash);
                writer.Write(node.Asset.Extension);
                writer.Write(node.Asset.Member);
                Matrix4x4 m = node.Transform;
                foreach (float value in (ReadOnlySpan<float>)[m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34,
                    m.M41, m.M42, m.M43, m.M44, node.Center.X, node.Center.Y, node.Center.Z, node.Radius, node.Distance])
                    writer.Write(value);
                writer.Write(node.ExpectedChildren);
                writer.Write(node.ChildDistance);
                writer.Write(node.Parent.HasValue);
                if (node.Parent is { } parent)
                {
                    writer.Write(parent.Map);
                    writer.Write(parent.Index);
                }
                writer.Write(node.EntityFlags);
                writer.Write(node.Instances.Count);
                foreach (WorldInstance instance in node.Instances)
                {
                    var (x, y, z) = instance.TransformRows;
                    foreach (float value in (ReadOnlySpan<float>)[x.X, x.Y, x.Z, x.W, y.X, y.Y, y.Z, y.W, z.X, z.Y, z.Z, z.W,
                        instance.Center.X, instance.Center.Y, instance.Center.Z, instance.Radius])
                        writer.Write(value);
                }
            }
        }
        File.Move(temporary, path, overwrite: true);
    }

    private static (int Units, List<WorldLodNode> Nodes, List<BatchMaterial[]> Variants) ReadCache(string path, string fingerprint)
    {
        using var reader = new BinaryReader(File.OpenRead(path));
        if (reader.ReadString() != fingerprint)
            throw new InvalidDataException("The cache was made from other archives.");
        int units = reader.ReadInt32(), variantCount = reader.ReadInt32();
        if (variantCount < 0 || variantCount > (reader.BaseStream.Length - reader.BaseStream.Position) / 12)
            throw new InvalidDataException("Invalid material variant count.");
        var variants = new List<BatchMaterial[]>(variantCount);
        for (int i = 0; i < variantCount; i++)
        {
            int size = reader.ReadInt32();
            if (size <= 0 || size > (reader.BaseStream.Length - reader.BaseStream.Position) / 8)
                throw new InvalidDataException("Invalid material binding count.");
            var bindings = new BatchMaterial[size];
            for (int j = 0; j < size; j++)
                bindings[j] = new(reader.ReadUInt32(), reader.ReadUInt32());
            variants.Add(bindings);
        }
        int count = reader.ReadInt32();
        const int recordBytes = 7 * sizeof(uint) + 2 * sizeof(byte) + 22 * sizeof(float);
        if (count < 0 || units < 0 || count > (reader.BaseStream.Length - reader.BaseStream.Position) / recordBytes)
            throw new InvalidDataException("The cache's count is out of range.");
        var nodes = new List<WorldLodNode>(count);
        Span<float> v = stackalloc float[21];
        for (int i = 0; i < count; i++)
        {
            uint map = reader.ReadUInt32();
            int index = reader.ReadInt32();
            uint asset = reader.ReadUInt32();
            byte extension = reader.ReadByte();
            uint member = reader.ReadUInt32();
            if (extension == ModelAsset && member > variantCount)
                throw new InvalidDataException("Invalid cached material variant.");
            for (int k = 0; k < v.Length; k++)
                v[k] = reader.ReadSingle();
            var transform = new Matrix4x4(v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8], v[9], v[10], v[11], v[12], v[13], v[14], v[15]);
            int children = reader.ReadInt32();
            float childDistance = reader.ReadSingle();
            WorldEntityId? parent = reader.ReadBoolean() ? new WorldEntityId(reader.ReadUInt32(), reader.ReadInt32()) : null;
            uint flags = reader.ReadUInt32();
            int length = reader.ReadInt32();
            if (length < 0 || length > (reader.BaseStream.Length - reader.BaseStream.Position) / (16 * sizeof(float)))
                throw new InvalidDataException("Invalid cached batch size.");
            WorldInstance[] instances = length == 0 ? [] : new WorldInstance[length];
            Vector4 Row() => new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            for (int j = 0; j < length; j++)
                instances[j] = new(new(Row(), Row(), Row()), new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()), reader.ReadSingle());
            nodes.Add(new WorldLodNode(new WorldEntityId(map, index), parent, new WorldAssetKey(asset, extension, member), transform, new Vector3(v[16], v[17], v[18]),
                v[19], v[20], childDistance, children) { EntityFlags = flags, Instances = instances });
        }
        return (units, nodes, variants);
    }
}
