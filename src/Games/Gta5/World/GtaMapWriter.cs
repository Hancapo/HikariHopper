using System.Numerics;
using CommonFury.Hashing;
using CommonFury.Numerics;
using FiveFury;
using FiveFury.Ymap;
using HikariHopper.Core;

namespace HikariHopper.Games.Gta5.World;

/// <summary>A map of the user's as the game reads it: a YMAP of its objects.</summary>
internal static class GtaMapWriter
{
    // What a placed prop is given: its own lights cast shadows, as the game's maps give theirs.
    private const YmapEntityFlags Flags = YmapEntityFlags.LightsCastStaticShadows | YmapEntityFlags.LightsCastDynamicShadows;

    // Less tilt than this, from a turn about the vertical in floats, is none.
    private const float Upright = 1e-5f;

    /// <summary>The map's file for an edition of the game.</summary>
    public static byte[] Write(EditedMap map, GameTarget target) => Ymap(map).Write(target);

    /// <summary>The map, each object an entity of its own: no lower-detail model takes its place from afar.</summary>
    internal static Ymap Ymap(EditedMap map)
    {
        var made = new Ymap { Name = new Hash32(map.Name) };
        var bounds = new Dictionary<EntityDef, Aabb3>(ReferenceEqualityComparer.Instance);
        foreach (PlacedObject placed in map.Objects)
        {
            (Quaternion rotation, bool tilted) = Stored(placed.Rotation, placed.Item.Animated);
            (float xy, float z) = placed.Item.FixedSize ? (1, 1) : placed.Scale;
            var entity = new EntityDef
            {
                ArchetypeName = new Hash32(placed.Item.Hash),
                Flags = tilted ? Flags | YmapEntityFlags.FullMatrix : Flags,
                Guid = placed.Guid,
                Position = placed.Transform.Translation,
                Rotation = rotation,
                ScaleXY = Whole(xy),
                ScaleZ = Whole(z),
                LodDistance = placed.Node.Distance,
                LodLevel = YmapLodLevel.OrphanHd,
                PriorityLevel = YmapPriorityLevel.Required,
            };
            made.Entities.Add(entity);
            (Vector3 center, float radius) = placed.Sphere;
            bounds[entity] = new Aabb3(center - new Vector3(radius), center + new Vector3(radius));
        }
        made.RecalculateContentFlags();
        made.RecalculateExtents(entity => bounds[entity]);
        return made;
    }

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
