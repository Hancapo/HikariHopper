using System.Collections.Frozen;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CommonFury.Numerics;
using FiveFury;
using FiveFury.Assets;
using FiveFury.Authoring;
using CommonFury.Hashing;
using FiveFury.Numerics;
using FiveFury.Resources;
using FiveFury.Ymap;
using FiveFury.Ymf;
using FiveFury.Textures;
using FiveFury.Ydd;
using FiveFury.Ydr;
using FiveFury.Yft;
using FiveFury.Ytyp;
using HikariHopper.Rendering;
using HikariHopper.Rendering.Animation;
using HikariHopper.Rendering.World;
using HikariHopper.Textures;
using HikariHopper.Core;
using HikariHopper.Games.Gta5;
using HikariHopper.Games.Gta5.Files;
using HikariHopper.Games.Gta5.Rendering;

namespace HikariHopper.Games.Gta5.World;

/// <summary>
/// GTA V's world, as HikariHopper shows it at a DLC level: the maps of the base game (the update included) and of the
/// DLC packs up to that level, as the game has them once its map is loaded, every entity placed in them, its archetype's model and its levels of detail, as the world's LOD graph (WorldLodGraph)
/// takes them, built after Red Dead Redemption 2's catalog, Rdr2WorldCatalog. GTA V is RAGE too: its entity flags (the LOD parent in the parent
/// map, the passes an entity is drawn in), its archetypes' shadow flags and its time archetypes' hours are RDR2's.
/// Interiors, grass and lights come in later; the installation stays open for reading the world's assets.
/// </summary>
internal sealed class GtaWorldIndex : WorldIndex
{
    private GtaWorldIndex(string root, int mapCount, WorldLodGraph lod, GameInstallation game, Dictionary<WorldEntityId, Vector2> ambients,
        Dictionary<WorldEntityId, (int Set, int Entity)> interiorEntities, GtaWorldWater water, VisualSettings? visuals, GameClouds? clouds,
        GameTimecycle? timecycle, Rendering.TimecycleZones? zones, Dictionary<WorldEntityId, (byte Natural, byte Artificial)> scales, IReadOnlyList<WorldLevel> levels,
        IReadOnlyList<WorldObject> objects, (GtaInteriorShape[] Shapes, GtaPlacedInterior[] Placed) rooms, IReadOnlyDictionary<WorldAssetKey, WorldMovingObject> moving,
        IReadOnlyDictionary<uint, WorldMapSchedule> schedules, IReadOnlyDictionary<uint, GtaMapGroup> unused, string fingerprint, LoadedGame loaded)
        : base(root, mapCount, lod)
    {
        (Game, this.ambients, this.interiorEntities, this.water, this.visuals, this.clouds, this.timecycle, TimecycleZones, this.scales, Levels, Objects, placedRooms, this.moving, Fingerprint) =
            (game, ambients, interiorEntities, water, visuals, clouds, timecycle, zones, scales, levels, objects, rooms, moving, fingerprint);
        this.loaded = loaded;
        this.schedules = schedules;
        this.unused = unused;
        MapGroups = [.. Groups.Where(group => unused.Values.Contains(group.Key)).Select(group => group.Value)];
        PlaceRooms();
        weathers = GameWeather.Read(loaded);
        Weathers = [.. weathers.Select(weather => weather.Weather)];
        foreach (WorldLodNode node in lod.Nodes)
            if ((node.ArchetypeFlags & (ulong)ArchetypeFlags.IsTree) != 0)
                trees.Add(node.Asset);
    }

    // The game, whose loose files and archives its weathers are read from; and them.
    private readonly LoadedGame loaded;
    private readonly IReadOnlyList<GameWeather> weathers;

    public override IReadOnlyList<WorldWeather> Weathers { get; }

    public override WorldWeather? Weather => Weathers.FirstOrDefault(weather => string.Equals(weather.Id, GameClouds.Weather, StringComparison.OrdinalIgnoreCase));

    // The maps the game has only at some hours or in some weathers, such as the beach's stalls by day.
    private readonly IReadOnlyDictionary<uint, WorldMapSchedule> schedules;

    // The maps only scripts load that the game hasn't as it starts (GtaScriptMaps): other versions of its places, missions'.
    private readonly IReadOnlyDictionary<uint, GtaMapGroup> unused;

    private static readonly Dictionary<GtaMapGroup, WorldMapGroup> Groups = new()
    {
        [GtaMapGroup.Script] = new("scripts", "Show Script Maps", "YMAPs loaded only by scripts and not on when the game starts, such as missions’ sets and other versions of a place"),
        [GtaMapGroup.CayoPerico] = new("cayoPerico", "Show Cayo Perico", "In the same place as North Yankton: shown together, they overlap"),
        [GtaMapGroup.NorthYankton] = new("northYankton", "Show North Yankton", "In the same place as Cayo Perico: shown together, they overlap"),
    };

    public override IReadOnlyList<WorldMapGroup> MapGroups { get; }

    private bool IsLeftOut(uint map) => unused.TryGetValue(map, out GtaMapGroup group) && !ShownMaps.Contains(Groups[group].Id);

    protected override void MapsShown() => PlaceRooms();

    // The rooms of the interiors in the maps that are there: the others change nothing of the light.
    private void PlaceRooms()
    {
        if (timecycle is null)
            return;
        gameRooms = new GtaInteriors(placedRooms.Shapes, [.. placedRooms.Placed.Where(interior => !IsLeftOut(interior.Map))], timecycle,
            name => FloorOf(() => Game.FileSystem.ResolveRegistered(new Hash32(name), GameFileType.Ybn)?.ReadStandalone()));
        ShowRooms();
    }

    // The timecycle, and every map's interiors, the left out ones' too.
    private readonly GameTimecycle? timecycle;
    private readonly (GtaInteriorShape[] Shapes, GtaPlacedInterior[] Placed) placedRooms;

    public override IReadOnlySet<uint> ClosedMaps(int hour, string? weather) =>
        unused.Keys.Where(IsLeftOut).Concat(WorldMapSchedule.Closed(schedules, hour, new Hash32((weather ?? GameClouds.Weather).ToLowerInvariant()).Value)).ToFrozenSet();

    /// <summary>What a weather gives the world, read from the game's files; null for one it hasn't.</summary>
    internal GtaWeather? LoadWeather(string id)
    {
        if (weathers.FirstOrDefault(weather => string.Equals(weather.Weather.Id, id, StringComparison.OrdinalIgnoreCase)) is not { } found)
            return null;
        IReadOnlyList<(string Name, Dictionary<string, float[]> Fields)>? regions = GameTimecycle.ReadWeather(loaded, found.Timecycle);
        return new GtaWeather(regions is null ? null : new HikariHopper.Rendering.TimecycleWeather(regions[0].Fields, regions.Count > 1 ? regions[1].Fields : null),
            LoadCloudHats(GameClouds.Read(loaded, id)), GameWeatherWater.Read(loaded, id));
    }

    /// <summary>The wind and water of the weather the world starts with.</summary>
    internal GameWeatherWater? StartingWater => water.Weather;

    // The models of the archetypes flagged trees, which the game draws as trees (WorldAsset.Tree).
    private readonly HashSet<WorldAssetKey> trees = [];

    // The models of the objects the game animates by itself.
    private readonly IReadOnlyDictionary<WorldAssetKey, WorldMovingObject> moving;

    // The ambient scales the maps give their entities whose archetypes take them, where they aren't left to the place.
    private readonly Dictionary<WorldEntityId, (byte Natural, byte Artificial)> scales;

    /// <summary>
    /// A placement's ambient scales, natural and artificial, at <paramref name="hours"/>, as the game sets each entity's
    /// when it makes its drawable: whole for one whose archetype doesn't take them (or inside an interior, whose rooms
    /// light it); the map's (its entity's ambientOcclusionMultiplier and artificialAmbientOcclusion) where it gives the
    /// natural one below 255; else the timecycle's at where it stands, which outdoors is no artificial ambient but what
    /// the boxes there give.
    /// </summary>
    public override Vector2 AmbientScaleOf(WorldLodNode node, float hours, (byte Natural, byte Artificial)? own = null)
    {
        if ((node.ArchetypeFlags & (ulong)ArchetypeFlags.UseAmbientScale) == 0 || ambients.ContainsKey(node.Id) || node.Placed && ownInside.ContainsKey(node.Id))
            return Vector2.One;
        if (own is null && scales.TryGetValue(node.Id, out var given))
            own = given;
        if (own is { Natural: < 255 } scaled)
            return new Vector2(scaled.Natural, scaled.Artificial) / 255;
        Vector3 at = node.Instances.Count == 0 ? node.Transform.Translation : node.Center;
        Vector2 scale = TimecycleZones?.AmbientScale(at, hours) ?? new Vector2(1, 0);
        // Kept a byte each, as the game keeps them.
        scale = Vector2.Clamp(scale, Vector2.Zero, Vector2.One) * 255;
        return new Vector2(MathF.Floor(scale.X), MathF.Floor(scale.Y)) / 255;
    }

    /// <summary>One of an archetype flagged an object's, which the game makes an object of, as its physics can move it.</summary>
    public override bool IsMovable(WorldLodNode node) => (node.ArchetypeFlags & (ulong)ArchetypeFlags.IsTypeObject) != 0;

    /// <summary>The timecycle's region boxes and the maps' modifier boxes, with the game's timecycle; none where it can't be read.</summary>
    /// <summary>The timecycle's boxes over the world, which the camera's place in it is worked out from.</summary>
    public Rendering.TimecycleZones? TimecycleZones { get; }

    internal override bool PlaceTimecycle(HikariHopper.Rendering.OrbitCamera camera, float aspect, float hours, HikariHopper.Rendering.TimecyclePlace place)
    {
        if (TimecycleZones is not { } zones)
            return false;
        place.ClearRooms();
        zones.Evaluate(camera.Eye, hours, place);
        rooms?.Evaluate(camera.Eye, camera.Right, camera.Up, camera.Forward, camera.TanHalf * new Vector2(aspect, 1), place);
        // What only interiors take changes nothing where none is in view.
        if (place.Rooms.Count == 0)
            place.InteriorModifiers.Clear();
        return true;
    }

    // An interior's collision, which the game names as its archetype; none for one without, or that can't be read.
    private static GtaInteriorFloor? FloorOf(Func<byte[]?> read)
    {
        try
        {
            return read() is { } file ? GtaInteriorFloor.Read(FiveFury.Ybn.Ybn.Read(file)) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    // The interiors' rooms, which the camera in one, or looking into one, takes its timecycle from.
    private GtaInteriors? rooms;

    // Those of the game's own maps.
    private GtaInteriors? gameRooms;

    // The game's visualsettings.dat, read with the index.
    private readonly VisualSettings? visuals;

    // The game's cloud hats and its clear weather's clouds, read with the index.
    private readonly GameClouds? clouds;

    // Where each interior's placement is in its interior: an entity of it, or of one of its entity sets (Set from 0).
    private readonly Dictionary<WorldEntityId, (int Set, int Entity)> interiorEntities;

    public override bool IsInInterior(WorldLodNode node) => interiorEntities.ContainsKey(node.Id) || node.Placed && ownInside.ContainsKey(node.Id);

    public override string? PlacementDetail(WorldLodNode node)
    {
        if (node.Id.Map == GtaWorldWater.Map)
            return $"water.xml quad {node.Id.Index}";
        if (!interiorEntities.TryGetValue(node.Id, out var inside))
        {
            if (!node.Placed || !ownInside.TryGetValue(node.Id, out var own))
                return null;
            inside = (own.Set, own.Entity);
        }
        return inside.Set < 0 ? "interior" : $"interior · entity set {inside.Set}";
    }

    // The open water (water.xml's quads) and its tuning, and the water textures the game binds itself (graphics.ytd's).
    private readonly GtaWorldWater water;
    private GtaWater? waterTextures;

    // A texture of graphics.ytd, the game's dictionary of shared textures; null where it has none of that name.
    private DictionaryTexture? GraphicsTexture(string name) =>
        Dictionary(new Hash32("graphics").Value)?.FirstOrDefault(texture => string.Equals(texture.Name, name, StringComparison.OrdinalIgnoreCase));

    // The game's own water textures, with watertune.xml's values: the ocean's material, whose textures a water
    // shader's drawables share.
    private GtaWater WaterTextures()
    {
        lock (cacheGate)
            if (waterTextures is not null)
                return waterTextures;
        IReadOnlyList<DictionaryTexture>? graphics = Dictionary(new Hash32("graphics").Value);
        DictionaryTexture? Named(string name) => graphics?.FirstOrDefault(texture => string.Equals(texture.Name, name, StringComparison.OrdinalIgnoreCase));
        GtaWater made = water.Tuning with
        {
            Fog = Named("waterfog"),
            WorldFog = true,
            Bump = Named("waterbump"),
            WaveBump = Named("waterbump2"),
            Noise = Named("waternoise"),
            Foam = Named("waterfoam"),
        };
        lock (cacheGate)
            return waterTextures ??= made;
    }

    // The ambient scales, natural and artificial, of what's in interiors.
    private readonly Dictionary<WorldEntityId, Vector2> ambients;

    public override Vector2? AmbientOf(WorldLodNode node) => ambients.TryGetValue(node.Id, out Vector2 ambient) ? ambient
        : node.Placed && ownInside.TryGetValue(node.Id, out var inside) ? inside.Ambient : null;

    // What's in the interiors the user's maps place, as the game's own are kept: asked for as placements are prepared,
    // on other threads. And those interiors, whose rooms the camera is in with the game's.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<WorldEntityId, (int Set, int Entity, Vector2 Ambient)> ownInside = new();
    private readonly Dictionary<MapInterior, (GtaInteriorShape Shape, Matrix4x4 Transform, WorldEntityId[] Inside)> ownInteriors = new(ReferenceEqualityComparer.Instance);

    public override IReadOnlyList<WorldLodNode> OpenInterior(MapInterior interior, uint map, ref int next)
    {
        CloseInterior(interior);
        if (Own?.Interiors.GetValueOrDefault(interior.Hash) is not { } type)
            return [];
        var instance = new MloInstanceDef { ArchetypeName = new Hash32(interior.Hash), Position = interior.Position, Rotation = interior.Rotation, LodDistance = interior.Distance };
        instance.DefaultEntitySets.AddRange(interior.Sets.Select(set => new Hash32(set)));
        var nodes = new List<WorldLodNode>();
        var ambient = new Dictionary<WorldEntityId, Vector2>();
        var inside = new Dictionary<WorldEntityId, (int Set, int Entity)>();
        var shapes = new List<GtaInteriorShape>();
        var placed = new List<GtaPlacedInterior>();
        next = GtaWorldCatalog.AddInterior(instance, type, null, map, next, hash => FindObject(hash) is { } item ? GtaArchetype.Of(item) : null, nodes, gameRooms?.Timecycle,
            ambient, [], inside, (shapes, [], placed));
        foreach (WorldLodNode node in nodes)
            ownInside[node.Id] = (inside[node.Id].Set, inside[node.Id].Entity, ambient[node.Id]);
        if (placed.Count > 0)
            ownInteriors[interior] = (shapes[0], placed[0].Transform, [.. nodes.Select(node => node.Id)]);
        ShowRooms();
        return [.. nodes.Select(node => node with { Placed = true })];
    }

    public override void CloseInterior(MapInterior interior)
    {
        if (!ownInteriors.Remove(interior, out var closed))
            return;
        foreach (WorldEntityId id in closed.Inside)
            ownInside.TryRemove(id, out _);
        ShowRooms();
    }

    private void ShowRooms()
    {
        GtaProjectAssets? project = Own;
        rooms = ownInteriors.Count == 0 ? gameRooms : gameRooms?.With(ownInteriors.Values.Select(own => (own.Shape, own.Transform)),
            name => project?.File(name, GameFileType.Ybn) is { } file ? FloorOf(() => GtaProjectAssets.Read(file)) : null);
    }

    /// <summary>The game, mounted at the world's DLC level.</summary>
    public GameInstallation Game { get; }

    public override IReadOnlyList<WorldLevel> Levels { get; }

    public override IReadOnlyList<WorldObject> Objects { get; }

    private IReadOnlyList<WorldObjectFolder>? objectFolders;

    // Made the first time the shelf shows them.
    public override IReadOnlyList<WorldObjectFolder> ObjectFolders => objectFolders ??= GtaObjectFolders.Of(Objects);

    // Read the first time the shelf's asked for only some of them, and kept: it's asked of each.
    private GtaObjectCategories? models;

    public override (int Size, ObjectTraits Traits) TraitsOf(WorldObject item)
    {
        var told = base.TraitsOf(item);
        // One of a mod's has another model than the game's of its name.
        return !ReferenceEquals(FindGameObject(item.Hash), item) || (models ??= GtaObjectCategories.Read()).ModelOf(item.Hash) is not { } model ? told
            : (model.Size, model.Traits | told.Traits);
    }

    public override string Fingerprint { get; }

    protected override void Close()
    {
        lock (Gate)
            Game.Dispose();
    }

    // The base game's dictionaries' parents (gtxd.meta and the maps' manifests), made the first time an asset is read,
    // and each dictionary's chain as found; and the dictionaries read lately, by name hash, shared by the assets that
    // read them, so a parent's textures go up once.
    private GameFileCache? graph;
    private readonly Dictionary<uint, uint[]> chains = [];
    private readonly Dictionary<DictionaryKey, LinkedListNode<(DictionaryKey Key, IReadOnlyList<DictionaryTexture>? Dictionary, long Bytes)>> dictionaries = [];

    // A dictionary by its name's hash, and which: the game's own (nought), or a mod's file (GtaProjectAssets.OwnFile.Version).
    private readonly record struct DictionaryKey(uint Hash, int Version);

    // Held around the caches here (not the archives, which Gate covers), as assets are read on several threads; and
    // the dictionaries being read, so a dictionary two assets want at once is read once and shared.
    private readonly Lock cacheGate = new();
    private readonly Dictionary<DictionaryKey, Lazy<(IReadOnlyList<DictionaryTexture>? Dictionary, long Bytes)>> reading = [];
    private readonly LinkedList<(DictionaryKey Key, IReadOnlyList<DictionaryTexture>? Dictionary, long Bytes)> recent = new();
    private long dictionaryBytes;

    /// <summary>
    /// How much of the dictionaries read lately is kept for the next asset that reads them. Their textures on the GPU
    /// are the viewport's, by what they are (<see cref="WorldTextureId"/>), so a dictionary read again isn't uploaded
    /// again: this only saves reading it.
    /// </summary>
    internal const long DictionaryBudget = 192L * 1024 * 1024;

    /// <summary>The files of the mod open beside the world.</summary>
    private GtaProjectAssets? Own => Project as GtaProjectAssets;

    public override ProjectAssets ReadProject(IReadOnlyList<(string Name, ProjectFile File)> files) => GtaProjectAssets.Read(files,
        (hash, type) =>
        {
            lock (Gate)
                return Game.FileSystem.ResolveRegistered(new Hash32(hash), type) is not null;
        },
        hash => FindGameObject(hash)?.Name ?? NameOf(hash),
        dictionary =>
        {
            lock (cacheGate)
                return chains.GetValueOrDefault(dictionary);
        });

    protected override bool Differs(WorldAssetKey key, ProjectAssets? before, ProjectAssets? after) =>
        GtaProjectAssets.Differs(key, before as GtaProjectAssets, after as GtaProjectAssets);

    // Each dictionary's textures, named as they're read.
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<DictionaryTexture, object> textureIds = new();

    private WorldTextureId? TextureId(DictionaryTexture texture) => textureIds.TryGetValue(texture, out object? id) ? (WorldTextureId)id : null;

    /// <summary>
    /// Reads an archetype's drawable, fragment (intact) or drawable dictionary member, its textures from its own
    /// dictionary, then the one its archetype names and that one's gtxd parents, then mapdetail.ytd, as the game
    /// binds them. On any thread: the archives are read under <see cref="WorldIndex.Gate"/>, the rest outside it.
    /// </summary>
    public override bool LoadsConcurrently => true;

    public override GameModule Module => GameCatalog.Modules.OfType<global::HikariHopper.Games.Gta5.Gta5Game>().First();

    private readonly WorldGeometryPool geometry = new();

    public override WorldAsset LoadAsset(WorldAssetKey key) => LoadAsset(key, false);

    public override WorldAsset PrepareAsset(WorldAssetKey key) => LoadAsset(key, true);

    private WorldAsset LoadAsset(WorldAssetKey key, bool prepare)
    {
        // A quad of the open water.
        if (key.Extension == GtaWorldWater.Extension)
        {
            if (key.Member >= water.Quads.Count)
                throw new FileNotFoundException($"Asset {key} not found.");
            WorldAsset quad = GtaWorldAssets.From(key, water.Surface((int)key.Member, WaterTextures()), [], TextureId);
            quad.GameData = water.QuadOnMap((int)key.Member);
            return quad;
        }
        SceneAnimation? animation = AnimationOf(key);
        WorldLayout? upload = prepare && animation is null ? new WorldLayout(geometry) : null;
        try
        {
            var (scene, models) = ReadModel(key, moves: animation?.Bones is not null, upload);
            return GtaWorldAssets.From(key, scene, models.Select(model => model.Drawable), TextureId, trees.Contains(key), models[0].Name, animation, upload);
        }
        catch
        {
            upload?.Release();
            throw;
        }
    }

    // How the game animates a model by itself; none for one that stays still, or whose clips can't be read.
    private SceneAnimation? AnimationOf(WorldAssetKey key)
    {
        GtaProjectAssets? project = Own;
        if (project?.Moving.TryGetValue(key, out WorldMovingObject own) is not true && !moving.TryGetValue(key, out own))
            return null;
        try
        {
            byte[] clips;
            if (project?.File(own.Clips, GameFileType.Ycd) is { } mods)
                clips = GtaProjectAssets.Read(mods);
            else
                lock (Gate)
                {
                    if (Game.FileSystem.ResolveRegistered(new Hash32(own.Clips), GameFileType.Ycd) is not { } file)
                        return null;
                    clips = file.ReadStandalone();
                }
            return GtaAnimation.Read(clips, Games.Gta5.Gta5Game.TargetOf(GameSettings.GameEditionForPath(Root)), own.Name) is { } all ? own.Of(all) : null;
        }
        catch (Exception error) when (OperationErrors.IsExpected(error))
        {
            Serilog.Log.Warning(error, "Couldn't read the animation of {Asset}", key);
            return null;
        }
    }

    public override DrawableScene LoadScene(WorldAssetKey key) => ReadModel(key).Scene;

    public override ObjectTints Tints(WorldAssetKey key) => key.Extension == GtaWorldWater.Extension ? ObjectTints.None : GtaTints.Of(LoadScene(key));

    public override ObjectModelKind? KindOf(WorldAssetKey key) => TypeOf(key.Extension) switch
    {
        GameFileType.Ydr => ObjectModelKind.Drawable,
        GameFileType.Yft => ObjectModelKind.Fragment,
        GameFileType.Ydd => ObjectModelKind.DrawableDictionary,
        _ => null,
    };

    // An archetype's drawables, and the scene they make with the textures the game binds them.
    private (DrawableScene Scene, IReadOnlyList<SceneModel> Models) ReadModel(WorldAssetKey key, bool moves = false,
        WorldLayout? upload = null)
    {
        GameFileType type = TypeOf(key.Extension) is { } known and not GameFileType.Ymap ? known
            : throw new NotSupportedException($"Unsupported world asset {key}.");
        StandaloneFile? lent = null;
        byte[]? read = null;
        string name;
        // The mod's own stands in for the game's of its name.
        GtaProjectAssets? project = Own;
        if (project?.File(key.Hash, type) is { } mods)
            (read, name) = (GtaProjectAssets.Read(mods), project.NameOf(key.Hash)!);
        else
            lock (Gate)
            {
                GameFile file = Game.FileSystem.ResolveRegistered(new Hash32(key.Hash), type) ?? throw new FileNotFoundException($"Asset {key} not found.");
                name = Path.GetFileNameWithoutExtension(file.VirtualPath);
                lent = file.OpenStandalone();
            }
        using (lent)
            return BuildModel(key, type, name, project, read ?? lent!.Bytes, moves, upload);
    }

    private (DrawableScene Scene, IReadOnlyList<SceneModel> Models) BuildModel(WorldAssetKey key, GameFileType type, string name,
        GtaProjectAssets? project, ReadOnlySpan<byte> data, bool moves, WorldLayout? upload)
    {
        // Only the upload path finishes reading the geometry here. An editable scene can rebuild itself later.
        using var resource = upload is null ? null : new StreamingResource(data);
        Yft? fragment = type == GameFileType.Yft ? resource?.ReadYft() ?? Yft.Read(data, mode: ResourceReadMode.Transient) : null;
        IReadOnlyList<SceneModel> models = type switch
        {
            GameFileType.Ydr => [new SceneModel(name, (resource?.ReadYdr() ?? Ydr.Read(data, mode: ResourceReadMode.Transient)).Drawable, Matrix4x4.Identity)],
            GameFileType.Yft => [.. FragmentModels.Of(fragment!, name).Where(model => model.Variant != ModelVariant.Damaged)],
            // Read one alone: a map's distant models are dozens to a dictionary.
            _ when key.Member != 0 => (resource is null ? Ydd.ReadMember(data, new Hash32(key.Member)) : resource.ReadMember(new Hash32(key.Member))) is { } member
                ? [new SceneModel(GtaModelFormat.EntryName(key.Member, member.Name), member, Matrix4x4.Identity)] : [],
            _ => [.. (resource?.ReadYdd() ?? Ydd.Read(data, mode: ResourceReadMode.Transient)).Drawables
                .Select(entry => new SceneModel(GtaModelFormat.EntryName(entry.Name.Value, entry.Drawable.Name), entry.Drawable, Matrix4x4.Identity))],
        };
        if (models.Count == 0)
            throw new FileNotFoundException($"Asset {key} has no such drawable.");
        DrawableScene scene = GtaScene.Build(models, new TextureLookup([.. Chain(key.TextureDictionary).Select(dictionary => Dictionary(dictionary, project)).OfType<IReadOnlyList<DictionaryTexture>>()], []),
            fragmentLights: fragment?.Lights, viewer: false, moves: moves, upload: upload);
        scene.Facts = new ObjectFacts(fragment?.Lights.Count ?? models.Sum(model => model.Drawable.Lights.Count),
            fragment?.PhysicsLods.Any(lod => lod?.CompositeBound is not null) == true || models.Any(model => model.Drawable.Bound is not null));
        // A water shader's drawables: the game's own water textures, and its fog map where the material has no fog texture.
        foreach (SurfaceMaterial material in scene.Materials)
            if (material.Water is { } own)
            {
                GtaWater global = WaterTextures();
                // Not the ocean: a drawable's own ripples, no static bump, and none of the sunlight back out.
                material.Water = own with
                {
                    Fog = own.Fog ?? global.Fog,
                    WorldFog = own.Fog is null,
                    Bump = global.Bump,
                    WaveBump = global.WaveBump,
                    Noise = global.Noise,
                    // A river's or shore's foam keeps its own.
                    Foam = own.OverWater || own.OnGround ? own.Foam : global.Foam,
                    FogMin = global.FogMin,
                    FogMax = global.FogMax,
                    FoamScale = global.FoamScale,
                    OceanRippleScale = global.RippleScale,
                    OceanBumpiness = global.Bumpiness,
                    OceanStaticBumpiness = global.StaticBumpiness,
                    OceanSpecularFalloff = global.SpecularFalloff,
                    OceanFogPierce = global.FogPierce,
                };
            }
        return (scene, models);
    }

    // Where the game looks for the textures of a model whose archetype names a dictionary (as FiveFury's ResolveTexture):
    // that dictionary, its parents nearest first, then mapdetail.ytd, which the game keeps loaded for every drawable's
    // detail maps.
    private uint[] Chain(uint dictionary)
    {
        lock (cacheGate)
            if (chains.TryGetValue(dictionary, out uint[]? known))
                return known;
        uint[] chain;
        lock (Gate)
            chain = ReadChain(dictionary);
        lock (cacheGate)
            return chains[dictionary] = chain;
    }

    // Under Gate: the texture graph reads the game's gtxd files the first time.
    private uint[] ReadChain(uint dictionary)
    {
        graph ??= new GameFileCache(Game.FileSystem);
        var order = new List<uint>();
        if (dictionary != 0)
            order.Add(dictionary);
        for (uint current = dictionary; current != 0;)
        {
            var parent = graph.TextureGraph.GetParent(new Hash32(current));
            // Two packs naming different parents: the first, as nothing ranks them.
            uint next = parent is { Status: ResolutionStatus.Resolved, Value: { } edge } ? edge.ParentHash.Value
                : parent.Status == ResolutionStatus.Ambiguous && graph.TextureGraph.EdgesFrom(new Hash32(current)) is [var first, ..] ? first.ParentHash.Value : 0;
            if (next == 0 || order.Contains(next))
                break;
            order.Add(next);
            current = next;
        }
        if (!order.Contains(MapDetail))
            order.Add(MapDetail);
        return [.. order];
    }

    private static readonly uint MapDetail = new Hash32("mapdetail").Value;

    // A dictionary by name hash, as the game streams it; null when the game has none or it can't be read. One being read
    // for another asset is waited for, so each dictionary's textures are one set, uploaded once. With a mod's files, its
    // own of that name.
    private IReadOnlyList<DictionaryTexture>? Dictionary(uint hash, GtaProjectAssets? project = null)
    {
        GtaProjectAssets.OwnFile? own = project?.File(hash, GameFileType.Ytd);
        var key = new DictionaryKey(hash, own?.Version ?? 0);
        Lazy<(IReadOnlyList<DictionaryTexture>? Dictionary, long Bytes)>? read;
        bool mine = false;
        lock (cacheGate)
        {
            if (dictionaries.TryGetValue(key, out var known))
            {
                recent.Remove(known);
                recent.AddFirst(known);
                return known.Value.Dictionary;
            }
            if (!reading.TryGetValue(key, out read))
            {
                read = new(() => ReadDictionary(key, own), LazyThreadSafetyMode.ExecutionAndPublication);
                reading.Add(key, read);
                mine = true;
            }
        }
        if (!mine)
            return read.Value.Dictionary;
        (IReadOnlyList<DictionaryTexture>? dictionary, long bytes) = (null, 0);
        try
        {
            (dictionary, bytes) = read.Value;
        }
        catch
        {
            lock (cacheGate)
                reading.Remove(key);
            throw;
        }
        // Kept as it stops being read, in one step, so no other asset reads it again in between.
        lock (cacheGate)
        {
            reading.Remove(key);
            dictionaries[key] = recent.AddFirst((key, dictionary, bytes));
            dictionaryBytes += bytes;
            while (dictionaryBytes > DictionaryBudget && recent.Last is { } oldest && oldest.Value.Key != key)
            {
                recent.RemoveLast();
                dictionaries.Remove(oldest.Value.Key);
                dictionaryBytes -= oldest.Value.Bytes;
            }
        }
        return dictionary;
    }

    // Read under Gate, parsed outside it; or a mod's own file.
    private (IReadOnlyList<DictionaryTexture>? Dictionary, long Bytes) ReadDictionary(DictionaryKey key, GtaProjectAssets.OwnFile? own)
    {
        try
        {
            StandaloneFile? lent = null;
            byte[]? mods = own is null ? null : GtaProjectAssets.Read(own);
            if (mods is null)
                lock (Gate)
                    if (Game.FileSystem.ResolveRegistered(new Hash32(key.Hash), GameFileType.Ytd) is { } file)
                        lent = file.OpenStandalone();
            if (mods is null && lent is null)
                return (null, 0);
            IReadOnlyList<DictionaryTexture> dictionary;
            using (lent)
            using (var resource = new StreamingResource(mods ?? lent!.Bytes))
                dictionary = Gta5Textures.Of(resource.ReadYtd().Dictionary);
            foreach (DictionaryTexture texture in dictionary)
                textureIds.AddOrUpdate(texture, new WorldTextureId(key.Hash, new Hash32(texture.Name.ToLowerInvariant()).Value, key.Version));
            return (dictionary, dictionary.Sum(texture => (long)texture.Data.Length));
        }
        catch (Exception error) when (error is IOException or InvalidDataException or EndOfStreamException or ArgumentException or NotSupportedException
            or OverflowException)
        {
            return (null, 0);
        }
    }

    public override HikariHopper.Rendering.World.WorldEnvironment CreateEnvironment() => new GtaWorldEnvironment(this);

    /// <summary>
    /// What the coronas are drawn with, as the game loads it: graphics.ytd's "corona" and "flare_animorphic",
    /// visualsettings.dat's settings, the LOD lights of the maps that are there (each lodlights_* map with
    /// the distlodlights_* map it names as its parent, as the game pairs them; the maps only scripts load too) and the
    /// world height map (heightmap.dat); and the distant LOD lights of the medium and large distlodlights_* maps, with graphics.ytd's
    /// "distant_light" and "waternoise" they're drawn with; and the traffic's distant lights' roads (distantlights_hd.dat).
    /// </summary>
    internal GtaCoronaData? LoadCoronas()
    {
        IReadOnlyList<DictionaryTexture>? graphics = Dictionary(new Hash32("graphics").Value);
        DictionaryTexture? Named(string name) => graphics?.FirstOrDefault(texture => string.Equals(texture.Name, name, StringComparison.OrdinalIgnoreCase));
        var distant = new Dictionary<uint, Ymap>();
        var lod = new List<Ymap>();
        GtaHeightMap? heightMap = null;
        lock (Gate)
        {
            foreach (Hash32 name in Game.FileSystem.EnumerateFiles(GameFileType.Ymap)
                .Where(file => Path.GetFileName(file.VirtualPath).Contains("lodlights", StringComparison.OrdinalIgnoreCase))
                .Select(file => file.NameHash).Distinct())
            {
                // An update's maps replace only those the game loads by itself.
                if (IsLeftOut(name.Value) || Map(name) is not { } ymap
                    || Game.ReplacedMaps.Contains(name) && (ymap.Flags & CommonFury.Assets.YmapFlags.ManualStreamOnly) == 0)
                    continue;
                if (ymap.DistantLights.Lights.Count > 0)
                {
                    distant[name.Value] = ymap;
                    distant.TryAdd(ymap.Name.Value, ymap);
                }
                if (ymap.LodLights.Lights.Count > 0)
                    lod.Add(ymap);
            }
            // The distant lights of the maps only scripts load aren't named as the others' are.
            foreach (Hash32 parent in lod.Select(map => map.Parent).Distinct())
                if (!distant.ContainsKey(parent.Value) && !IsLeftOut(parent.Value) && Map(parent) is { DistantLights.Lights.Count: > 0 } ymap)
                    distant[parent.Value] = ymap;
            try
            {
                if (Game.FileSystem.ResolveRegistered(new Hash32("heightmap"), GameFileType.Heightmap) is { } file)
                    heightMap = GtaHeightMap.Read(file.ReadStandalone());
            }
            catch (Exception error) when (error is IOException or InvalidDataException or EndOfStreamException or ArgumentException or NotSupportedException)
            {
            }
        }
        var pairs = lod.Where(map => distant.ContainsKey(map.Parent.Value)).Select(map => (distant[map.Parent.Value], map));
        GtaTrafficLights? traffic = null;
        lock (Gate)
        {
            try
            {
                if (Game.FileSystem.Resolve("common:/data/levels/gta5/distantlights_hd.dat").Value?.ReadStandalone() is { } bytes)
                    traffic = GtaTrafficLights.Read(bytes);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or EndOfStreamException or ArgumentException or NotSupportedException)
            {
            }
        }
        return new GtaCoronaData(Named("corona"), Named("flare_animorphic"), GtaCoronaVisuals.From(visuals), GtaLodLights.From(pairs), heightMap,
            GtaDistantLights.From(distant.Values.Distinct()), Named("distant_light"), Named("waternoise"), traffic);

        Ymap? Map(Hash32 name)
        {
            try
            {
                return Game.FileSystem.ResolveRegistered(name, GameFileType.Ymap) is { } file ? Ymap.Read(file.ReadStandalone()) : null;
            }
            catch (Exception error) when (error is IOException or InvalidDataException or EndOfStreamException or ArgumentException or NotSupportedException
                or OverflowException)
            {
                return null;
            }
        }
    }

    /// <summary>
    /// The sky as the game loads it: its dome, the "skydome" drawable of models/skydome.ydd, and the textures
    /// of textures/skydome.ytd.
    /// </summary>
    internal GtaSkyDome? LoadSky()
    {
        var name = new Hash32("skydome");
        try
        {
            byte[]? model = null, textures = null;
            lock (Gate)
            {
                model = Game.FileSystem.ResolveRegistered(name, GameFileType.Ydd)?.ReadStandalone();
                textures = Game.FileSystem.ResolveRegistered(name, GameFileType.Ytd)?.ReadStandalone();
            }
            if (model is null)
                return null;
            var drawables = Ydd.Read(model).Drawables;
            FiveFury.Drawables.Drawable? dome = (drawables.FirstOrDefault(entry => entry.Name.Value == name.Value) ?? drawables.FirstOrDefault())?.Drawable;
            if (dome is null)
                return null;
            GtaSkyDome? sky = GtaSkyDome.From(dome, textures is null ? null : FiveFury.Ytd.Ytd.Read(textures).Dictionary, GtaSkyVisuals.From(visuals));
            // The water's ripples are simulated with the sky shown: its noise map and the weather's ripples come with it.
            GameWeatherWater? weather = water.Weather;
            return sky is null ? null : sky with
            {
                WaterNoise = WaterTextures().Noise,
                Waves = new GtaWaterWaves(GraphicsTexture("oceanwaves"), GraphicsTexture("shorewaves"), weather ?? new GameWeatherWater(.25f, 1, .42f, .25f, .5f, .5f, .25f),
                    water.Calming, water.Waves),
                Ripples = weather is null ? sky.Ripples : (weather.RippleSpeed, weather.RippleVelocityTransfer, weather.RippleDisturb),
            };
        }
        catch (Exception error) when (error is IOException or InvalidDataException or EndOfStreamException or ArgumentException or NotSupportedException
            or OverflowException)
        {
            return null;
        }
    }

    /// <summary>
    /// The sun's lens flare as the game loads it: Michael's settings (<c>common:/data/lensflare_m.xml</c>, the
    /// game's first, which it starts with) and its textures from <c>platform:/textures/graphics.ytd</c>, the update's
    /// over the base game's; visualsettings.dat's lensflare settings with them.
    /// </summary>
    internal GtaLensFlare? LoadLensFlare()
    {
        lock (Gate)
            return ReadLensFlare(Game.FileSystem, visuals);
    }

    /// <summary>The sun's lens flare (<see cref="LoadLensFlare"/>) from a game's files, with its visualsettings.dat's settings.</summary>
    internal static GtaLensFlare? ReadLensFlare(GameFileSystem files, VisualSettings? visuals)
    {
        try
        {
            byte[]? settings = files.Resolve("common:/data/lensflare_m.xml").Value?.ReadStandalone();
            byte[]? textures = files.Resolve("platform:/textures/graphics.ytd", GameFileType.Ytd).Value?.ReadStandalone();
            if (settings is null)
                return null;
            return new GtaLensFlare(GtaLensFlareSettings.Parse(System.Text.Encoding.UTF8.GetString(settings)), GtaLensFlareVisuals.From(visuals),
                GtaLensFlare.TexturesFrom(textures is null ? null : FiveFury.Ytd.Ytd.Read(textures).Dictionary));
        }
        catch (Exception error) when (error is IOException or InvalidDataException or EndOfStreamException or ArgumentException or NotSupportedException
            or OverflowException or System.Xml.XmlException)
        {
            return null;
        }
    }

    /// <summary>
    /// The cloud hat as the game shows it for clear weather (clouds.xml's CloudHatManager): the hat EXTRASUNNY's cloud list
    /// picks (GtaCloudHats.Select), each layer's model found as the game finds it: its
    /// archetype by name among the level's permanent archetype files (v_clouds.ityp's, in the game's), its drawable,
    /// and its textures from the drawable's own dictionary, then the archetype's and that one's gtxd parents.
    /// </summary>
    internal GtaCloudHats? LoadCloudHats() => LoadCloudHats(clouds);

    // The hat of a weather's clouds.
    private GtaCloudHats? LoadCloudHats(GameClouds? clouds)
    {
        if (clouds is not { Settings: { } settings } found)
            return null;
        int chosen = GtaCloudHats.Select(settings, found.Hats.Length);
        if (chosen >= found.Hats.Length || !found.Hats[chosen].Enabled)
            return null;
        CloudHatDefinition hat = found.Hats[chosen];
        try
        {
            static uint Name(string name) => new Hash32(name.ToLowerInvariant()).Value;
            var wanted = hat.Layers.Select(layer => Name(layer.Filename)).ToHashSet();
            var archetypes = new Dictionary<uint, BaseArchetypeDef>();
            foreach (string file in found.ArchetypeFiles)
            {
                if (wanted.All(archetypes.ContainsKey))
                    break;
                byte[]? data;
                lock (Gate)
                    data = Game.FileSystem.ResolveRegistered(new Hash32(Name(file)), GameFileType.Ytyp)?.ReadStandalone();
                if (data is null)
                    continue;
                Ytyp types;
                try
                {
                    types = Ytyp.Read(data);
                }
                catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException or OverflowException)
                {
                    continue;
                }
                foreach (BaseArchetypeDef archetype in types.Archetypes.OfType<BaseArchetypeDef>())
                    if (wanted.Contains(archetype.Name.Value))
                        archetypes.TryAdd(archetype.Name.Value, archetype);
            }
            GtaCloudHatGeometry[] Geometries(CloudHatLayerDefinition layer)
            {
                // No archetype, or not a plain drawable: the game draws nothing for the layer.
                if (!archetypes.TryGetValue(Name(layer.Filename), out BaseArchetypeDef? archetype) || archetype.AssetType != ArchetypeAssetType.Drawable)
                    return [];
                uint asset = archetype.AssetName.Value != 0 ? archetype.AssetName.Value : archetype.Name.Value;
                byte[]? data;
                lock (Gate)
                    data = Game.FileSystem.ResolveRegistered(new Hash32(asset), GameFileType.Ydr)?.ReadStandalone();
                if (data is null)
                    return [];
                FiveFury.Drawables.Drawable drawable = Ydr.Read(data).Drawable;
                uint dictionary = archetype.TextureDictionary.Value;
                IReadOnlyList<DictionaryTexture>[] dictionaries = dictionary == 0 ? [] : [.. Chain(dictionary).Select(dictionary => Dictionary(dictionary)).OfType<IReadOnlyList<DictionaryTexture>>()];
                return GtaCloudHatGeometry.From(drawable, dictionaries);
            }
            GtaCloudHatLayer[] layers = [.. hat.Layers.Select(layer => new GtaCloudHatLayer(layer, Geometries(layer)))];
            return new GtaCloudHats(hat, layers, settings, found.CamPositionScaler, found.AltitudeScrollScaler, visuals?.Get("cloud.speed.hats", 1) ?? 1,
                found.WindMin, found.WindMax);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or EndOfStreamException or ArgumentException or NotSupportedException
            or OverflowException)
        {
            return null;
        }
    }

    public override Func<WorldLodNode, CancellationToken, WorldLodNode>? CreateGrass() => ExpandGrass;

    // The maps grass was read from lately, by name hash: neighbouring batches are in the same map. A megabyte
    // each or so.
    private const int GrassMapsKept = 64;

    private readonly LinkedList<(object Map, IReadOnlyList<PackedGrassBatch> Batches)> grassMaps = new();

    // The grass of the user's maps, by the placements it's in the world as: its map's file, its place there and its
    // fields. Asked for as it's read, on another thread.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<WorldEntityId, (byte[] Map, int Batch, IReadOnlyList<object> Values)> ownGrass = new();

    public override WorldLodNode? OpenGrass(byte[] map, MapPart batch, WorldEntityId id)
    {
        GrassInstanceBatch made = GtaMapParts.Batch(batch);
        if (FindObject(made.ArchetypeName.Value) is not { } item || GtaWorldCatalog.Grass(made, batch.Index, batch.Count ?? 0, GtaArchetype.Of(item), id) is not { } node)
            return null;
        ownGrass[id] = (map, batch.Index, batch.Values);
        return node with { Placed = true };
    }

    public override void CloseGrass(WorldEntityId id) => ownGrass.TryRemove(id, out _);

    /// <summary>
    /// A grass batch's plants, read from its map and placed as GTA V's grass_batch vertex shader places them: at their
    /// quantised place in the batch's bounds, scaled across the batch's scale range by their own, a little more or less by
    /// their number, turned by one of eight headings by it too (the game's eight instance matrices, 45 degrees apart), and
    /// tilted towards the ground's normal by the batch's orientToTerrain; with their colour and occlusion, thinning out one by
    /// one as far as the game's highest grass quality has them. Under <see cref="WorldIndex.Gate"/>.
    /// </summary>
    private WorldLodNode ExpandGrass(WorldLodNode node, CancellationToken cancellation)
    {
        WorldGrassBatch descriptor = node.Grass ?? throw new ArgumentException("Node is not a grass batch.", nameof(node));
        (byte[] Map, int Batch, IReadOnlyList<object> Values) own = default;
        // Taken out since it was asked for.
        if (node.Placed && !ownGrass.TryGetValue(node.Id, out own))
            return node;
        IReadOnlyList<PackedGrassBatch> batches = GrassMap(node.Placed ? own.Map : node.Id.Map);
        if ((uint)descriptor.BatchIndex >= batches.Count)
            throw new InvalidDataException("Grass batch index is invalid.");
        GrassInstanceBatch batch = batches[descriptor.BatchIndex].Settings;
        ReadOnlySpan<PackedGrassInstance> plants = batches[descriptor.BatchIndex].Instances.Span;
        if (plants.Length != descriptor.InstanceCount)
            throw new InvalidDataException("Grass batch changed since indexing.");
        if (node.Placed)
            GtaMapParts.Give(batch, own.Values);
        (float fadeStart, float fadeEnd) = GtaWorldCatalog.GrassFade(batch, node.Distance);
        WorldInstance[] instances = WorldPlacements.Allocate<WorldInstance>(plants.Length);
        int count = 0;
        for (int i = 0; i < plants.Length; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            ref readonly PackedGrassInstance plant = ref plants[i];
            float scale = batch.ScaleRange.X + (batch.ScaleRange.Y - batch.ScaleRange.X) * (plant.Scale / 255f)
                + batch.ScaleRange.Y * batch.ScaleRange.Z * ((i & 7) * 2 / 7f - 1);
            if (!(scale > .00001f) || !float.IsFinite(scale))
                continue;
            Vector3 normal = Quantization.DecodePositiveZNormal(plant.NormalX, plant.NormalY);
            var tilt = Quaternion.Normalize(new Quaternion(-normal.Y, normal.X, 0, 1 + normal.Z));
            tilt = Quaternion.Slerp(Quaternion.Identity, tilt, Math.Clamp(batch.OrientToTerrain, 0, 1));
            Vector3 place = Quantization.DecodePosition16(plant.PositionX, plant.PositionY, plant.PositionZ, batch.Bounds);
            Matrix4x4 t = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateRotationZ((i & 7) * MathF.PI / 4)
                * Matrix4x4.CreateFromQuaternion(tilt) * Matrix4x4.CreateTranslation(place);
            if (!VectorMath.IsFinite(t))
                continue;
            var rows = new Matrix3x4(new(t.M11, t.M21, t.M31, t.M41), new(t.M12, t.M22, t.M32, t.M42), new(t.M13, t.M23, t.M33, t.M43));
            var colour = new Vector3(plant.Color.R, plant.Color.G, plant.Color.B) / 255f;
            (float start, float end) = WorldGrassAttributes.Fade(place.X, place.Y, i, fadeStart, fadeEnd);
            // None is cut off where the batch ends.
            end = Math.Min(end, node.Distance);
            instances[count++] = new WorldInstance(rows, Vector3.Transform(descriptor.ModelCenter, t), descriptor.ModelRadius * scale)
            {
                Grass = new WorldGrassAttributes(colour, plant.AmbientOcclusion / 255f, Math.Min(start, end * .8f), end),
            };
        }
        return node with { Instances = new ArraySegment<WorldInstance>(instances, 0, count) };
    }

    // One of the game's by its name's hash, or a file of the user's by what's in it.
    private IReadOnlyList<PackedGrassBatch> GrassMap(object map)
    {
        for (LinkedListNode<(object Map, IReadOnlyList<PackedGrassBatch> Batches)>? at = grassMaps.First; at is not null; at = at.Next)
            if (at.Value.Map.Equals(map))
            {
                grassMaps.Remove(at);
                grassMaps.AddFirst(at);
                return at.Value.Batches;
            }
        using StandaloneFile? file = map is byte[] ? null
            : (Game.FileSystem.ResolveRegistered(new Hash32((uint)map), GameFileType.Ymap) ?? throw new FileNotFoundException("Grass map is unavailable.")).OpenStandalone();
        // Its grass alone, as its file packs it: a model of the whole map has an object or more for each plant.
        IReadOnlyList<PackedGrassBatch> batches = Ymap.ReadGrass(file is null ? (byte[])map : file.Bytes);
        grassMaps.AddFirst((map, batches));
        if (grassMaps.Count > GrassMapsKept)
            grassMaps.RemoveLast();
        return batches;
    }

    public override WorldFile? Locate(uint hash, byte extension)
    {
        GameFileType? type = TypeOf(extension);
        if (type is null)
            return null;
        if (Own?.File(hash, type.Value) is { } own)
            return new WorldFile(own.Path, own.Size) { Loose = true };
        lock (Gate)
            return Game.FileSystem.ResolveRegistered(new Hash32(hash), type.Value) is { } file && GameTextures.GamePath(Root, file.SourcePath) is { } path
                ? new WorldFile(path, file.Size) : null;
    }

    public override uint? FindMap(string name)
    {
        var hash = new Hash32(name);
        lock (Gate)
            return Game.FileSystem.ResolveRegistered(hash, GameFileType.Ymap) is null ? null : hash.Value;
    }

    // The online updates' maps, by the names of those they're in the place of: each has its own after "hei_", "apa_",
    // "lr_" or "bkr_", and no two have the same.
    private Dictionary<uint, uint>? successors;

    public override uint InPlaceOf(uint map)
    {
        // Those only scripts load stay beside the update's.
        if (!Game.ReplacedMaps.Contains(new Hash32(map)) || Lod.OfMap(map).Any())
            return map;
        lock (Gate)
        {
            if (successors is null)
            {
                successors = [];
                foreach (GameFile file in Game.FileSystem.EnumerateFiles(GameFileType.Ymap))
                    if (Path.GetFileNameWithoutExtension(file.VirtualPath) is var name && name.IndexOf('_') is var at and > 0 && !Game.ReplacedMaps.Contains(file.NameHash))
                        successors.TryAdd(new Hash32(name[(at + 1)..]).Value, file.NameHash.Value);
            }
            return successors.GetValueOrDefault(map, map);
        }
    }

    public override byte[]? ReadMap(uint map)
    {
        lock (Gate)
            return Game.FileSystem.ResolveRegistered(new Hash32(map), GameFileType.Ymap)?.ReadStandalone();
    }

    public override string NameOf(uint hash)
    {
        if (Own?.NameOf(hash) is { } own)
            return own;
        lock (Gate)
            foreach (GameFileType type in new[] { GameFileType.Ydr, GameFileType.Yft, GameFileType.Ydd, GameFileType.Ymap, GameFileType.Ytyp })
                if (Game.FileSystem.ResolveRegistered(new Hash32(hash), type) is { } file)
                    return Path.GetFileNameWithoutExtension(file.VirtualPath);
        return gameRooms?.Timecycle.Modifiers.GetValueOrDefault(hash)?.Name is { Length: > 0 } modifier ? modifier : $"0x{hash:X8}";
    }

    // An asset's file type, by the extension the LOD graph gives it (RDR2's numbering: 2 drawable, 3 fragment, 4
    // drawable dictionary, 73 map).
    internal static GameFileType? TypeOf(byte extension) => extension switch
    {
        2 => GameFileType.Ydr,
        3 => GameFileType.Yft,
        4 => GameFileType.Ydd,
        73 => GameFileType.Ymap,
        _ => null,
    };

    /// <summary>Done once the index is in its level's cache, which is written after it's made.</summary>
    internal Task Caching { get; private init; } = Task.CompletedTask;

    /// <summary>HikariHopper's GTA V world cache format: change it whenever what's cached changes.</summary>
    private const string CacheVersion = "hh-gta-world-29";

    /// <summary>How many levels' caches are kept for a game: the ones read or made last.</summary>
    internal const int CachedLevels = 3;

    /// <summary>
    /// The index of the GTA V game at <paramref name="root"/> at a DLC level: read from that level's cache, or made and
    /// cached. The DLC packs' map updates are run, as the game runs them when it loads its map (the texture tables'
    /// <see cref="GameTextures.Tables.MountGroups"/>).
    /// </summary>
    public static GtaWorldIndex Build(string root, Rpf7Keys keys, WorldDlcLevel level, Action<WorldProgress> report, CancellationToken cancellation)
    {
        report(new WorldProgress("Reading the game's content", null));
        GameTarget target = Games.Gta5.Gta5Game.TargetOf(GameSettings.GameEditionForPath(root));
        // Read while the game's archives are mounted, as neither needs the other: the cache is checked against the files
        // alone, and the water is read from its own.
        LoadedGame loaded = LoadedGame.Gta5(root, target, keys.Crypto);
        string key = WorldLevel.Key(level);
        string fingerprint = GameWorld.Fingerprint(root, $"{CacheVersion}|{target}|{key}"), cache = GameWorld.CachePath(root, $"gta-world-{key}");
        // The open water is read from the game each time: its placements are none of the cache's, but in the graph with them.
        Task<GtaWorldWater> reading = Task.Run(() => GtaWorldWater.Read(loaded), cancellation);
        var cached = Task.Run(async () =>
        {
            if (!File.Exists(cache) || GtaWorldCache.Read(cache, fingerprint) is not { } kept)
                return default;
            GtaWorldWater water = await reading;
            try
            {
                return (Catalog: kept, Lod: (WorldLodGraph?)new WorldLodGraph([.. kept.Nodes, .. water.Nodes()]));
            }
            catch (ArgumentException)
            {
                return default;
            }
        }, cancellation);
        var index = new GameIndexCache(GameTextures.IndexFolder);
        GameInstallation game = GameInstallation.Open(root, target, keys.Crypto, new GameInstallationOptions
        {
            DlcLevel = level.Kind == WorldDlcKind.Base ? DlcLevel.Base : DlcLevel.All,
            // A level that goes up to an update mounts the packs released up to it, which the game's load order says.
            SelectDlcPacks = level.Kind == WorldDlcKind.Through ? listed => GtaDlcLevels.Packs(level.PackName!, GtaDlcLevels.LoadOrder(listed)) : null,
            Groups = GameTextures.Tables.MountGroups,
            MapName = GameTextures.Tables.MapName,
            IndexCache = index,
        });
        try
        {
            if (!cached.IsCompleted)
                report(new WorldProgress("Reading the world from the cache", null));
            var (catalog, lod) = cached.GetAwaiter().GetResult();
            GtaWorldWater water = reading.GetAwaiter().GetResult();
            GameTimecycle? timecycle = GameTimecycle.ForGame(loaded);
            Task caching = Task.CompletedTask;
            if (lod is null)
            {
                catalog = GtaWorldCatalog.Load(game.FileSystem, game.ReplacedMaps, timecycle, level.Kind != WorldDlcKind.Base, report, cancellation);
                // Made into a graph before it's cached, so only a good index is.
                lod = new WorldLodGraph([.. catalog.Nodes, .. water.Nodes()]);
                // While the world is already shown: nothing here changes what's written.
                var made = catalog;
                caching = Task.Run(() =>
                {
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
                        GtaWorldCache.Write(cache, fingerprint, made.Maps, made.Nodes, made.Ambients, made.Interiors, made.Boxes, made.Scales, made.Objects,
                            made.Rooms, made.Moving, made.Schedules, made.Unused);
                        KeepLevelCaches(root, cache);
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                    {
                    }
                }, CancellationToken.None);
            }
            else
                KeepLevelCaches(root, cache);
            VisualSettings? visuals = GtaVisualSettings.Read(loaded);
            GameClouds? clouds = GameClouds.Read(loaded);
            report(new WorldProgress("Ready", 1));
            return new GtaWorldIndex(root, catalog.Maps, lod, game, catalog.Ambients, catalog.Interiors, water, visuals, clouds, timecycle,
                timecycle is null ? null : new Rendering.TimecycleZones(timecycle, catalog.Boxes),
                catalog.Scales, GtaDlcLevels.From(GtaDlcLevels.LoadOrder(game.DlcLoadOrder)), catalog.Objects,
                catalog.Rooms, catalog.Moving, catalog.Schedules, catalog.Unused, fingerprint, loaded)
            {
                Caching = caching,
            };
        }
        catch
        {
            game.Dispose();
            throw;
        }
    }

    // Each level's cache is about as big as the base game's: only the ones used last are kept, this one among them, and
    // the one from before the levels (named without one) goes.
    private static void KeepLevelCaches(string root, string used)
    {
        try
        {
            if (File.Exists(used))
                File.SetLastWriteTimeUtc(used, DateTime.UtcNow);
            File.Delete(GameWorld.CachePath(root, "gta-world"));
            string pattern = Path.GetFileName(GameWorld.CachePath(root, "gta-world-*"));
            foreach (FileInfo stale in new DirectoryInfo(Path.GetDirectoryName(used)!).EnumerateFiles(pattern)
                .OrderByDescending(file => file.LastWriteTimeUtc).Skip(CachedLevels))
                stale.Delete();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>
/// GTA V's maps read into the world's nodes (WorldLodNode) (after Red Dead Redemption 2's catalog, Rdr2WorldCatalog): each archetype's model, bounds, LOD
/// distance, flags and hours, from every archetype file; then each map's entities placed as the game places them, their
/// LOD parents in this map or, flagged, in its parent map. Interiors (MLO instances) and grass wait for their own steps.
/// </summary>
internal static class GtaWorldCatalog
{
    public static (int Maps, WorldLodNode[] Nodes, Dictionary<WorldEntityId, Vector2> Ambients, Dictionary<WorldEntityId, (int Set, int Entity)> Interiors,
        TimecycleBox[] Boxes, Dictionary<WorldEntityId, (byte Natural, byte Artificial)> Scales, WorldObject[] Objects,
        (GtaInteriorShape[] Shapes, GtaPlacedInterior[] Placed) Rooms, Dictionary<WorldAssetKey, WorldMovingObject> Moving,
        Dictionary<uint, WorldMapSchedule> Schedules, Dictionary<uint, GtaMapGroup> Unused)
        Load(GameFileSystem files, IReadOnlySet<Hash32> replaced, GameTimecycle? timecycle, bool online, Action<WorldProgress> report, CancellationToken cancellation)
    {
        var ambients = new Dictionary<WorldEntityId, Vector2>();
        var scales = new Dictionary<WorldEntityId, (byte Natural, byte Artificial)>();
        var boxes = new List<TimecycleBox>();
        var interiorEntities = new Dictionary<WorldEntityId, (int Set, int Entity)>();
        // The interiors' rooms and openings, each interior's once, and where each is placed.
        var shapes = new List<GtaInteriorShape>();
        var shapeOf = new Dictionary<uint, int>();
        var placedRooms = new List<GtaPlacedInterior>();
        // How many more children each LOD model an interior is placed under has than it expects.
        var adopted = new Dictionary<WorldEntityId, int>();
        // Each name's winning file, as the game streams it.
        List<GameFile> Winners(GameFileType type)
        {
            var winners = new List<GameFile>();
            foreach (Hash32 name in files.EnumerateFiles(type).Select(file => file.NameHash).Distinct())
                if (files.Resolve(name, type).Value is { } winner)
                    winners.Add(winner);
            return winners;
        }
        // With the online updates it's the online game's start. Before the files are listed: it mounts the scripts to read them.
        HashSet<uint>? start = GtaScriptMaps.AtStart(files, online);
        List<GameFile> types = Winners(GameFileType.Ytyp), maps = Winners(GameFileType.Ymap);
        var archetypes = new Dictionary<uint, GtaArchetype>();
        var interiors = new Dictionary<uint, MloArchetypeDef>();
        int done = 0, total = types.Count + maps.Count;
        void Progress(string stage)
        {
            if (++done % 64 == 0 || done == total)
                report(new WorldProgress(stage, Math.Clamp(done / (double)total, 0, 1)));
        }
        foreach ((GameFile source, Ytyp? ytyp) in Decoded(types, (_, data) => Ytyp.Read(data), cancellation))
        {
            Progress("Reading the archetypes");
            if (ytyp is null)
                continue;
            foreach (YtypArchetype value in ytyp.Archetypes)
            {
                // Interiors' archetypes (MLOs) are their entities, placed where an instance of one is; those without a
                // model have nothing to draw.
                if (value is MloArchetypeDef interior)
                {
                    interiors[interior.Name.Value] = interior;
                    continue;
                }
                if (GtaArchetype.Of(value, source.VirtualPath) is { } archetype)
                    archetypes[archetype.Name] = archetype;
            }
        }
        // What doesn't need the maps is made while they're read.
        Task<WorldObject[]> objects = Task.Run(() => Placeable(files, archetypes), cancellation);
        Task<Dictionary<uint, WorldMapSchedule>> manifests = Task.Run(() => Schedules(files, cancellation), cancellation);
        var nodes = new List<WorldLodNode>();
        // The maps left out as an update's own replace them (the online updates' hei_, apa_ and lr_ maps, each with all
        // its area's again). Not the ones only scripts load, such as a mission's: those the game still has.
        var left = new HashSet<uint>();
        var scripted = new Dictionary<uint, GtaScriptMap>();
        int read = 0;
        foreach ((GameFile file, MapRead? found) in Decoded(maps, (file, data) => ReadMap(file, data, replaced, archetypes), cancellation))
        {
            Progress("Reading the maps");
            if (found is null)
                continue;
            uint map = file.NameHash.Value;
            if (found.Replaced)
            {
                left.Add(map);
                continue;
            }
            read++;
            if (found.Script is { } script)
                scripted[map] = script;
            boxes.AddRange(found.Boxes);
            nodes.AddRange(found.Nodes);
            foreach (var (id, scale) in found.Scales)
                scales[id] = scale;
            int next = found.Next;
            foreach (var (instance, parent) in found.Interiors)
                if (interiors.TryGetValue(instance.ArchetypeName.Value, out MloArchetypeDef? interior))
                    next = AddInterior(instance, interior, parent, map, next, archetypes.GetValueOrDefault, nodes, timecycle, ambients, adopted, interiorEntities,
                        (shapes, shapeOf, placedRooms));
        }
        // The LOD models interiors were placed under expect the interior placement as one child: they have its
        // contents in its place.
        if (adopted.Count != 0)
            for (int n = 0; n < nodes.Count; n++)
                if (adopted.TryGetValue(nodes[n].Id, out int extra))
                    nodes[n] = nodes[n] with { ExpectedChildren = Math.Max(0, nodes[n].ExpectedChildren + extra) };
        // What a map left out had the LOD model of is shown on its own.
        for (int n = 0; n < nodes.Count; n++)
            if (nodes[n].Parent is { } parent && left.Contains(parent.Map))
                nodes[n] = nodes[n] with { Parent = null };
        if (nodes.Count == 0)
            throw new InvalidDataException("No readable world placements were found in the game's maps.");
        Dictionary<uint, WorldMapSchedule> schedules = manifests.GetAwaiter().GetResult();
        GtaScriptMaps.ScheduleLods(schedules, scripted);
        Dictionary<uint, GtaMapGroup> unused = start is not null
            ? GtaScriptMaps.Unused(start, scripted, schedules.Keys, nodes.Where(node => !interiorEntities.ContainsKey(node.Id))
                .Select(node => (node.Id.Map, node.Instances.Count == 0 ? node.Transform.Translation : node.Center)))
            : [];
        return (read, [.. nodes], ambients, interiorEntities, [.. boxes], scales, objects.GetAwaiter().GetResult(), ([.. shapes], [.. placedRooms]),
            Moving(archetypes.Values), schedules, unused);
    }

    // What a map has on its own, which doesn't depend on the other maps: its entities and instanced data as nodes, and the
    // interiors it places, numbered on from Next.
    private sealed record MapRead(bool Replaced, int Next, GtaScriptMap? Script, TimecycleBox[] Boxes, List<WorldLodNode> Nodes,
        List<(WorldEntityId Id, (byte Natural, byte Artificial) Scale)> Scales, List<(MloInstanceDef Instance, WorldEntityId? Parent)> Interiors);

    // Runs on several threads at once, after every archetype is read.
    private static MapRead ReadMap(GameFile file, ReadOnlySpan<byte> data, IReadOnlySet<Hash32> replaced, Dictionary<uint, GtaArchetype> archetypes)
    {
        Ymap ymap = Ymap.ReadWithoutGrassInstances(data);
        // By its file's name, which finds it again: two files can carry the same name inside.
        uint map = file.NameHash.Value, parentMap = ymap.Parent.Value;
        bool manual = (ymap.Flags & CommonFury.Assets.YmapFlags.ManualStreamOnly) != 0;
        if (replaced.Contains(file.NameHash) && !manual)
            return new MapRead(true, 0, null, [], [], [], []);
        GtaScriptMap? script = manual
            ? new GtaScriptMap(parentMap, (ymap.StreamingExtents.Minimum + ymap.StreamingExtents.Maximum) / 2, GtaScriptMaps.PackOf(file.SourcePath)) : null;
        // Its timecycle modifier boxes, which the game adds as it loads the map (CMapData's timeCycleModifiers).
        TimecycleBox[] boxes = [.. ymap.TimeCycleModifiers.Select(modifier => new TimecycleBox(modifier.Name.Value, modifier.Bounds.Minimum, modifier.Bounds.Maximum,
            modifier.Percentage, modifier.Range, (int)modifier.StartHour, (int)modifier.EndHour))];
        var nodes = new List<WorldLodNode>(ymap.Entities.Count);
        var scales = new List<(WorldEntityId Id, (byte Natural, byte Artificial) Scale)>();
        var interiors = new List<(MloInstanceDef Instance, WorldEntityId? Parent)>();
        for (int i = 0; i < ymap.Entities.Count; i++)
        {
            if (ymap.Entities[i] is MloInstanceDef instance)
            {
                interiors.Add((instance, LodParent(instance, map, parentMap)));
                continue;
            }
            if (ymap.Entities[i] is not EntityDef entity || !archetypes.TryGetValue(entity.ArchetypeName.Value, out GtaArchetype? type))
                continue;
            if (Place(entity, type, Matrix4x4.Identity) is not var (transform, center, radius, distance))
                continue;
            // The LOD parent: an entity of this map, or (flagged) of its parent map, by its place there.
            WorldEntityId? parent = LodParent(entity, map, parentMap);
            float childDistance = float.IsFinite(entity.ChildLodDistance) ? entity.ChildLodDistance : 0;
            nodes.Add(new WorldLodNode(new WorldEntityId(map, i), parent, type.Asset, transform, center, radius, distance,
                childDistance, checked((int)entity.NumberOfChildren))
            {
                EntityFlags = (uint)entity.Flags,
                TintValue = entity.TintValue,
                ArchetypeFlags = (ulong)type.Flags,
                TimeFlags = type.TimeFlags,
            });
            // The map's own ambient scales, kept where the archetype takes them and the natural one isn't whole
            // (whole leaves both to where it stands).
            int natural = Math.Clamp(entity.AmbientOcclusionMultiplier, 0, 255);
            if ((type.Flags & ArchetypeFlags.UseAmbientScale) != 0 && natural != 255)
                scales.Add((new WorldEntityId(map, i), ((byte)natural, (byte)Math.Clamp(entity.ArtificialAmbientOcclusion, 0, 255))));
        }
        int next = AddInstances(ymap, map, archetypes, nodes);
        return new MapRead(false, next, script, boxes, nodes, scales, interiors);
    }

    /// <summary>
    /// The maps the game loads and lets go by itself as the hour and the weather change, as its manifests list them
    /// (CMapDataGroup): their files say only scripts load them. The first manifest to list a map counts, as in the game.
    /// </summary>
    private static Dictionary<uint, WorldMapSchedule> Schedules(GameFileSystem files, CancellationToken cancellation)
    {
        var schedules = new Dictionary<uint, WorldMapSchedule>();
        foreach ((_, Ymf? manifest) in Decoded([.. files.EnumerateFiles(GameFileType.Ymf)], (_, data) => Ymf.Read(data), cancellation))
            foreach (MapDataGroup group in manifest?.MapDataGroups ?? [])
                if (ScheduleOf(group) is { } schedule)
                    schedules.TryAdd(group.Name.Value, schedule);
        return schedules;
    }

    /// <summary>When a manifest's group of maps is there; null for one neither the hour nor the weather changes.</summary>
    internal static WorldMapSchedule? ScheduleOf(MapDataGroup group)
    {
        bool timed = (group.Flags & MapDataGroupFlags.TimeDependent) != 0, weathered = (group.Flags & MapDataGroupFlags.WeatherDependent) != 0;
        return timed || weathered
            ? new WorldMapSchedule(timed ? group.HoursOnOff & WorldTimeFlags.AllHours : WorldTimeFlags.AllHours,
                weathered ? [.. group.WeatherTypes.Select(weather => weather.Value)] : null)
            : null;
    }

    /// <summary>The models of the archetypes the game animates by itself; the first's, where several have one.</summary>
    internal static Dictionary<WorldAssetKey, WorldMovingObject> Moving(IEnumerable<GtaArchetype> archetypes)
    {
        var moving = new Dictionary<WorldAssetKey, WorldMovingObject>();
        foreach (GtaArchetype archetype in archetypes)
            if (archetype.Moves is { } own)
                moving.TryAdd(archetype.Asset, own);
        return moving;
    }

    // The archetypes whose model the game has, by name. A map file has their hashes alone: an archetype is named after its
    // model's file, or a file of another kind. Those with no such name are the members of the dictionaries the game's
    // tools made for the maps' distant models (tens of thousands), which no one places.
    private static WorldObject[] Placeable(GameFileSystem files, Dictionary<uint, GtaArchetype> archetypes)
    {
        var names = new Dictionary<uint, string>();
        var models = new HashSet<(uint Hash, byte Extension)>();
        foreach ((GameFileType type, byte extension) in new[] { (GameFileType.Ydr, (byte)2), (GameFileType.Yft, (byte)3), (GameFileType.Ydd, (byte)4), (GameFileType.Ytd, (byte)0) })
            foreach (GameFile file in files.EnumerateFiles(type))
            {
                names.TryAdd(file.NameHash.Value, Path.GetFileNameWithoutExtension(file.VirtualPath).ToLowerInvariant());
                models.Add((file.NameHash.Value, extension));
            }
        return [.. archetypes.Where(entry => names.ContainsKey(entry.Key) && models.Contains((entry.Value.Asset.Hash, entry.Value.Asset.Extension)))
            .Select(entry => entry.Value.Object(names[entry.Key]))
            .OrderBy(placeable => placeable.Name, StringComparer.Ordinal)];
    }

    // How far ahead of the one wanted files are decoded: enough to keep every core busy, few enough that they don't pile up.
    private const int DecodeAhead = 512;

    /// <summary>
    /// The files, each read and decoded (null where it can't be), in their order. Every core decodes the ones ahead
    /// while the caller goes through them, as decoding is most of the work and the files don't depend on one another.
    /// </summary>
    internal static IEnumerable<(TFile File, T? Value)> Decoded<TFile, T>(IReadOnlyList<TFile> files, Func<TFile, T> read, CancellationToken cancellation)
        where T : class
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        using var room = new SemaphoreSlim(DecodeAhead);
        var decoded = new TaskCompletionSource<T?>[files.Count];
        for (int i = 0; i < decoded.Length; i++)
            decoded[i] = new();
        int taken = -1;
        void Decode()
        {
            while (true)
            {
                try
                {
                    room.Wait(stop.Token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                int i = Interlocked.Increment(ref taken);
                if (i >= files.Count)
                {
                    // For the next one that waits, which is done too.
                    room.Release();
                    return;
                }
                try
                {
                    decoded[i].SetResult(read(files[i]));
                }
                catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException or OverflowException
                    or InvalidOperationException)
                {
                    decoded[i].SetResult(null);
                }
                catch (Exception error)
                {
                    decoded[i].SetException(error);
                }
            }
        }
        // On threads of their own, as they wait for room: on the pool's they'd keep every one of them from what the others wait for.
        Task[] workers = [.. Enumerable.Range(0, Math.Min(Environment.ProcessorCount, files.Count))
            .Select(_ => Task.Factory.StartNew(Decode, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default))];
        try
        {
            for (int i = 0; i < files.Count; i++)
            {
                // Not through the pool either, which may have no thread free to say it's done. What it threw is thrown below.
                Task.WaitAny([decoded[i].Task], cancellation);
                T? value = decoded[i].Task.GetAwaiter().GetResult();
                decoded[i] = null!;
                room.Release();
                yield return (files[i], value);
            }
        }
        finally
        {
            stop.Cancel();
            Task.WaitAll(workers, CancellationToken.None);
        }
    }

    private delegate T FileReader<T>(GameFile file, ReadOnlySpan<byte> data);

    private static IEnumerable<(GameFile File, T? Value)> Decoded<T>(List<GameFile> files, FileReader<T> read, CancellationToken cancellation)
        where T : class => Decoded<GameFile, T>(files, file => file.ReadStandalone(data => read(file, data)), cancellation);

    /// <summary>A batch of grass as a node, of so many plants; null for one with nothing to draw.</summary>
    internal static WorldLodNode? Grass(GrassInstanceBatch batch, int at, int plants, GtaArchetype type, WorldEntityId id)
    {
        float distance = Math.Min(GrassFade(batch, type.Distance).End, GrassReach);
        Vector3 range = batch.ScaleRange;
        float maxScale = Math.Max(Math.Abs(range.X), Math.Abs(range.Y)) + Math.Abs(range.Y * range.Z);
        Vector3 min = batch.Bounds.Minimum, max = batch.Bounds.Maximum;
        if (plants == 0 || !float.IsFinite(maxScale) || !float.IsFinite(distance) || distance <= 0 || !(type.Radius > 0) || !VectorMath.IsFinite(min) || !VectorMath.IsFinite(max))
            return null;
        float padding = (type.Center.Length() + type.Radius) * maxScale;
        return new WorldLodNode(id, null, type.Asset, Matrix4x4.Identity, (min + max) * .5f, (max - min).Length() * .5f + padding, distance, 0, 0)
        {
            Grass = new WorldGrassBatch(at, plants, type.Center, type.Radius),
            ArchetypeFlags = (ulong)type.Flags,
            TimeFlags = type.TimeFlags,
        };
    }

    /// <summary>
    /// Where a batch begins to thin out and where its last plant is gone, as far as the game's highest grass quality
    /// stretches them; <paramref name="reach"/> for a batch that doesn't say how far it goes.
    /// </summary>
    internal static (float Start, float End) GrassFade(GrassInstanceBatch batch, float reach)
    {
        float length = batch.LodDistance > 0 ? batch.LodDistance * GrassQuality : reach;
        float start = float.IsFinite(batch.LodFadeStartDistance) && batch.LodFadeStartDistance > 0 ? batch.LodFadeStartDistance * GrassQuality : length * .3f;
        return (start, start + length);
    }

    // The game's lod scale for grass at its highest quality.
    private const float GrassQuality = 1.6f;

    /// <summary>The longest a grass batch is drawn from, whatever it says (RedFury's near-field tier).</summary>
    internal const float GrassReach = 180;

    // A map's instanced data, after its entities, numbered on from them (as Rdr2WorldCatalog numbers them): each grass batch a node
    // whose plants are read when it's wanted, each batch of instanced props a node with its placements.
    private static int AddInstances(Ymap ymap, uint map, Dictionary<uint, GtaArchetype> archetypes, List<WorldLodNode> nodes)
    {
        int index = ymap.Entities.Count;
        for (int g = 0; g < ymap.InstancedData.Grass.Count; g++, index++)
        {
            GrassInstanceBatch batch = ymap.InstancedData.Grass[g];
            if (archetypes.TryGetValue(batch.ArchetypeName.Value, out GtaArchetype? type) && Grass(batch, g, batch.SourceInstanceCount, type, new WorldEntityId(map, index)) is { } node)
                nodes.Add(node);
        }
        foreach (PropInstanceBatch batch in ymap.InstancedData.Props)
        {
            int at = index++;
            if (batch.Instances.Count == 0 || !archetypes.TryGetValue(batch.ArchetypeName.Value, out GtaArchetype? type))
                continue;
            var placements = new List<WorldInstance>(batch.Instances.Count);
            foreach (PropInstance instance in batch.Instances)
            {
                Matrix4x4 t = instance.Transform;
                if (!VectorMath.IsFinite(t))
                    continue;
                placements.Add(new WorldInstance(new Matrix3x4(new(t.M11, t.M21, t.M31, t.M41), new(t.M12, t.M22, t.M32, t.M42), new(t.M13, t.M23, t.M33, t.M43)),
                    Vector3.Transform(type.Center, t), type.Radius * TransformMath.RadiusScale(t)));
            }
            if (placements.Count == 0)
                continue;
            Vector3 min = batch.Bounds.Minimum, max = batch.Bounds.Maximum;
            float distance = Math.Min(batch.LodDistance > 0 ? batch.LodDistance : type.Distance, 30000);
            nodes.Add(new WorldLodNode(new WorldEntityId(map, at), null, type.Asset, Matrix4x4.Identity, (min + max) * .5f,
                (max - min).Length() * .5f + type.Radius, distance, 0, 0)
            {
                Instances = placements.AsReadOnly(),
                ArchetypeFlags = (ulong)type.Flags,
                TimeFlags = type.TimeFlags,
            });
        }
        return index;
    }

    /// <summary>
    /// An interior placed by a map (an MLO instance): the entities of its archetype, and those of the entity sets the
    /// instance turns on by default, each placed in the interior, then where the instance puts the interior (its rotation
    /// as stored, unscaled). Numbered on from <paramref name="next"/>, in the instance's map. They take the instance's
    /// place in the LOD tree: children of its LOD parent (<paramref name="parent"/>, the interior's LOD model), which
    /// gives way to all of them together as it would to the instance (<paramref name="adopted"/> counts the extra
    /// children); none reaches further than the instance does, as the game shows an interior's contents only within
    /// that. Each one is lit as inside, by its own scales of the interior's ambient (<paramref name="ambients"/>), which its
    /// room's timecycle modifiers give it: in room nought too, the limbo, where most have their shell. Interiors only cutscenes show are left out, and so are rooms the outside can't see
    /// into (<see cref="SeenFromOutside"/>). Returns the
    /// next number.
    /// </summary>
    internal static int AddInterior(MloInstanceDef instance, MloArchetypeDef interior, WorldEntityId? parent, uint map, int next, Func<uint, GtaArchetype?> archetypes,
        List<WorldLodNode> nodes, GameTimecycle? timecycle, Dictionary<WorldEntityId, Vector2> ambients,
        Dictionary<WorldEntityId, int> adopted, Dictionary<WorldEntityId, (int Set, int Entity)> interiorEntities,
        (List<GtaInteriorShape> All, Dictionary<uint, int> Of, List<GtaPlacedInterior> Placed) shapes)
    {
        if ((interior.MloFlags & MloInteriorFlags.CutsceneOnly) != 0)
            return next;
        Matrix4x4 placement;
        try
        {
            placement = TransformMath.CreateTrs(instance.Position, QuaternionMath.NormalizeChecked(instance.Rotation), Vector3.One);
        }
        catch (ArgumentException)
        {
            return next;
        }
        if (!shapes.Of.TryGetValue(instance.ArchetypeName.Value, out int shapeNumber))
        {
            shapes.Of[instance.ArchetypeName.Value] = shapeNumber = shapes.All.Count;
            shapes.All.Add(ShapeOf(interior, archetypes));
        }
        GtaInteriorShape shape = shapes.All[shapeNumber];
        shapes.Placed.Add(new GtaPlacedInterior(shapeNumber, placement, map));
        // Which room each entity is in: the rooms name theirs, the portals theirs, and an entity set's say where each of
        // theirs is.
        var rooms = new Dictionary<YmapEntity, MloRoomDef>(ReferenceEqualityComparer.Instance);
        foreach (MloRoomDef room in interior.Rooms)
            foreach (LocalReference<YmapEntity> attached in room.AttachedObjects)
                if (attached.Target is { } held)
                    rooms[held] = room;
        // A portal's objects (its doors) are in the later of its rooms, so never outside.
        foreach (MloPortalDef portal in interior.Portals)
            if (((portal.RoomTo.Target is { } to ? interior.Rooms.IndexOf(to) : -1) > (portal.RoomFrom.Target is { } from ? interior.Rooms.IndexOf(from) : -1)
                ? portal.RoomTo.Target : portal.RoomFrom.Target) is { } side)
                foreach (LocalReference<YmapEntity> attached in portal.AttachedObjects)
                    if (attached.Target is { } held)
                        rooms.TryAdd(held, side);
        // The rooms seen from outside: an interior whose rooms only look out (a set with its own view of outside, as
        // the psychiatrist's office at Vespucci has) shows nothing of them to the world around it.
        HashSet<MloRoomDef> seen = SeenFromOutside(interior);
        var sets = new HashSet<uint>(instance.DefaultEntitySets.Select(name => name.Value));
        // Each with where it is in the interior: its place in the interior's entities, or in an entity set's.
        var contents = interior.Entities.Select((entity, at) => (Entity: entity, Room: rooms.GetValueOrDefault(entity), Set: -1, At: at))
            .Concat(interior.EntitySets.Select((set, number) => (set, number)).Where(pair => sets.Contains(pair.set.Name.Value)).SelectMany(pair => pair.set.Entities
                .Select((item, at) => (item.Entity, Room: item.Location.Room ?? rooms.GetValueOrDefault(item.Entity), Set: pair.number, At: at))));
        float reach = instance.LodDistance > 0 ? instance.LodDistance : interior.LodDistance;
        int placedCount = 0;
        foreach (var (value, room, set, at) in contents)
        {
            int index = next++;
            interiorEntities[new WorldEntityId(map, index)] = (set, at);
            if (value is not EntityDef entity || value is MloInstanceDef || room is not null && !seen.Contains(room)
                || archetypes(entity.ArchetypeName.Value) is not { } type || Place(entity, type, placement) is not { } placed)
                continue;
            // How much of the ambient light it takes, everything in an interior being lit as inside, its shell too, which
            // most have in room 0: all, over what its vertices have baked in, unless its archetype takes the scales;
            // then the interior's own for it, or those of where it is in it.
            ambients[new WorldEntityId(map, index)] = (type.Flags & ArchetypeFlags.UseAmbientScale) == 0 ? Vector2.One
                : entity.AmbientOcclusionMultiplier is >= 0 and < 255 and var natural
                    ? new Vector2(natural, Math.Clamp(entity.ArtificialAmbientOcclusion, 0, 255)) / 255
                    : timecycle is null ? Vector2.UnitX : shape.AmbientScale(room is null ? 0 : Math.Max(interior.Rooms.IndexOf(room), 0), entity.Position, timecycle);
            placedCount++;
            nodes.Add(new WorldLodNode(new WorldEntityId(map, index), parent, type.Asset, placed.Transform, placed.Center, placed.Radius,
                reach > 0 ? Math.Min(placed.Distance, reach) : placed.Distance, 0, 0)
            {
                EntityFlags = (uint)entity.Flags,
                TintValue = entity.TintValue,
                ArchetypeFlags = (ulong)type.Flags,
                TimeFlags = type.TimeFlags,
            });
        }
        if (parent is { } lod)
            adopted[lod] = adopted.GetValueOrDefault(lod) + placedCount - 1;
        return next;
    }

    // An interior's rooms and the openings between them.
    private static GtaInteriorShape ShapeOf(MloArchetypeDef interior, Func<uint, GtaArchetype?> archetypes)
    {
        bool IsDoor(LocalReference<YmapEntity> attached) => attached.Target is EntityDef entity
            && archetypes(entity.ArchetypeName.Value) is { } type && (type.Flags & ArchetypeFlags.DoorPhysics) != 0;
        // Around where everything in it is, its openings too, with some to spare: the rooms' own boxes aren't in its coordinates.
        Vector3 min = new(float.MaxValue), max = new(float.MinValue);
        foreach (Vector3 point in interior.Entities.OfType<EntityDef>().Select(entity => entity.Position).Concat(interior.Portals.SelectMany(portal => portal.Corners)))
            (min, max) = (Vector3.Min(min, point), Vector3.Max(max, point));
        return new(interior.Name.Value, min - new Vector3(4), max + new Vector3(4), [.. interior.Rooms.Select(room => new GtaRoom(room.Bounds.Maximum.Z - room.Bounds.Minimum.Z, room.TimecycleName.Value,
                room.SecondaryTimecycleName.Value, room.Blend, (uint)room.Flags))],
            [.. interior.Portals.Where(portal => portal.Corners.Count == 4 && portal.RoomFrom.Target is not null && portal.RoomTo.Target is not null)
                .Select(portal => new GtaPortal(interior.Rooms.IndexOf(portal.RoomFrom.Target!), interior.Rooms.IndexOf(portal.RoomTo.Target!), (uint)portal.Flags,
                    (portal.Flags & PortalFlags.AllowClosing) != 0 && portal.AttachedObjects.Any(IsDoor),
                    portal.Corners[0], portal.Corners[1], portal.Corners[2], portal.Corners[3]))]);
    }

    /// <summary>
    /// The rooms of an interior seen from outside it: its limbo (room nought, the outside), and every room a portal
    /// opens onto from one seen. A portal is always seen through from its room-from side to its room-to side, and back
    /// only when it isn't one-way, except that the game turns a portal from the limbo round so that it leads from its
    /// room out: a one-way portal to or from the limbo lets its room look out but never lets the outside look in. An
    /// interior without rooms is all outside.
    /// </summary>
    internal static HashSet<MloRoomDef> SeenFromOutside(MloArchetypeDef interior)
    {
        var seen = new HashSet<MloRoomDef>(ReferenceEqualityComparer.Instance);
        if (interior.Rooms.Count == 0)
            return seen;
        MloRoomDef limbo = interior.Rooms[0];
        seen.Add(limbo);
        var next = new Queue<MloRoomDef>(seen);
        while (next.TryDequeue(out MloRoomDef? from))
            foreach (MloPortalDef portal in interior.Portals)
            {
                // The game's ends: the room it leads from (its room-from, or its room-to when that is the limbo) and
                // the one it leads to.
                (MloRoomDef? back, MloRoomDef? ahead) = ReferenceEquals(portal.RoomFrom.Target, limbo)
                    ? (portal.RoomTo.Target, portal.RoomFrom.Target) : (portal.RoomFrom.Target, portal.RoomTo.Target);
                MloRoomDef? to = ReferenceEquals(back, from) ? ahead
                    : ReferenceEquals(ahead, from) && (portal.Flags & PortalFlags.OneWay) == 0 ? back : null;
                if (to is not null && seen.Add(to))
                    next.Enqueue(to);
            }
        return seen;
    }

    // An entity's LOD parent: one of this map's, or (flagged) of its parent map, by its place there.
    private static WorldEntityId? LodParent(EntityDef entity, uint map, uint parentMap) =>
        WorldLodGraph.ParentReference(map, parentMap, entity.Parent.SourceIndex, (uint)entity.Flags);

    /// <summary>
    /// Where an entity is, as the game places it: its rotation decoded, scaled unless it's a fragment, then moved by
    /// <paramref name="parent"/> (an interior's placement; the identity for a map's own); its bounds and its reach (its
    /// own LOD distance, or its archetype's). Null where it can't be placed.
    /// </summary>
    private static (Matrix4x4 Transform, Vector3 Center, float Radius, float Distance)? Place(EntityDef entity, GtaArchetype type, Matrix4x4 parent)
    {
        Matrix4x4 transform;
        try
        {
            Quaternion rotation = GtaMath.DecodeEntityRotation(entity.Rotation, (entity.Flags & YmapEntityFlags.FullMatrix) != 0, type.Animated);
            Vector3 scale = type.Type == ArchetypeAssetType.Fragment ? Vector3.One : new Vector3(entity.ScaleXY, entity.ScaleXY, entity.ScaleZ);
            transform = TransformMath.CreateTrs(entity.Position, rotation, scale) * parent;
        }
        catch (ArgumentException)
        {
            return null;
        }
        float scaleOf = type.Type == ArchetypeAssetType.Fragment ? 1 : Math.Max(Math.Abs(entity.ScaleXY), Math.Abs(entity.ScaleZ));
        Vector3 center = Vector3.Transform(type.Center, transform);
        float radius = type.Radius * scaleOf;
        float distance = entity.LodDistance > 0 ? entity.LodDistance : type.Distance;
        if (!float.IsFinite(distance) || distance <= 0 || !float.IsFinite(center.LengthSquared()) || !float.IsFinite(radius) || radius < 0
            || !VectorMath.IsFinite(transform))
            return null;
        return (transform, center, radius, Math.Min(distance, 30000));
    }
}

/// <summary>GTA V's world index on disk: the nodes as made, read back when the game's archives are as they were.</summary>
internal static class GtaWorldCache
{
    private const uint Magic = 0x57474848; // "HHGW"

    public static void Write(string path, string fingerprint, int maps, IReadOnlyList<WorldLodNode> nodes, IReadOnlyDictionary<WorldEntityId, Vector2> ambients,
        IReadOnlyDictionary<WorldEntityId, (int Set, int Entity)> interiors, IReadOnlyList<TimecycleBox> boxes,
        IReadOnlyDictionary<WorldEntityId, (byte Natural, byte Artificial)> scales, IReadOnlyList<WorldObject> objects,
        (GtaInteriorShape[] Shapes, GtaPlacedInterior[] Placed) rooms = default, IReadOnlyDictionary<WorldAssetKey, WorldMovingObject>? moving = null,
        IReadOnlyDictionary<uint, WorldMapSchedule>? schedules = null, IReadOnlyDictionary<uint, GtaMapGroup>? unused = null)
    {
        string temporary = path + ".tmp";
        using (var writer = new BinaryWriter(File.Create(temporary)))
        {
            writer.Write(Magic);
            writer.Write(fingerprint);
            writer.Write(maps);
            writer.Write(nodes.Count);
            foreach (WorldLodNode node in nodes)
            {
                writer.Write(node.Id.Map);
                writer.Write(node.Id.Index);
                writer.Write(node.Parent is not null);
                if (node.Parent is { } parent)
                {
                    writer.Write(parent.Map);
                    writer.Write(parent.Index);
                }
                Write(writer, node.Asset);
                Matrix4x4 t = node.Transform;
                writer.Write(MemoryMarshal.AsBytes(new ReadOnlySpan<Matrix4x4>(in t)));
                writer.Write(node.Center.X);
                writer.Write(node.Center.Y);
                writer.Write(node.Center.Z);
                writer.Write(node.Radius);
                writer.Write(node.Distance);
                writer.Write(node.ChildDistance);
                writer.Write(node.ExpectedChildren);
                writer.Write(node.EntityFlags);
                writer.Write(node.TintValue);
                writer.Write(node.ArchetypeFlags);
                writer.Write(node.TimeFlags);
                writer.Write(node.Grass is not null);
                if (node.Grass is { } grass)
                {
                    writer.Write(grass.BatchIndex);
                    writer.Write(grass.InstanceCount);
                    Write(writer, grass.ModelCenter);
                    writer.Write(grass.ModelRadius);
                }
                writer.Write(node.Instances.Count);
                foreach (WorldInstance instance in node.Instances)
                {
                    Matrix3x4 rows = instance.TransformRows;
                    foreach (Vector4 row in (ReadOnlySpan<Vector4>)[rows.Row0, rows.Row1, rows.Row2])
                    {
                        writer.Write(row.X);
                        writer.Write(row.Y);
                        writer.Write(row.Z);
                        writer.Write(row.W);
                    }
                    Write(writer, instance.Center);
                    writer.Write(instance.Radius);
                }
            }
            writer.Write(ambients.Count);
            foreach (var (id, ambient) in ambients)
            {
                writer.Write(id.Map);
                writer.Write(id.Index);
                writer.Write(ambient.X);
                writer.Write(ambient.Y);
            }
            writer.Write(interiors.Count);
            foreach (var (id, inside) in interiors)
            {
                writer.Write(id.Map);
                writer.Write(id.Index);
                writer.Write(inside.Set);
                writer.Write(inside.Entity);
            }
            writer.Write(boxes.Count);
            foreach (TimecycleBox box in boxes)
            {
                writer.Write(box.Name);
                Write(writer, box.Min);
                Write(writer, box.Max);
                writer.Write(box.Percentage);
                writer.Write(box.Range);
                writer.Write(box.StartHour);
                writer.Write(box.EndHour);
            }
            writer.Write(scales.Count);
            foreach (var (id, scale) in scales)
            {
                writer.Write(id.Map);
                writer.Write(id.Index);
                writer.Write(scale.Natural);
                writer.Write(scale.Artificial);
            }
            // The files that define them, each once: thousands are from the same one.
            string[] sources = [.. objects.Select(placeable => placeable.Source).Distinct()];
            var sourceIndex = sources.Index().ToDictionary(entry => entry.Item, entry => entry.Index, StringComparer.Ordinal);
            writer.Write(sources.Length);
            foreach (string source in sources)
                writer.Write(source);
            writer.Write(objects.Count);
            foreach (WorldObject placeable in objects)
            {
                writer.Write(placeable.Hash);
                writer.Write(placeable.Name);
                Write(writer, placeable.Asset);
                writer.Write(placeable.Radius);
                writer.Write(sourceIndex[placeable.Source]);
                Write(writer, placeable.Center);
                writer.Write(placeable.Distance);
                writer.Write(placeable.Flags);
                writer.Write(placeable.TimeFlags);
                writer.Write(placeable.FixedSize);
                writer.Write(placeable.Animated);
            }
            GtaInteriorShape[] shapes = rooms.Shapes ?? [];
            writer.Write(shapes.Length);
            foreach (GtaInteriorShape shape in shapes)
            {
                writer.Write(shape.Name);
                Write(writer, shape.Min);
                Write(writer, shape.Max);
                writer.Write(shape.Rooms.Length);
                foreach (GtaRoom room in shape.Rooms)
                {
                    writer.Write(room.Height);
                    writer.Write(room.Primary);
                    writer.Write(room.Secondary);
                    writer.Write(room.Blend);
                    writer.Write(room.Flags);
                }
                writer.Write(shape.Portals.Length);
                foreach (GtaPortal portal in shape.Portals)
                {
                    writer.Write(portal.From);
                    writer.Write(portal.To);
                    writer.Write(portal.Flags);
                    writer.Write(portal.Shut);
                    Write(writer, portal.A);
                    Write(writer, portal.B);
                    Write(writer, portal.C);
                    Write(writer, portal.D);
                }
            }
            GtaPlacedInterior[] placed = rooms.Placed ?? [];
            writer.Write(placed.Length);
            foreach (GtaPlacedInterior interior in placed)
            {
                writer.Write(interior.Shape);
                Matrix4x4 t = interior.Transform;
                Write(writer, new Vector3(t.M11, t.M12, t.M13));
                Write(writer, new Vector3(t.M21, t.M22, t.M23));
                Write(writer, new Vector3(t.M31, t.M32, t.M33));
                Write(writer, t.Translation);
                writer.Write(interior.Map);
            }
            writer.Write(moving?.Count ?? 0);
            foreach (var (model, own) in moving ?? new Dictionary<WorldAssetKey, WorldMovingObject>())
            {
                Write(writer, model);
                writer.Write(own.Name);
                writer.Write(own.Clips);
                writer.Write(own.Bones);
                writer.Write(own.Textures);
            }
            writer.Write(schedules?.Count ?? 0);
            foreach (var (map, schedule) in schedules ?? new Dictionary<uint, WorldMapSchedule>())
            {
                writer.Write(map);
                writer.Write(schedule.Hours);
                // Less than none for one there in any weather.
                writer.Write(schedule.Weathers?.Count ?? -1);
                foreach (uint weather in schedule.Weathers ?? [])
                    writer.Write(weather);
            }
            writer.Write(unused?.Count ?? 0);
            foreach (var (map, group) in unused ?? new Dictionary<uint, GtaMapGroup>())
            {
                writer.Write(map);
                writer.Write((byte)group);
            }
        }
        File.Move(temporary, path, overwrite: true);
    }

    private static void Write(BinaryWriter writer, Vector3 value)
    {
        writer.Write(value.X);
        writer.Write(value.Y);
        writer.Write(value.Z);
    }

    private static void Write(BinaryWriter writer, WorldAssetKey asset)
    {
        writer.Write(asset.Hash);
        writer.Write(asset.Extension);
        writer.Write(asset.Member);
        writer.Write(asset.TextureDictionary);
    }

    private const int AssetSize = 13, TransformSize = 64, InstanceSize = 64;

    // Past a node, as ReadNode reads it.
    private static void SkipNode(CacheReader reader)
    {
        reader.Skip(8);
        if (reader.ReadBoolean())
            reader.Skip(8);
        reader.Skip(AssetSize + TransformSize + 12 + 16 + 20);
        if (reader.ReadBoolean())
            reader.Skip(24);
        int instances = reader.ReadInt32();
        if (instances is < 0 or > 1_000_000)
            throw new InvalidDataException("A cached node has no such number of placements.");
        reader.Skip(instances * InstanceSize);
    }

    private static WorldLodNode ReadNode(CacheReader reader)
    {
        var id = new WorldEntityId(reader.ReadUInt32(), reader.ReadInt32());
        WorldEntityId? parent = reader.ReadBoolean() ? new WorldEntityId(reader.ReadUInt32(), reader.ReadInt32()) : null;
        WorldAssetKey asset = ReadAsset(reader);
        var transform = reader.Read<Matrix4x4>();
        var center = Read(reader);
        float radius = reader.ReadSingle(), distance = reader.ReadSingle(), childDistance = reader.ReadSingle();
        int children = reader.ReadInt32();
        uint flags = reader.ReadUInt32(), tint = reader.ReadUInt32();
        ulong archetypeFlags = reader.ReadUInt64();
        uint timeFlags = reader.ReadUInt32();
        WorldGrassBatch? grass = reader.ReadBoolean() ? new WorldGrassBatch(reader.ReadInt32(), reader.ReadInt32(), Read(reader), reader.ReadSingle()) : null;
        WorldInstance[] placements = reader.ReadInt32() is > 0 and var instances ? new WorldInstance[instances] : [];
        for (int i = 0; i < placements.Length; i++)
            placements[i] = new WorldInstance(new Matrix3x4(reader.Read<Vector4>(), reader.Read<Vector4>(), reader.Read<Vector4>()), Read(reader), reader.ReadSingle());
        return new WorldLodNode(id, parent, asset, transform, center, radius, distance, childDistance, children)
        {
            EntityFlags = flags,
            TintValue = tint,
            ArchetypeFlags = archetypeFlags,
            TimeFlags = timeFlags,
            Grass = grass,
            Instances = placements,
        };
    }

    // What BinaryWriter wrote, from memory: a value at a time through a stream took longer than making what's read of it.
    private sealed class CacheReader(byte[] data, int position)
    {
        public int Position => position;

        public void Skip(int bytes) => position = checked(position + bytes);

        public T Read<T>()
            where T : unmanaged
        {
            T value = MemoryMarshal.Read<T>(data.AsSpan(position));
            position += Unsafe.SizeOf<T>();
            return value;
        }

        public byte ReadByte() => Read<byte>();
        public bool ReadBoolean() => Read<byte>() != 0;
        public int ReadInt32() => Read<int>();
        public uint ReadUInt32() => Read<uint>();
        public ulong ReadUInt64() => Read<ulong>();
        public float ReadSingle() => Read<float>();

        public string ReadString()
        {
            int length = 0;
            for (int shift = 0; shift < 35; shift += 7)
            {
                byte part = ReadByte();
                length |= (part & 0x7F) << shift;
                if (part < 0x80)
                    break;
            }
            string text = System.Text.Encoding.UTF8.GetString(data.AsSpan(position, length));
            position += length;
            return text;
        }
    }

    private static WorldAssetKey ReadAsset(CacheReader reader) => new(reader.ReadUInt32(), reader.ReadByte(), reader.ReadUInt32(), reader.ReadUInt32());

    private static Vector3 Read(CacheReader reader) => reader.Read<Vector3>();

    /// <summary>The cached index; null when there's none for the game as it is, or it can't be read.</summary>
    public static (int Maps, WorldLodNode[] Nodes, Dictionary<WorldEntityId, Vector2> Ambients, Dictionary<WorldEntityId, (int Set, int Entity)> Interiors,
        TimecycleBox[] Boxes, Dictionary<WorldEntityId, (byte Natural, byte Artificial)> Scales, WorldObject[] Objects,
        (GtaInteriorShape[] Shapes, GtaPlacedInterior[] Placed) Rooms, Dictionary<WorldAssetKey, WorldMovingObject> Moving,
        Dictionary<uint, WorldMapSchedule> Schedules, Dictionary<uint, GtaMapGroup> Unused)? Read(
        string path, string fingerprint)
    {
        try
        {
            byte[] data;
            using (FileStream file = File.OpenRead(path))
            {
                // What it starts with says whether it's this game's, before the rest is read.
                using var start = new BinaryReader(file);
                if (start.ReadUInt32() != Magic || start.ReadString() != fingerprint)
                    return null;
                data = GC.AllocateUninitializedArray<byte>(checked((int)(file.Length - file.Position)));
                file.ReadExactly(data);
            }
            var reader = new CacheReader(data, 0);
            int maps = reader.ReadInt32(), count = reader.ReadInt32();
            if (count is < 0 or > 50_000_000)
                return null;
            // Where each run of nodes starts, then the nodes, on every core: they're most of it.
            const int Run = 16 * 1024;
            var starts = new int[(count + Run - 1) / Run];
            for (int i = 0; i < count; i++)
            {
                if (i % Run == 0)
                    starts[i / Run] = reader.Position;
                SkipNode(reader);
            }
            var nodes = new WorldLodNode[count];
            Parallel.For(0, starts.Length, run =>
            {
                var own = new CacheReader(data, starts[run]);
                for (int i = run * Run, end = Math.Min(i + Run, count); i < end; i++)
                    nodes[i] = ReadNode(own);
            });
            int rooms = reader.ReadInt32();
            if (rooms is < 0 or > 10_000_000)
                return null;
            var ambients = new Dictionary<WorldEntityId, Vector2>(rooms);
            for (int i = 0; i < rooms; i++)
                ambients[new WorldEntityId(reader.ReadUInt32(), reader.ReadInt32())] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
            int placed = reader.ReadInt32();
            if (placed is < 0 or > 10_000_000)
                return null;
            var interiors = new Dictionary<WorldEntityId, (int Set, int Entity)>(placed);
            for (int i = 0; i < placed; i++)
                interiors[new WorldEntityId(reader.ReadUInt32(), reader.ReadInt32())] = (reader.ReadInt32(), reader.ReadInt32());
            int boxCount = reader.ReadInt32();
            if (boxCount is < 0 or > 10_000_000)
                return null;
            var boxes = new TimecycleBox[boxCount];
            for (int i = 0; i < boxCount; i++)
                boxes[i] = new TimecycleBox(reader.ReadUInt32(), Read(reader), Read(reader), reader.ReadSingle(), reader.ReadSingle(), reader.ReadInt32(), reader.ReadInt32());
            int scaled = reader.ReadInt32();
            if (scaled is < 0 or > 50_000_000)
                return null;
            var scales = new Dictionary<WorldEntityId, (byte Natural, byte Artificial)>(scaled);
            for (int i = 0; i < scaled; i++)
                scales[new WorldEntityId(reader.ReadUInt32(), reader.ReadInt32())] = (reader.ReadByte(), reader.ReadByte());
            int sourceCount = reader.ReadInt32();
            if (sourceCount is < 0 or > 1_000_000)
                return null;
            var sources = new string[sourceCount];
            for (int i = 0; i < sourceCount; i++)
                sources[i] = reader.ReadString();
            int placeable = reader.ReadInt32();
            if (placeable is < 0 or > 10_000_000)
                return null;
            var objects = new WorldObject[placeable];
            for (int i = 0; i < placeable; i++)
                objects[i] = new WorldObject(reader.ReadUInt32(), reader.ReadString(), ReadAsset(reader), reader.ReadSingle(), sources[reader.ReadInt32()])
                {
                    Center = Read(reader),
                    Distance = reader.ReadSingle(),
                    Flags = reader.ReadUInt64(),
                    TimeFlags = reader.ReadUInt32(),
                    FixedSize = reader.ReadBoolean(),
                    Animated = reader.ReadBoolean(),
                };
            var shapes = new GtaInteriorShape[reader.ReadInt32()];
            for (int i = 0; i < shapes.Length; i++)
            {
                uint shapeName = reader.ReadUInt32();
                Vector3 min = Read(reader), max = Read(reader);
                var shapeRooms = new GtaRoom[reader.ReadInt32()];
                for (int room = 0; room < shapeRooms.Length; room++)
                    shapeRooms[room] = new GtaRoom(reader.ReadSingle(), reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadSingle(), reader.ReadUInt32());
                var portals = new GtaPortal[reader.ReadInt32()];
                for (int portal = 0; portal < portals.Length; portal++)
                    portals[portal] = new GtaPortal(reader.ReadInt32(), reader.ReadInt32(), reader.ReadUInt32(), reader.ReadBoolean(),
                        Read(reader), Read(reader), Read(reader), Read(reader));
                shapes[i] = new GtaInteriorShape(shapeName, min, max, shapeRooms, portals);
            }
            var placedInteriors = new GtaPlacedInterior[reader.ReadInt32()];
            for (int i = 0; i < placedInteriors.Length; i++)
            {
                int shape = reader.ReadInt32();
                Vector3 x = Read(reader), y = Read(reader), z = Read(reader), at = Read(reader);
                placedInteriors[i] = new GtaPlacedInterior(shape, new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, at.X, at.Y, at.Z, 1), reader.ReadUInt32());
            }
            var moving = new Dictionary<WorldAssetKey, WorldMovingObject>();
            for (int i = reader.ReadInt32(); i > 0; i--)
                moving[ReadAsset(reader)] = new WorldMovingObject(reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadBoolean(), reader.ReadBoolean());
            var schedules = new Dictionary<uint, WorldMapSchedule>();
            for (int i = reader.ReadInt32(); i > 0; i--)
            {
                uint map = reader.ReadUInt32(), hours = reader.ReadUInt32();
                uint[]? weathers = reader.ReadInt32() is >= 0 and var listed ? new uint[listed] : null;
                for (int weather = 0; weather < weathers?.Length; weather++)
                    weathers[weather] = reader.ReadUInt32();
                schedules[map] = new WorldMapSchedule(hours, weathers);
            }
            var unused = new Dictionary<uint, GtaMapGroup>();
            for (int i = reader.ReadInt32(); i > 0; i--)
                unused[reader.ReadUInt32()] = (GtaMapGroup)reader.ReadByte();
            return (maps, nodes, ambients, interiors, boxes, scales, objects, (shapes, placedInteriors), moving, schedules, unused);
        }
        // What a run of nodes throws comes together from all of them.
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or IndexOutOfRangeException
            or OverflowException or AggregateException)
        {
            return null;
        }
    }
}
