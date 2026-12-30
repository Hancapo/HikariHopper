using System.Numerics;

namespace HikariHopper.Rendering;

/// <summary>
/// The side of an object that's against a surface it's placed on. A prop's front is its -Y: its back, the side one made
/// for a wall hangs by, its Y. In the order they are gone through, those likelier to be meant first.
/// </summary>
internal enum SurfaceSide { Bottom, Back, Left, Right, Front, Top }

/// <summary>A hit on a visible triangle, with its normal facing the camera.</summary>
internal readonly record struct WorldSurface(Vector3 Position, Vector3 Normal)
{
    // From how steep a surface is a wall, or a ceiling: how much of its normal goes up at most, or down at least.
    private const float Steep = .7f;

    // How far from the plane of a side its pivot can be to be on it: some are a wall's plaster away.
    private const float OnSide = .04f;

    // How near a side's edge the pivot can be to be at it.
    private const float AtEdge = .05f;

    // How much of an object's size can be past its pivot and be meant to go into what it's on.
    private const float Sinks = .15f;

    // Inverse stereographic projection of the two signed coordinates in world_pick.hlsl.
    internal static Vector3 FaceNormal(uint packed, Vector3 ray)
    {
        Vector2 point = new Vector2((short)packed, (short)(packed >> 16)) / short.MaxValue;
        Vector3 normal = Vector3.Normalize(new Vector3(2 * point, 1 - point.LengthSquared()));
        return Vector3.Dot(normal, ray) > 0 ? -normal : normal;
    }

    /// <summary>
    /// The side of an object, by its box, that goes against this surface unless another's chosen: on a wall the back of one
    /// with its pivot there, as those made for a wall have it, and under a ceiling the top of one that hangs from it; else its bottom.
    /// </summary>
    internal SurfaceSide SideOf(Vector3 least, Vector3 most) =>
        MathF.Abs(least.Z) < OnSide / 2 ? SurfaceSide.Bottom
        : MathF.Abs(Normal.Z) < Steep && MathF.Abs(most.Y) <= OnSide ? SurfaceSide.Back
        : Normal.Z <= -Steep && MathF.Abs(most.Z) <= OnSide ? SurfaceSide.Top
        : SurfaceSide.Bottom;

    /// <summary>
    /// The point of an object it rests by on a side: its pivot over that side, as a lamp post's is over its foot however far
    /// its arm goes, or the middle of the side with the pivot at an edge, a door's hinge say, or away from it. What little
    /// there is past the pivot, a post's footing or a tree's roots, goes into the surface, as it does in the game.
    /// </summary>
    internal static Vector3 RestOf(SurfaceSide side, Vector3 least, Vector3 most)
    {
        (int axis, bool far) = side switch
        {
            SurfaceSide.Back => (1, true),
            SurfaceSide.Front => (1, false),
            SurfaceSide.Left => (0, false),
            SurfaceSide.Right => (0, true),
            SurfaceSide.Top => (2, true),
            _ => (2, false),
        };
        Vector3 rest = (least + most) / 2;
        rest[axis] = far ? most[axis] : least[axis];
        int u = (axis + 1) % 3, v = (axis + 2) % 3;
        if (!Over(u) || !Over(v))
            return rest;
        rest[u] = rest[v] = 0;
        if (MathF.Abs(rest[axis]) <= Sinks * (most[axis] - least[axis]))
            rest[axis] = 0;
        return rest;

        bool Over(int across) => least[across] < -AtEdge && most[across] > AtEdge;
    }

    /// <summary>
    /// Lays the object on its side, turns it about the way out of the face, tilts it to the face, then brings the point
    /// of that side it rests by to the hit.
    /// </summary>
    internal Matrix4x4 Place(float heading, Vector3 rest, float offset, SurfaceSide side = SurfaceSide.Bottom) =>
        Matrix4x4.CreateTranslation(-rest) * Laid(side) * Matrix4x4.CreateRotationZ(heading) * On(Normal)
            * Matrix4x4.CreateTranslation(Position + offset * Normal);

    /// <summary>The heading an object that stands so already was placed with, that side against whatever it's on.</summary>
    internal static float HeadingOf(Matrix4x4 rotation, SurfaceSide side)
    {
        Matrix4x4 standing = Matrix4x4.Transpose(Laid(side)) * rotation;
        Vector3 normal = Vector3.Normalize(new Vector3(standing.M31, standing.M32, standing.M33));
        Matrix4x4 turned = standing * Matrix4x4.Transpose(On(normal));
        return MathF.Atan2(turned.M12, turned.M11);
    }

    /// <summary>The object's own axes turned so that side is down; one against a wall by any but its ends stays upright there.</summary>
    internal static Matrix4x4 Laid(SurfaceSide side) => side switch
    {
        SurfaceSide.Back => Axes(Vector3.UnitX, -Vector3.UnitZ, Vector3.UnitY),
        SurfaceSide.Front => Axes(-Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY),
        SurfaceSide.Left => Axes(Vector3.UnitZ, Vector3.UnitX, Vector3.UnitY),
        SurfaceSide.Right => Axes(-Vector3.UnitZ, -Vector3.UnitX, Vector3.UnitY),
        SurfaceSide.Top => Axes(Vector3.UnitX, -Vector3.UnitY, -Vector3.UnitZ),
        _ => Matrix4x4.Identity,
    };

    // Up turned to a surface's normal: on a wall with Y straight up it, whichever way the wall faces; else as little as it can be.
    private static Matrix4x4 On(Vector3 normal)
    {
        if (MathF.Abs(normal.Z) < Steep)
        {
            Vector3 up = Vector3.Normalize(Vector3.UnitZ - normal * normal.Z);
            return Axes(Vector3.Cross(up, normal), up, normal);
        }
        Vector3 axis = Vector3.Cross(Vector3.UnitZ, normal);
        float length = axis.Length();
        return Matrix4x4.CreateFromAxisAngle(length > 0 ? axis / length : Vector3.UnitX, MathF.Atan2(length, normal.Z));
    }

    private static Matrix4x4 Axes(Vector3 x, Vector3 y, Vector3 z) =>
        new(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);
}
