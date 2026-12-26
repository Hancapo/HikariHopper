using System.Numerics;
using FiveFury.Bounds;
using FiveFury.Ybn;

namespace HikariHopper.Games.Gta5.World;

/// <summary>
/// An interior's collision as the game finds which room something is in by: straight down from it to the first face with
/// a room's number in its material. In the interior's own coordinates; its walls, which a line down never meets, left out.
/// </summary>
internal sealed class GtaInteriorFloor
{
    // How far down the game looks, from a little over the point.
    private const float Reach = 16, Over = 0.2f;

    private readonly record struct Face(Vector3 A, Vector3 B, Vector3 C, byte Room, bool Up);

    private readonly Face[] faces;

    private GtaInteriorFloor(List<Face> faces) => this.faces = [.. faces];

    public static GtaInteriorFloor Read(Ybn collision) => Read(collision.Bound);

    public static GtaInteriorFloor Read(Bound bound)
    {
        var faces = new List<Face>();
        Add(bound, Matrix4x4.Identity, faces);
        return new(faces);
    }

    /// <summary>
    /// The room at <paramref name="point"/>, or nought for none, and how far over its floor that is. Over a ceiling there's
    /// none: the outside's own roof is over that, which the game finds first.
    /// </summary>
    public (int Room, float Over) RoomAt(Vector3 point)
    {
        float from = point.Z + Over, nearest = from - Reach;
        int room = 0;
        foreach (ref readonly Face face in faces.AsSpan())
        {
            if (HeightAt(face, point.X, point.Y) is not { } height || height > from || height <= nearest)
                continue;
            nearest = height;
            room = face.Up ? face.Room : 0;
        }
        return (room, room == 0 ? 0 : point.Z - nearest);
    }

    // The face's height over a point of the plan; none where it isn't over it.
    private static float? HeightAt(in Face face, float x, float y)
    {
        float ux = face.B.X - face.A.X, uy = face.B.Y - face.A.Y, vx = face.C.X - face.A.X, vy = face.C.Y - face.A.Y;
        float px = x - face.A.X, py = y - face.A.Y, area = ux * vy - uy * vx;
        float b = (px * vy - py * vx) / area, c = (ux * py - uy * px) / area;
        return b >= -1e-4f && c >= -1e-4f && b + c <= 1.0001f ? face.A.Z + b * (face.B.Z - face.A.Z) + c * (face.C.Z - face.A.Z) : null;
    }

    private static void Add(Bound bound, Matrix4x4 transform, List<Face> faces)
    {
        if (bound is BoundComposite composite)
        {
            foreach (BoundChild child in composite.Children)
                if (child.Bound is { } inner)
                    Add(inner, (child.Transform?.Matrix ?? Matrix4x4.Identity) * transform, faces);
            return;
        }
        if (bound is not BoundGeometry geometry)
            return;
        foreach (BoundPolygon polygon in geometry.Polygons)
        {
            if (polygon.MaterialIndex >= geometry.Materials.Count || geometry.Materials[polygon.MaterialIndex].RoomId is not (> 0 and var room)
                || polygon is not (BoundTriangle or BoundPolygonBox))
                continue;
            Span<Vector3> points = stackalloc Vector3[4];
            bool inRange = true;
            for (int i = 0; i < polygon.VertexCount && inRange; i++)
                if (inRange = polygon.VertexIndex(i) < geometry.Vertices.Count)
                    points[i] = Vector3.Transform(geometry.Vertices[polygon.VertexIndex(i)], transform);
            if (!inRange)
                continue;
            if (polygon is BoundTriangle)
                Add(points[0], points[1], points[2], room, null, faces);
            else
                AddBox(points, room, faces);
        }
    }

    // A box by four of its corners, no two of them on an edge: its middle, and half its sides.
    private static void AddBox(ReadOnlySpan<Vector3> corners, byte room, List<Face> faces)
    {
        Vector3 middle = (corners[0] + corners[1] + corners[2] + corners[3]) / 4;
        Vector3 x = (corners[0] + corners[1]) / 2 - middle, y = (corners[0] + corners[2]) / 2 - middle, z = (corners[0] + corners[3]) / 2 - middle;
        Side(x, y, z);
        Side(y, z, x);
        Side(z, x, y);

        void Side(Vector3 out1, Vector3 u, Vector3 v)
        {
            foreach (Vector3 outward in (ReadOnlySpan<Vector3>)[out1, -out1])
            {
                Vector3 at = middle + outward;
                Add(at - u - v, at + u - v, at + u + v, room, outward, faces);
                Add(at - u - v, at + u + v, at - u + v, room, outward, faces);
            }
        }
    }

    private static void Add(Vector3 a, Vector3 b, Vector3 c, byte room, Vector3? outward, List<Face> faces)
    {
        Vector3 normal = Vector3.Cross(b - a, c - a);
        // A wall, seen from above, is a line.
        if (MathF.Abs(normal.Z) <= 0.02f * normal.Length())
            return;
        faces.Add(new Face(a, b, c, room, (outward ?? normal).Z > 0));
    }
}
