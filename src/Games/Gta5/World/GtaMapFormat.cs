using System.Numerics;
using CommonFury.Assets;
using CommonFury.Hashing;
using CommonFury.Numerics;
using FiveFury;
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

    public override uint NewFlags => (uint)(YmapEntityFlags.LightsCastStaticShadows | YmapEntityFlags.LightsCastDynamicShadows);

    public override byte[] Write(EditedMap map)
    {
        try
        {
            return Made(map).Write(target);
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
            });
        }
        return new MapContents(ymap.Entities.Count, entities);
    }

    /// <summary>
    /// The map with what the user did to it: a new one, or the one opened, read again from its file. Each object placed
    /// is an entity of its own, which no lower-detail model takes the place of from afar.
    /// </summary>
    internal static Ymap Made(EditedMap map)
    {
        bool opened = map.Data is not null;
        Ymap ymap = opened ? Ymap.Read(map.Data) : new Ymap { Name = new Hash32(map.Name) };
        YmapEntity[] original = [.. ymap.Entities];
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
                if (placed.Moved)
                    Stand(entity, placed, placed.Original);
                bounds[entity] = Around(placed);
                continue;
            }
            var added = new EntityDef
            {
                ArchetypeName = new Hash32(placed.Item.Hash),
                Flags = (YmapEntityFlags)placed.Values.Flags & ~NotNew,
                Guid = placed.Guid,
                LodDistance = Math.Clamp(placed.Values.Distance, 1, 30000),
                AmbientOcclusionMultiplier = placed.Values.Natural,
                ArtificialAmbientOcclusion = placed.Values.Artificial,
                TintValue = placed.Values.Tint,
                LodLevel = YmapLodLevel.OrphanHd,
                PriorityLevel = YmapPriorityLevel.Required,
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
        if (!opened)
        {
            ymap.RecalculateContentFlags();
            ymap.RecalculateExtents(entity => bounds[entity]);
            return ymap;
        }
        // The game's own bounds hold more than its objects' spheres say: they only grow, to hold what was moved or added.
        if (map.Objects.Any(placed => placed.Entity is null))
            ymap.ContentFlags |= YmapContentFlags.EntitiesHd;
        foreach ((EntityDef entity, Aabb3 box) in bounds)
        {
            ymap.EntityExtents = Grown(ymap.EntityExtents, box, 0);
            ymap.StreamingExtents = Grown(ymap.StreamingExtents, box, Math.Max(entity.LodDistance, 0));
        }
        return ymap;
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
