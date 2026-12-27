using System.Collections.Concurrent;
using System.IO.Hashing;
using System.Numerics;
using System.Text;
using CommonFury.Numerics;
using CommonFury.Textures;
using HikariHopper.Core;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;
using HikariHopper.Textures;
using Witfury.Models;
using Witfury.Textures;
using Witfury.Worlds;
using WitnessWorldFile = Witfury.Worlds.WorldFile;
using WorldEntity = Witfury.Worlds.WorldEntity;
using WorldFile = HikariHopper.Core.WorldFile;

namespace HikariHopper.Games.Witness;

/// <summary>
/// The island: every entity of save.entities with a mesh, its clusters standing in for what they hold from afar, and its
/// grass. Read in a second or two, so nothing of it is cached.
/// </summary>
internal sealed class WitnessWorldIndex(string root, WorldLodGraph lod, WitnessFiles files, string[] meshes, WitnessWorldFile world,
    IReadOnlyList<WitnessPlacement> placements, IReadOnlyList<WitnessProbe> probes, IReadOnlyList<LocalLight> lights)
    : WorldIndex(root, 1, lod)
{
    private const uint Map = 1;

    private const byte MeshAssetKind = 1;

    // What the game never culls is drawn up to its far plane.
    private const float FarPlane = 1800;

    // How far a cluster shows what it holds, past its bounds; and how far small things are drawn, past theirs.
    private const float ClusterReach = 128, DetailReach = 96;

    // How far a mesh is at its most detailed unless its entity says, past its bounds.
    private const float DefaultLodDistance = 64;

    // Kept in the file but not in the game; and there only to hide what's behind it.
    private const uint Hidden = 0x8000, Occludes = 0x80000;

    private const uint NeverCulled = 0x1000 | 0x20000000;

    // Where a patch's first and last blades fade away: past the camera, and that much further.
    private const float GrassReach = 27, GrassFade = 49;

    // The streamer's own: which entities cast no shadows (RAGE's flag), and which are let go of first.
    private const uint CastsNothing = 0x00400000, LowPriority = 2;

    public override bool LoadsConcurrently => true;

    internal override bool IsCurrent
    {
        get
        {
            try { return files == WitnessFiles.ForGame(Root); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Let the background build report an inaccessible installation.
                return false;
            }
        }
    }

    public override GameModule Module => GameCatalog.Game(WitnessGame.Id)!.Module;

    public override WorldEnvironment CreateEnvironment() => new WitnessWorldEnvironment(files, placements, probes, lights);

    public override WorldAsset LoadAsset(WorldAssetKey key)
    {
        string name = meshes[(int)key.Hash];
        DrawableScene scene;
        MeshAsset mesh;
        try
        {
            mesh = MeshAsset.Read(files.Read(name) ?? throw new FileNotFoundException($"The Witness has no file {name}."));
            scene = WitnessScene.Read(name, mesh, files.Texture, WitnessScene.WorldLevels);
        }
        catch (InvalidDataException error)
        {
            throw new NotSupportedException($"{name} couldn't be read: {error.Message}", error);
        }
        var distances = new float[WorldAsset.Lods];
        distances[0] = DefaultLodDistance + mesh.Sphere.Radius;
        return new WorldAsset(key, scene, distances, WorldLightBones.Empty, IdOf);
    }

    // The game keeps every texture once, by its name.
    private static WorldTextureId? IdOf(DictionaryTexture texture)
    {
        ulong hash = XxHash3.HashToUInt64(Encoding.UTF8.GetBytes(texture.Name));
        return new WorldTextureId((uint)(hash >> 32), (uint)hash);
    }

    public override WorldFile? Locate(uint hash, byte extension) => files.Locate(NameOf(hash));

    public override string NameOf(uint hash) => hash < meshes.Length ? meshes[hash] : $"0x{hash:X8}";

    public override (string Name, string Source, WorldFile? Model, WorldFile? Map) PlacementFiles(WorldAssetKey asset, uint mapHash)
    {
        string name = NameOf(asset.Hash);
        return (Path.GetFileNameWithoutExtension(name), WitnessWorldFile.MainWorld, files.Locate(name), files.Locate(WitnessWorldFile.MainWorld));
    }

    public override string? PlacementDetail(WorldLodNode node) => world.Find(node.Id.Index) is { } entity
        ? $"{entity.Type.Replace('_', ' ').ToLowerInvariant()} {entity.Id}" : null;

    /// <summary>The island of the installation at <paramref name="root"/>.</summary>
    public static WitnessWorldIndex Build(string root, Action<WorldProgress> report, CancellationToken cancellation)
    {
        report(new WorldProgress("Reading the island", null));
        WitnessFiles files = WitnessFiles.ForGame(root);
        WitnessWorldFile world = WitnessWorldFile.Read(files.Read(WitnessWorldFile.MainWorld)
            ?? throw new FileNotFoundException($"The Witness has no file {WitnessWorldFile.MainWorld}."));
        cancellation.ThrowIfCancellationRequested();
        string[] meshes = [.. files.Names.Where(name => name.EndsWith(".mesh", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.OrdinalIgnoreCase)];
        var numbers = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < meshes.Length; i++)
            numbers[meshes[i]] = (uint)i;

        var clusters = new Dictionary<int, WorldEntity>();
        var details = new HashSet<int>();
        foreach (WorldEntity entity in world.Entities)
        {
            if (entity.Type != "Cluster")
                continue;
            details.UnionWith(entity.Integers("elements_detail"));
            if (numbers.ContainsKey(OwnMesh(entity)))
                foreach (int element in entity.Integers("elements_static"))
                    clusters.TryAdd(element, entity);
        }

        var nodes = new List<WorldLodNode>();
        var children = new Dictionary<int, int>();
        var placements = new List<WitnessPlacement>();
        var grass = new List<(WorldEntity Entity, uint Mesh)>();
        foreach (WorldEntity entity in world.Entities)
        {
            if (entity.Type is "Cluster" or "Terrain_Guide" or "Note" || entity.Type == "Slab" && entity.Text("material") is null || (entity.Flags & (Hidden | Occludes)) != 0 || IsHidden(entity, world) || MeshOf(entity, numbers) is not { } mesh)
                continue;
            if (entity.Type == "Grass_Chunk")
            {
                grass.Add((entity, mesh));
                continue;
            }
            WorldEntity? cluster = clusters.GetValueOrDefault(entity.Id);
            if (cluster is not null)
                children[cluster.Id] = children.GetValueOrDefault(cluster.Id) + 1;
            float radius = Math.Max(entity.BoundingRadius, .01f), lodDistance = entity.LodDistance >= 0 ? entity.LodDistance : DefaultLodDistance;
            bool culled = details.Contains(entity.Id) && (entity.Flags & NeverCulled) == 0;
            nodes.Add(new WorldLodNode(new(Map, entity.Id), cluster is null ? null : new WorldEntityId(Map, cluster.Id), new(mesh, MeshAssetKind),
                entity.Transform, Vector3.Transform(entity.BoundingCenter, entity.Transform), radius, culled ? DetailReach : FarPlane, 0, 0)
            {
                TintValue = Place(entity, world, files, placements),
                LevelReach = lodDistance + radius,
            });
        }
        foreach (WorldEntity cluster in world.Entities.Where(entity => children.ContainsKey(entity.Id)))
            nodes.Add(new WorldLodNode(new(Map, cluster.Id), null, new(numbers[OwnMesh(cluster)], MeshAssetKind), Matrix4x4.Identity,
                Vector3.Transform(cluster.BoundingCenter, cluster.Transform), Math.Max(cluster.BoundingRadius, .01f), FarPlane, ClusterReach, children[cluster.Id]));
        report(new WorldProgress("Reading the grass", null));
        nodes.AddRange(PlaceGrass(files, meshes, grass, cancellation));

        WitnessProbe[] probes = [.. world.Entities.Where(entity => entity.Type == "Light_Probe" && entity.Flag("filtered"))
            .Select(entity => new WitnessProbe(entity.Position, entity.Text("override_env_map") is { Length: > 0 } other ? other : $"save_{entity.Id}-probe"))
            .Where(probe => files.Contains(probe.Texture + ".texture"))];
        LocalLight[] lights = [.. world.Entities.Where(entity => entity.Type == "Light" && entity.Number("on_t") > 0 && entity.Number("intensity") > 0
            && entity.Number("radius") > 0).Select(LightOf)];
        report(new WorldProgress("Ready", 1));
        return new WitnessWorldIndex(root, new WorldLodGraph(nodes), files, meshes, world, placements, probes, lights);
    }

    // Whether a group it's in starts out hidden, as what the game's ending brings in does.
    private static bool IsHidden(WorldEntity entity, WitnessWorldFile world)
    {
        for (int depth = 0; depth < 32 && world.Find(entity.Integer("group_id")) is { } group; depth++, entity = group)
            if (group.Type == "Group" && !group.Flag("initial_group_visibility"))
                return true;
        return false;
    }

    private static string OwnMesh(WorldEntity entity) => $"save_{entity.Id}.mesh";

    // An entity's mesh: the one it names, or the one made for it.
    private static uint? MeshOf(WorldEntity entity, Dictionary<string, uint> numbers)
    {
        if (entity.Text("mesh_name") is { Length: > 0 } name)
        {
            if (numbers.TryGetValue(name + ".mesh", out uint named))
                return named;
            // A stand's name leaves out how many panels it carries.
            if (entity.Type == "Multipanel" && numbers.TryGetValue($"{name}{entity.Integers("subpanels").Length}.mesh", out named))
                return named;
        }
        return numbers.TryGetValue(OwnMesh(entity), out uint own) ? own : null;
    }

    // The record of what an entity adds to its mesh; nought for nothing.
    private static uint Place(WorldEntity entity, WitnessWorldFile world, WitnessFiles files, List<WitnessPlacement> placements)
    {
        string? lightmap = LightmapOf(entity, world, files);
        Vector4? colour = entity.Type switch
        {
            "Cloud" => entity.Vector4("color", Vector4.One) with { W = entity.Number("lit_t") * entity.Number("emissive_scale", 1) },
            "Lake" => new(entity.Vector3("pool_fog_color"), entity.Number("pool_fog_density")),
            "Power_Cable" => entity.Vector4("color", Vector4.One) with { W = 0 },
            // The puzzle on a panel is drawn by the game's code; what's behind it is the panel's own colour.
            "Machine_Panel" => entity.Vector4("background_region_color", Vector4.One) with { W = 0 },
            // A lamp's bulb shines as its light does.
            "Light" => new(entity.Vector3("color", Vector3.One), entity.Number("on_t") * entity.Number("intensity") * entity.Number("bulb_emissive_scale", 1)),
            _ => entity.Flag("color_override") ? entity.Vector4("color", Vector4.One) : null,
        };
        if (lightmap is null && colour is null)
            return 0;
        placements.Add(new WitnessPlacement(lightmap, colour));
        uint record = (uint)placements.Count;
        if (entity.Type == "Lake")
            placements.Add(new WitnessPlacement(null, null)
            {
                Values = (new(entity.Vector3("pool_refraction_tint"), entity.Number("pool_emissive_factor")),
                    new(entity.Number("pool_fresnel_reflectance"), entity.Number("pool_specular_factor"), entity.Number("pool_stillness"), 0)),
            });
        return record;
    }

    private static string? LightmapOf(WorldEntity entity, WitnessWorldFile world, WitnessFiles files) =>
        entity.Lightmaps is { States.Count: > 0 } table && LightmapAsset.NameOf(entity.Id, WitnessLightmaps.StateOf(table, world)) is var name && files.Contains(name)
            ? name : null;

    private static LocalLight LightOf(WorldEntity light)
    {
        Vector3 colour = light.Vector3("color", Vector3.One);
        colour = new(WitnessSettings.Linear(colour.X), WitnessSettings.Linear(colour.Y), WitnessSettings.Linear(colour.Z));
        float outer = Math.Clamp(light.Number("umbra", .8f), .05f, 1.5f), inner = Math.Max(0, outer - light.Number("penumbra", .2f));
        return new LocalLight(LocalLightType.Spot, light.Position, colour, light.Number("intensity") * light.Number("on_t"), light.Number("radius"),
            Vector3.Transform(Vector3.UnitX, light.Orientation), MathF.Cos(inner), MathF.Cos(outer));
    }

    private static IEnumerable<WorldLodNode> PlaceGrass(WitnessFiles files, string[] meshes, List<(WorldEntity Entity, uint Mesh)> grass, CancellationToken cancellation)
    {
        var spheres = new ConcurrentDictionary<uint, Sphere3>();
        var nodes = new WorldLodNode?[grass.Count];
        Parallel.For(0, grass.Count, new ParallelOptions { CancellationToken = cancellation, MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 12) }, i =>
        {
            var (entity, mesh) = grass[i];
            try
            {
                int count = files.Read(GrassPatch.NameOf(entity.Id)) is { } data ? GrassPatch.Read(data).Blades.Count : 0;
                if (count is <= 0 or > 65535)
                    return;
                Sphere3 sphere = spheres.GetOrAdd(mesh, number => MeshAsset.Read(files.Read(meshes[number])!).Sphere);
                nodes[i] = new WorldLodNode(new(Map, entity.Id), null, new(mesh, MeshAssetKind), entity.Transform,
                    Vector3.Transform(entity.BoundingCenter, entity.Transform), Math.Max(entity.BoundingRadius, .01f), GrassReach + GrassFade, 0, 0)
                {
                    EntityFlags = CastsNothing | LowPriority,
                    Grass = new WorldGrassBatch(0, count, sphere.Center, Math.Max(sphere.Radius, .01f)),
                };
            }
            catch (InvalidDataException)
            {
                // A patch that can't be read isn't drawn.
            }
        });
        return nodes.OfType<WorldLodNode>();
    }

    public override Func<WorldLodNode, CancellationToken, WorldLodNode>? CreateGrass() => ExpandGrass;

    /// <summary>
    /// A patch's plants as the game's grass vertex shader places them: each turned and sheared with the ground, lit by its
    /// texel of the patch's lightmap, coloured between the ground and the patch's own colours, and fading out by its number.
    /// </summary>
    private WorldLodNode ExpandGrass(WorldLodNode node, CancellationToken cancellation)
    {
        WorldGrassBatch batch = node.Grass ?? throw new ArgumentException("Node is not a grass patch.", nameof(node));
        WorldEntity entity = world.Find(node.Id.Index) ?? throw new InvalidDataException("Grass patch has no entity.");
        GrassPatch patch = GrassPatch.Read(files.Read(GrassPatch.NameOf(entity.Id)) ?? throw new FileNotFoundException("Grass patch is unavailable."));
        if (patch.Blades.Count != batch.InstanceCount)
            throw new InvalidDataException("Grass patch changed since indexing.");
        LightmapAsset? lightmap = LightmapOf(entity, world, files) is { } name && files.Read(name) is { } data && LightmapAsset.Read(data) is { Pixels.IsEmpty: false } read ? read : null;
        ReadOnlySpan<byte> light = lightmap is null ? default
            : lightmap.Format == TextureFormat.B8G8R8A8Unorm ? lightmap.Pixels.Span : Decode(lightmap);
        float lightScale = lightmap?.Scale ?? 8.54f;
        // Without a lightmap: the light of the game's default one.
        float unlit = Pack(new Vector3(MathF.Sqrt(4.51f / 8.54f), MathF.Sqrt(6.16f / 8.54f), 1));
        Vector4 first = entity.Vector4("color0", Vector4.One), last = entity.Vector4("color1", Vector4.One);
        MeshAsset mesh = MeshAsset.Read(files.Read(NameOf(node.Asset.Hash)) ?? throw new FileNotFoundException("Grass mesh is unavailable."));
        Vector3 mean = mesh.Materials.Count > 0 && mesh.Materials[0].Layers[0].Texture is { Length: > 0 } diffuse && files.Texture(diffuse) is { } texture
            ? WitnessFiles.AverageOf(texture) : Vector3.One;
        int count = patch.Blades.Count;
        var instances = new WorldInstance[count];
        for (int i = 0; i < count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            GrassBlade blade = patch.Blades[i];
            Vector4 turn = blade.Orientation;
            float size = Math.Max(blade.Size, 1e-4f);
            var local = new Matrix4x4(
                size * turn.X, size * turn.Y, -size * (turn.Z * turn.X + turn.W * turn.Y), 0,
                -size * turn.Y, size * turn.X, -size * (turn.W * turn.X - turn.Z * turn.Y), 0,
                0, 0, size, 0,
                blade.Position.X, blade.Position.Y, blade.Position.Z, 1);
            Matrix4x4 t = local * entity.Transform;
            var rows = new Matrix3x4(new(t.M11, t.M21, t.M31, t.M41), new(t.M12, t.M22, t.M32, t.M42), new(t.M13, t.M23, t.M33, t.M43));
            float baked = unlit;
            if (lightmap is not null)
            {
                int texel = Math.Min(i, lightmap.Width * lightmap.Height - 1) * 4;
                float shared = (.15f + .85f * light[texel + 3] / 255f) / 255f;
                baked = Pack(new Vector3(light[texel + 2], light[texel + 1], light[texel]) * shared);
            }
            var ground = new Vector3(MathF.Sqrt(WitnessSettings.Linear(blade.Colour.X)), MathF.Sqrt(WitnessSettings.Linear(blade.Colour.Y)),
                MathF.Sqrt(WitnessSettings.Linear(blade.Colour.Z)));
            Vector4 own = Vector4.Lerp(first, last, blade.Colour.W);
            var tip = Vector3.Lerp(mean, new Vector3(own.X * own.X, own.Y * own.Y, own.Z * own.Z), Math.Clamp(own.W, 0, 1));
            float reach = GrassReach + GrassFade * (1 - (i + .5f) / count);
            instances[i] = new WorldInstance(rows, Vector3.Transform(batch.ModelCenter, t), batch.ModelRadius * size * entity.Scale)
            {
                Grass = new WorldGrassAttributes(new Vector3(baked, Pack(ground), Pack(Vector3.SquareRoot(Vector3.Max(tip, Vector3.Zero)))), lightScale,
                    reach - GrassFade / 4, reach),
            };
        }
        return node with { Instances = instances };
    }

    private static byte[] Decode(LightmapAsset map)
    {
        var image = TextureCodec.Decode(new TextureSurface(map.Width, map.Height, map.Format, 1, map.Pixels));
        byte[] pixels = image.Pixels.ToArray();
        for (int i = 0; i < pixels.Length; i += 4)
            (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
        return pixels;
    }

    // Three bytes in one number (Witness/common.hlsl's witness_unpack).
    private static float Pack(Vector3 value)
    {
        Vector3 bytes = Vector3.Clamp(value, Vector3.Zero, Vector3.One) * 255 + new Vector3(.5f);
        return (uint)bytes.X | (uint)bytes.Y << 8 | (uint)bytes.Z << 16;
    }
}
