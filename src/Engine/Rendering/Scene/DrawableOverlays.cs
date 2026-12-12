using System.Numerics;

namespace HikariHopper.Rendering;

/// <summary>
/// What the 3D viewer can draw over a model, through it: its skeleton, each bone to its parent with a small cross at
/// each joint; its collision (<see cref="Solid"/>); and its lights, a cross where each shines from in its colour, with
/// how far it reaches (a sphere's three circles for a point light, a cone for a spot). Segments are relative to the
/// scene's origin. Each game finds them in its own models (GtaOverlays, Rdr2Scene).
/// </summary>
internal sealed record DrawableOverlays(ViewportSegment[] Skeleton, ViewportSegment[] Lights)
{
    public static readonly DrawableOverlays None = new([], []);

    /// <summary>The collision as the collision viewer draws it: its triangles in their materials' colours, with their edges.</summary>
    public ViewportVertex[] Solid { get; init; } = [];

    internal static readonly uint BoneColour = ViewportMesh.Pack(150, 200, 255);
    internal const float Width = 1.5f;
    private const int CircleSegments = 32;

    /// <summary>
    /// A skeleton given as its joints, each with its parent's, if it has one: a cross at each, a line to its parent,
    /// sized for a scene of <paramref name="radius"/>.
    /// </summary>
    public static DrawableOverlays Bones(IEnumerable<(Vector3 Joint, Vector3? Parent)> bones, Vector3 origin, float radius)
    {
        var skeleton = new ViewportMesh(origin);
        float joint = Math.Max(radius, .1f) * .012f;
        foreach (var (at, parent) in bones)
        {
            Cross(skeleton, at, joint, BoneColour);
            if (parent is { } to)
                skeleton.Line(to, at, BoneColour, Width);
        }
        return new(skeleton.SegmentArray(), []);
    }

    /// <summary>
    /// A light: a cross where it shines from, in its colour, with how far it reaches: a sphere's three circles, or for a
    /// spot (<paramref name="coneDegrees"/>, its outer angle) a cone. Its direction and tangent are where it is placed.
    /// </summary>
    internal static void Light(ViewportMesh into, Vector3 at, Vector3 direction, Vector3 tangent, uint colour, float reach,
        float? coneDegrees, float size)
    {
        Cross(into, at, size * 1.5f, colour);
        if (!(reach > 0) || !float.IsFinite(reach))
            return;
        direction = Normalized(direction, -Vector3.UnitZ);
        // Across the direction: the tangent, as square to it as can be.
        Vector3 u = Normalized(tangent - direction * Vector3.Dot(tangent, direction), Math.Abs(direction.Z) < .9f ? Vector3.Normalize(Vector3.Cross(direction, Vector3.UnitZ)) : Vector3.UnitX);
        Vector3 v = Vector3.Cross(direction, u);
        if (coneDegrees is { } cone)
        {
            // The outer cone, out to where the light ends.
            float angle = Math.Clamp(cone, 1, 89) * MathF.PI / 180;
            Vector3 middle = at + direction * (reach * MathF.Cos(angle));
            float spread = reach * MathF.Sin(angle);
            Circle(into, middle, u, v, spread, colour);
            foreach (Vector3 side in (ReadOnlySpan<Vector3>)[u, v, -u, -v])
                into.Line(at, middle + side * spread, colour, Width);
            return;
        }
        Circle(into, at, u, v, reach, colour);
        Circle(into, at, u, direction, reach, colour);
        Circle(into, at, v, direction, reach, colour);
    }

    private static Vector3 Normalized(Vector3 value, Vector3 fallback) =>
        value.LengthSquared() > 1e-10f && float.IsFinite(value.LengthSquared()) ? Vector3.Normalize(value) : fallback;

    internal static void Cross(ViewportMesh into, Vector3 at, float size, uint colour)
    {
        into.Line(at - Vector3.UnitX * size, at + Vector3.UnitX * size, colour, Width);
        into.Line(at - Vector3.UnitY * size, at + Vector3.UnitY * size, colour, Width);
        into.Line(at - Vector3.UnitZ * size, at + Vector3.UnitZ * size, colour, Width);
    }

    private static void Circle(ViewportMesh into, Vector3 center, Vector3 u, Vector3 v, float radius, uint colour)
    {
        Vector3 previous = center + u * radius;
        for (int i = 1; i <= CircleSegments; i++)
        {
            float angle = i * MathF.Tau / CircleSegments;
            Vector3 next = center + (u * MathF.Cos(angle) + v * MathF.Sin(angle)) * radius;
            into.Line(previous, next, colour, Width);
            previous = next;
        }
    }
}
