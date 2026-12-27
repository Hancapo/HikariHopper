using System.Numerics;

namespace HikariHopper.Rendering;

/// <summary>
/// A collision's shapes as lines: the edges of their faces, less those between two that lie flat with each other, and
/// for a round one the circles and sides that show its form.
/// </summary>
internal static class CollisionLines
{
    public const float Width = 1.2f;

    private const int CircleSegments = 24;

    /// <summary>
    /// The lines of what a mesh holds, at its positions: those it was given, and the edges of its triangles, one for each
    /// two that share it. A triangle whose edges aren't drawn (a round shape's) has none.
    /// </summary>
    public static ViewportSegment[] Of(ViewportMesh mesh)
    {
        var edges = new Dictionary<(Vector3, Vector3), (Vector3 Normal, uint Colour, bool Flat)>();
        IReadOnlyList<ViewportVertex> corners = mesh.Vertices;
        for (int face = 0; face + 2 < corners.Count; face += 3)
        {
            uint colour = corners[face].Colour;
            if (colour >> 24 == 0)
                continue;
            Vector3 normal = corners[face].Normal;
            for (int i = 0; i < 3; i++)
            {
                Vector3 a = Snapped(corners[face + i].Position), b = Snapped(corners[face + (i + 1) % 3].Position);
                if (a == b)
                    continue;
                (Vector3, Vector3) edge = (a.X, a.Y, a.Z).CompareTo((b.X, b.Y, b.Z)) < 0 ? (a, b) : (b, a);
                if (!edges.TryGetValue(edge, out var first))
                    edges[edge] = (normal, colour, false);
                // Either side can face either way: a collision's faces aren't wound consistently.
                else if (first.Colour == colour && MathF.Abs(Vector3.Dot(first.Normal, normal)) > .9995f)
                    edges[edge] = first with { Flat = true };
            }
        }
        return [.. mesh.Segments, .. edges.Where(edge => !edge.Value.Flat).Select(edge => new ViewportSegment(edge.Key.Item1, edge.Key.Item2, edge.Value.Colour, Width))];
    }

    // To the millimetre, so corners that meet are the same.
    private static Vector3 Snapped(Vector3 at) => new(MathF.Round(at.X, 3), MathF.Round(at.Y, 3), MathF.Round(at.Z, 3));

    /// <summary>A capsule between two points: a circle at each end of its shaft, four sides, and its ends' arcs. The same point twice is a sphere.</summary>
    public static void Capsule(ViewportMesh into, Vector3 a, Vector3 b, float radius, uint colour)
    {
        Vector3 up = b - a;
        if (up.LengthSquared() <= 1e-12f)
        {
            Arc(into, a, Vector3.UnitX, Vector3.UnitY, radius, MathF.Tau, colour);
            Arc(into, a, Vector3.UnitY, Vector3.UnitZ, radius, MathF.Tau, colour);
            Arc(into, a, Vector3.UnitZ, Vector3.UnitX, radius, MathF.Tau, colour);
            return;
        }
        up = Vector3.Normalize(up);
        (Vector3 u, Vector3 v) = Cylinder(into, a, b, radius, colour);
        foreach (Vector3 side in (ReadOnlySpan<Vector3>)[u, v])
        {
            Arc(into, b, side, up, radius, MathF.PI, colour);
            Arc(into, a, side, -up, radius, MathF.PI, colour);
        }
    }

    /// <summary>A cylinder between two points: a circle at each end and four sides.</summary>
    public static (Vector3 U, Vector3 V) Cylinder(ViewportMesh into, Vector3 a, Vector3 b, float radius, uint colour)
    {
        Vector3 up = Vector3.Normalize(b - a), u = Vector3.Normalize(Vector3.Cross(up, MathF.Abs(up.Z) < .9f ? Vector3.UnitZ : Vector3.UnitX)), v = Vector3.Cross(up, u);
        Arc(into, a, u, v, radius, MathF.Tau, colour);
        Arc(into, b, u, v, radius, MathF.Tau, colour);
        foreach (Vector3 side in (ReadOnlySpan<Vector3>)[u, v, -u, -v])
            into.Line(a + side * radius, b + side * radius, colour, Width);
        return (u, v);
    }

    private static void Arc(ViewportMesh into, Vector3 middle, Vector3 u, Vector3 v, float radius, float turn, uint colour)
    {
        int steps = (int)MathF.Round(CircleSegments * turn / MathF.Tau);
        Vector3 before = middle + u * radius;
        for (int i = 1; i <= steps; i++)
        {
            (float sin, float cos) = MathF.SinCos(turn * i / steps);
            Vector3 next = middle + (u * cos + v * sin) * radius;
            into.Line(before, next, colour, Width);
            before = next;
        }
    }
}
