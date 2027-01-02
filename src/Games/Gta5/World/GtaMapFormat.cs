using System.Numerics;
using CommonFury;
using CommonFury.Assets;
using CommonFury.Hashing;
using CommonFury.Numerics;
using FiveFury;
using FiveFury.Extensions;
using FiveFury.Resources;
using FiveFury.Ymap;
using HikariHopper.Core;
using GtaMath = FiveFury.Numerics.GtaMath;

namespace HikariHopper.Games.Gta5.World;

/// <summary>GTA V's maps: YMAPs, for an edition of the game.</summary>
internal sealed class GtaMapFormat(GameTarget target) : MapFormat
{
    // What one placed isn't, whatever it was copied from: stood in for by a model of another map's, or tilted until
    // it's stood so (Stand).
    private const YmapEntityFlags NotNew = YmapEntityFlags.LodIsInParentMapData | YmapEntityFlags.FullMatrix;

    // How far down a low-detail model goes that's left with nothing to stand in for.
    private const float Underground = 1000;

    // Less tilt than this, from a turn about the vertical in floats, is none.
    private const float Upright = 1e-5f;

    public override string Extension => ".ymap";

    public override ProjectFileKind KindOf(string extension) => extension switch
    {
        ".ytyp" => ProjectFileKind.Archetypes,
        ".ydr" => ProjectFileKind.Drawable,
        ".ydd" => ProjectFileKind.DrawableDictionary,
        ".yft" => ProjectFileKind.Fragment,
        ".ytd" => ProjectFileKind.Textures,
        ".ybn" => ProjectFileKind.Collision,
        ".ynv" => ProjectFileKind.Navmesh,
        ".ymf" => ProjectFileKind.Manifest,
        _ => base.KindOf(extension),
    };

    public override GameEditionInfo? EditionOf(string file)
    {
        string extension = Path.GetExtension(file).ToLowerInvariant();
        if (!Converts(extension))
            return null;
        Span<byte> start = stackalloc byte[ResourceHeader.ByteSize];
        using (FileStream stream = new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1))
            if (stream.ReadAtLeast(start, start.Length, throwOnEndOfStream: false) < start.Length)
                return null;
        return GtaConversion.TargetOf(extension, start) is { } own ? GameCatalog.Edition(Gta5Game.EditionOf(own)) : null;
    }

    public override GameEditionInfo? ConvertsTo(GameEditionInfo edition) =>
        GameCatalog.Edition(Gta5Game.EditionOf(Gta5Game.TargetOf(edition.Id) == GameTarget.Legacy ? GameTarget.Enhanced : GameTarget.Legacy));

    public override bool Converts(string extension) => GtaConversion.Differs(extension);

    public override byte[]? Convert(string name, byte[] data, GameEditionInfo to) => GtaConversion.Convert(name, data, Gta5Game.TargetOf(to.Id));

    public override string ProblemIn(Exception error) =>
        error is ValidationException { Report: var report } && report.Diagnostics.FirstOrDefault(issue => issue.Severity == DiagnosticSeverity.Error) is { } first ? first.Message : error.Message;

    public override uint NewFlags => (uint)(YmapEntityFlags.LightsCastStaticShadows | YmapEntityFlags.LightsCastDynamicShadows);

    public override MapFlags Flags { get; } = new(
        [
            new("Shadows", (uint)YmapEntityFlags.DontRenderInShadows, (uint)YmapEntityFlags.OnlyRenderInShadows, "Hidden: it casts no shadow. Only: its shadow is seen, not the object.", "DONT_RENDER_IN_SHADOWS", "ONLY_RENDER_IN_SHADOWS"),
            new("Reflections", (uint)YmapEntityFlags.DontRenderInReflections, (uint)YmapEntityFlags.OnlyRenderInReflections, "What cars, windows and other shiny things reflect. Hidden here, it’s hidden in mirrors too.", "DONT_RENDER_IN_REFLECTIONS", "ONLY_RENDER_IN_REFLECTIONS"),
            new("Water", (uint)YmapEntityFlags.DontRenderInWaterReflections, (uint)YmapEntityFlags.OnlyRenderInWaterReflections, "What water reflects.", "DONT_RENDER_IN_WATER_REFLECTIONS", "ONLY_RENDER_IN_WATER_REFLECTIONS"),
            new("Mirrors", (uint)YmapEntityFlags.DontRenderInMirrorReflections, (uint)YmapEntityFlags.OnlyRenderInMirrorReflections, "What mirrors show.", "DONT_RENDER_IN_MIRROR_REFLECTIONS", "ONLY_RENDER_IN_MIRROR_REFLECTIONS"),
        ],
        [
            new("Lights",
            [
                new("Cast shadows from fixed things", (uint)YmapEntityFlags.LightsCastStaticShadows, "Buildings and other things that never move cast shadows in its lights.", "LIGHTS_CAST_STATIC_SHADOWS"),
                new("Cast shadows from moving things", (uint)YmapEntityFlags.LightsCastDynamicShadows, "People, vehicles and loose objects cast shadows in its lights.", "LIGHTS_CAST_DYNAMIC_SHADOWS"),
                new("Stay on day and night", (uint)YmapEntityFlags.LightsIgnoreDayNightSettings, "Its lights are on whatever hours they’re set to.", "LIGHTS_IGNORE_DAY_NIGHT_SETTINGS"),
            ]),
            new("Behaviour",
            [
                new("Fixed in place", (uint)YmapEntityFlags.IsFixed, "Nothing can push it or knock it over.", "IS_FIXED"),
                new("No collision", (uint)YmapEntityFlags.DontInstanceCollision, "Its own collision isn’t used; the map’s collision files still are.", "DONT_INSTANCE_COLLISION"),
                new("No people spawn on it", (uint)YmapEntityFlags.DoesNotSpawnPeds, "Its spawn points, a bench’s seats say, aren’t used.", "DOESNOTSPAWNPEDS"),
                new("Doesn’t touch water", (uint)YmapEntityFlags.DoesNotTouchWater, "Drawn as something that’s never under water.", "DOESNOTTOUCHWATER"),
                new("Loads after everything else", (uint)YmapEntityFlags.StreamLowPriority, "The rest of the map is loaded before it.", "STREAM_LOWPRIORITY"),
            ]),
        ],
        (uint)(YmapEntityFlags.FullMatrix | YmapEntityFlags.LodIsInParentMapData | YmapEntityFlags.LodAdoptMe | YmapEntityFlags.IsInteriorLod));

    public override IReadOnlyList<string> Priorities { get; } = ["Required", "Optional high", "Optional medium", "Optional low"];

    public override IReadOnlyList<MapFlag> OwnFlags { get; } =
    [
        new("Loaded only by scripts", (uint)YmapFlags.ManualStreamOnly, "The game doesn’t load it on its own as you get near: a script does.", "MANUAL_STREAM_ONLY"),
        new("Parent of other maps", (uint)YmapFlags.IsParent, "It has the low-detail models of other maps’ entities.", "IS_PARENT"),
    ];

    public override IReadOnlyList<PartField> Fields(MapContent content) => GtaMapParts.Kinds.FirstOrDefault(kind => kind.Content == content)?.Fields ?? [];

    public override IReadOnlyList<object> Kept(MapContent content, IReadOnlyList<object> before, IReadOnlyList<object> values) => GtaMapParts.Kinds.First(kind => kind.Content == content).Kept(before, values);

    public override MapSheet Describe(EditedMap map)
    {
        Ymap ymap = Made(map, light: true);
        return new MapSheet(new MapValues
        {
            Parent = ymap.Parent.Value,
            Flags = (uint)ymap.Flags,
            Extents = ExtentsOf(map),
            Entities = new(ymap.EntityExtents.Minimum, ymap.EntityExtents.Maximum),
            Streaming = new(ymap.StreamingExtents.Minimum, ymap.StreamingExtents.Maximum),
            Physics = [.. ymap.PhysicsDictionaries.Select(name => name.Value)],
            Block = new() { Name = ymap.Block.Name, Owner = ymap.Block.Owner, ExportedBy = ymap.Block.ExportedBy, Time = ymap.Block.Time },
        }, [.. Contents.Where(content => ymap.ContentFlags.HasFlag(content.Flag)).Select(content => content.Name)],
            ymap.Entities.Count(entity => entity is EntityDef { Parent.Kind: EntityParentKind.ParentMap }));
    }

    private static readonly (YmapContentFlags Flag, string Name)[] Contents =
    [
        (YmapContentFlags.EntitiesHd, "HD Entities"),
        (YmapContentFlags.EntitiesLod, "LOD Entities"),
        (YmapContentFlags.EntitiesContainerLod, "Container LODs"),
        (YmapContentFlags.EntitiesCritical, "Critical Entities"),
        (YmapContentFlags.Mlo, "MLO Instances"),
        (YmapContentFlags.InstanceList, "Instance Batches"),
        (YmapContentFlags.LodLights, "LOD Lights"),
        (YmapContentFlags.DistantLodLights, "Distant LOD Lights"),
        (YmapContentFlags.Occluder, "Occluders"),
        (YmapContentFlags.EntitiesUsingPhysics, "Physics"),
        (YmapContentFlags.BlockInfo, "Block"),
    ];

    // A new map's are worked out, and one opened has its own, until the user says.
    private static MapExtents ExtentsOf(EditedMap map) => map.Values?.Extents ?? (map.Data is null ? MapExtents.Measured : MapExtents.Kept);

    public override byte[] Write(EditedMap map)
    {
        try
        {
            Ymap ymap = Made(map);
            return ymap.Write(map.FromFile ? ymap.SourceTarget ?? target : target);
        }
        catch (InvalidOperationException error)
        {
            // FiveFury's report of what in it can't be written.
            throw new InvalidDataException(error.Message, error);
        }
    }

    public override MapContents Read(byte[] data, Func<uint, WorldObject?> find)
    {
        Ymap ymap = Ymap.Read(data);
        var indexes = new Dictionary<YmapEntity, int>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < ymap.Entities.Count; i++)
            indexes[ymap.Entities[i]] = i;
        var entities = new List<MapEntity>(ymap.Entities.Count);
        for (int i = 0; i < ymap.Entities.Count; i++)
        {
            if (ymap.Entities[i] is not EntityDef entity || entity is MloInstanceDef)
                continue;
            WorldObject? item = find(entity.ArchetypeName.Value);
            Matrix4x4 transform;
            try
            {
                Quaternion rotation = GtaMath.DecodeEntityRotation(entity.Rotation, entity.Flags.HasFlag(YmapEntityFlags.FullMatrix), item?.Animated == true);
                transform = TransformMath.CreateTrs(entity.Position, rotation, item?.FixedSize == true ? Vector3.One : new Vector3(entity.ScaleXY, entity.ScaleXY, entity.ScaleZ));
            }
            catch (ArgumentException)
            {
                // It stands nowhere: left in the map as it is.
                continue;
            }
            (uint, int)? parent = entity.Parent.Kind switch
            {
                EntityParentKind.Local when entity.Parent.Entity is { } local => (0u, indexes[local]),
                EntityParentKind.ParentMap => (ymap.Parent.Value, entity.Parent.Index),
                _ => null,
            };
            entities.Add(new MapEntity(i, entity.ArchetypeName.Value, transform, entity.LodDistance, entity.ChildLodDistance, (int)Math.Min(entity.NumberOfChildren, int.MaxValue), parent)
            {
                Flags = (uint)entity.Flags,
                Tint = entity.TintValue,
                Light = ((byte)Math.Clamp(entity.AmbientOcclusionMultiplier, 0, 255), (byte)Math.Clamp(entity.ArtificialAmbientOcclusion, 0, 255)),
                Level = entity.LodLevel switch
                {
                    YmapLodLevel.Hd => "HD",
                    YmapLodLevel.OrphanHd => "Orphan HD",
                    _ => entity.LodLevel.ToString().ToUpperInvariant(),
                },
                Priority = (int)entity.PriorityLevel,
                Guid = entity.Guid,
                Extensions = [.. entity.Extensions.Select(NameOf)],
            });
        }
        MapPart[] parts = [.. GtaMapParts.Kinds.SelectMany(kind => kind.Read(ymap))];
        Lighten(data, ymap);
        return new MapContents(ymap.Entities.Count, entities)
        {
            Parent = ymap.Parent.Value,
            Parts = parts,
        };
    }

    // The maps read that have thousands of instances, without them: what a map says of itself is asked for again with each
    // change, and they'd take most of the time.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<byte[], byte[]> Lightened = [];

    private const int ManyInstances = 2000;

    // What's read is of no use after.
    private void Lighten(byte[] data, Ymap ymap)
    {
        if (ymap.InstancedData.Grass.Sum(batch => batch.Instances.Count) + ymap.InstancedData.Props.Sum(batch => batch.Instances.Count) < ManyInstances)
            return;
        ymap.InstancedData.Grass.ForEach(batch => batch.Instances.Clear());
        ymap.InstancedData.Props.ForEach(batch => batch.Instances.Clear());
        try
        {
            Lightened.AddOrUpdate(data, ymap.Write(target));
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or NotSupportedException)
        {
            Serilog.Log.Debug(error, "Couldn't leave a map's instances out");
        }
    }

    // An extension by its kind, in words: a ParticleEffectExtension is a particle effect.
    private static string NameOf(MapExtension extension)
    {
        string kind = extension is GenericExtension or UnsupportedExtension ? "Other" : extension.GetType().Name.Replace("Extension", "");
        var name = new System.Text.StringBuilder();
        foreach (char letter in kind)
            name.Append(name.Length > 0 && char.IsUpper(letter) ? $" {char.ToLowerInvariant(letter)}" : letter);
        return name.ToString();
    }

    /// <summary>
    /// The map with what the user did to it: a new one, or the one opened, read again from its file. Each object placed
    /// is an entity of its own, which no lower-detail model takes the place of from afar.
    /// </summary>
    /// <param name="light">Whether it can be without its batches' instances: to be looked at, not written.</param>
    internal Ymap Made(EditedMap map, bool light = false)
    {
        bool opened = map.Data is not null;
        Ymap ymap = opened ? Ymap.Read(light && Lightened.TryGetValue(map.Data!, out byte[]? small) ? small : map.Data) : new Ymap { Name = new Hash32(map.Name) };
        YmapEntity[] original = [.. ymap.Entities];
        MloInstanceDef[] interiors = [.. original.OfType<MloInstanceDef>()];
        foreach (GtaMapParts.Kind kind in GtaMapParts.Kinds)
            if (map.Parts.Any(part => part.Content == kind.Content && part.Changed) || map.RemovedParts.Any(part => part.Content == kind.Content))
                kind.Writing(ymap)(map.Parts.Where(part => part.Content == kind.Content), map.RemovedParts.Where(part => part.Content == kind.Content));
        var bounds = new Dictionary<EntityDef, Aabb3>(ReferenceEqualityComparer.Instance);
        foreach (PlacedObject placed in map.Objects)
        {
            if (placed.Entity is { } own)
            {
                if (!placed.Changed)
                    continue;
                var entity = (EntityDef)original[own.Index];
                (ObjectValues now, ObjectValues was) = (placed.Values, placed.OriginalValues);
                if (now.Distance != was.Distance)
                    entity.LodDistance = now.Distance;
                if (now.Natural != was.Natural)
                    entity.AmbientOcclusionMultiplier = now.Natural;
                if (now.Artificial != was.Artificial)
                    entity.ArtificialAmbientOcclusion = now.Artificial;
                if (now.Flags != was.Flags)
                    entity.Flags = (YmapEntityFlags)(now.Flags & ~Flags.Kept) | entity.Flags & (YmapEntityFlags)Flags.Kept;
                if (now.Tint != was.Tint)
                    entity.TintValue = now.Tint;
                if (now.Priority != was.Priority)
                    entity.PriorityLevel = (YmapPriorityLevel)now.Priority;
                if (now.ChildDistance != was.ChildDistance)
                    entity.ChildLodDistance = now.ChildDistance;
                if (now.Guid != was.Guid)
                    entity.Guid = now.Guid;
                if (placed.Moved)
                    Stand(entity, placed, placed.Original);
                bounds[entity] = Around(placed);
                continue;
            }
            var added = new EntityDef
            {
                ArchetypeName = new Hash32(placed.Item.Hash),
                Flags = (YmapEntityFlags)placed.Values.Flags & ~NotNew,
                Guid = placed.Values.Guid,
                LodDistance = Math.Clamp(placed.Values.Distance, 1, 30000),
                AmbientOcclusionMultiplier = placed.Values.Natural,
                ArtificialAmbientOcclusion = placed.Values.Artificial,
                TintValue = placed.Values.Tint,
                LodLevel = YmapLodLevel.OrphanHd,
                PriorityLevel = (YmapPriorityLevel)placed.Values.Priority,
            };
            Stand(added, placed, null);
            ymap.Entities.Add(added);
            bounds[added] = Around(placed);
        }
        // A low-detail model gives way up close to as many as it counts, once they're all there; one that counts none
        // never does. Other maps can know those after it by their places, so one left with none stays, far underground.
        foreach ((int index, int gone) in map.ChildrenGone)
            if (original[index] is EntityDef { NumberOfChildren: > 0 } parent)
            {
                parent.NumberOfChildren -= (uint)Math.Min(gone, parent.NumberOfChildren);
                if (parent.NumberOfChildren == 0)
                    parent.Position -= new Vector3(0, 0, Underground);
            }
        HashSet<YmapEntity> removed = new(map.Removed.Select(gone => original[gone.Entity!.Index]), ReferenceEqualityComparer.Instance);
        ymap.Entities.RemoveAll(removed.Contains);
        if (map.RemovedParts.Count > 0)
            Empty(ymap);
        if (opened && map.Renamed)
            ymap.Name = new Hash32(map.Name);
        if (map.Values is { } values)
            Say(ymap, values);
        if (!opened)
            ymap.RecalculateContentFlags();
        else if (map.Objects.Any(placed => placed.Entity is null))
            ymap.ContentFlags |= YmapContentFlags.EntitiesHd;
        switch (ExtentsOf(map))
        {
            case MapExtents.Measured:
                foreach (PlacedObject placed in map.Objects)
                    if (placed is { Entity: { } own, Known: true })
                        bounds.TryAdd((EntityDef)original[own.Index], Around(placed));
                foreach (MapPart part in map.Parts)
                    if (part.Interior is { } interior && map.InteriorBoxes.TryGetValue(interior, out MapBox box))
                        bounds.TryAdd(interiors[part.Index], new Aabb3(box.Min, box.Max));
                Measure(ymap, bounds);
                break;
            case MapExtents.Typed:
                (ymap.EntityExtents, ymap.StreamingExtents) = (new(map.Values!.Entities.Min, map.Values.Entities.Max), new(map.Values.Streaming.Min, map.Values.Streaming.Max));
                break;
            default:
                // The game's own bounds hold more than its objects' spheres say: they only grow, to hold what was moved or added.
                foreach ((EntityDef entity, Aabb3 box) in bounds)
                {
                    ymap.EntityExtents = Grown(ymap.EntityExtents, box, 0);
                    ymap.StreamingExtents = Grown(ymap.StreamingExtents, box, Math.Max(entity.LodDistance, 0));
                }
                break;
        }
        return ymap;
    }

    // What a map no longer has any of, it doesn't say it has.
    private static void Empty(Ymap ymap)
    {
        if (ymap.Entities.Count == 0)
            ymap.ContentFlags &= ~(YmapContentFlags.EntitiesHd | YmapContentFlags.EntitiesLod | YmapContentFlags.EntitiesContainerLod | YmapContentFlags.EntitiesCritical);
        if (!ymap.Entities.OfType<MloInstanceDef>().Any())
            ymap.ContentFlags &= ~YmapContentFlags.Mlo;
        if (ymap.InstancedData.Grass.Count + ymap.InstancedData.Props.Count == 0)
            ymap.ContentFlags &= ~YmapContentFlags.InstanceList;
        if (ymap.BoxOccluders.Count + ymap.OccludeModels.Count == 0)
            ymap.ContentFlags &= ~YmapContentFlags.Occluder;
    }

    // What the user has a map say of itself, but for its extents.
    private static void Say(Ymap ymap, MapValues values)
    {
        ymap.Parent = new Hash32(values.Parent);
        ymap.Flags = (YmapFlags)values.Flags;
        ymap.PhysicsDictionaries.Clear();
        ymap.PhysicsDictionaries.AddRange(values.Physics.Select(name => new Hash32(name)));
        ymap.ContentFlags = ymap.ContentFlags & ~YmapContentFlags.EntitiesUsingPhysics | (values.Physics.Count > 0 ? YmapContentFlags.EntitiesUsingPhysics : 0);
        (ymap.Block.Name, ymap.Block.Owner, ymap.Block.ExportedBy, ymap.Block.Time) = (values.Block.Name, values.Block.Owner, values.Block.ExportedBy, values.Block.Time);
        if (values.Block != new MapBlock())
            ymap.ContentFlags |= YmapContentFlags.BlockInfo;
    }

    // Works out a map's extents from everything in it. One whose size isn't known is taken to be anywhere it was within.
    private static void Measure(Ymap ymap, Dictionary<EntityDef, Aabb3> bounds)
    {
        Aabb3 was = ymap.EntityExtents;
        ymap.RecalculateExtents(entity => bounds.GetValueOrDefault(entity, was));
        // Batches are seen from a distance too.
        foreach (InstanceBatch batch in ymap.InstancedData.Props.Cast<InstanceBatch>().Concat(ymap.InstancedData.Grass))
            ymap.StreamingExtents = Grown(ymap.StreamingExtents, batch.Bounds, batch.LodDistance);
    }

    // An entity where an object stands; one only moved keeps its rotation and scale as they were written.
    private static void Stand(EntityDef entity, PlacedObject placed, Matrix4x4? before)
    {
        entity.Position = placed.Transform.Translation;
        if (before is { } was && (was with { Translation = default }) == (placed.Transform with { Translation = default }))
            return;
        (entity.Rotation, bool tilted) = Stored(placed.Rotation, placed.Item.Animated);
        if (tilted)
            entity.Flags |= YmapEntityFlags.FullMatrix;
        (float xy, float z) = placed.Item.FixedSize ? (entity.ScaleXY, entity.ScaleZ) : placed.Scale;
        (entity.ScaleXY, entity.ScaleZ) = (Whole(xy), Whole(z));
    }

    private static Aabb3 Around(PlacedObject placed)
    {
        (Vector3 center, float radius) = placed.Sphere;
        return new Aabb3(center - new Vector3(radius), center + new Vector3(radius));
    }

    private static Aabb3 Grown(Aabb3 box, Aabb3 with, float margin) =>
        new(Vector3.Min(box.Minimum, with.Minimum - new Vector3(margin)), Vector3.Max(box.Maximum, with.Maximum + new Vector3(margin)));

    /// <summary>
    /// A rotation as a map stores it, the other way round (GtaMath.DecodeEntityRotation), and whether it's tilted: the
    /// game reads an upright object's as a heading alone, and a slightly tilted one's too unless its flag says.
    /// </summary>
    internal static (Quaternion Stored, bool Tilted) Stored(Quaternion rotation, bool animated)
    {
        Quaternion stored = Quaternion.Conjugate(Quaternion.Normalize(rotation));
        if (stored.W < 0)
            stored = -stored;
        bool tilted = MathF.Abs(stored.X) > Upright || MathF.Abs(stored.Y) > Upright;
        if (tilted)
            return (stored, !animated);
        float length = MathF.Sqrt(stored.Z * stored.Z + stored.W * stored.W);
        return (new Quaternion(0, 0, stored.Z / length, Math.Clamp(stored.W / length, -1, 1)), false);
    }

    // A scale of one, but for what taking it out of a turned matrix leaves.
    private static float Whole(float scale) => MathF.Abs(scale - 1) < 1e-4f ? 1 : scale;
}
