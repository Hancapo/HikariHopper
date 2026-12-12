using System.Numerics;

namespace HikariHopper.Rendering;

/// <summary>
/// What the World side's gizmos share, as Blender draws its own: Blender's axis colours, a handle's brightened colour,
/// the shapes they're made of as flat triangles (shafts, cones, squares, cubes, rings), and where a point lands on screen.
/// </summary>
internal static class GizmoShapes
{
    /// <summary>How long a gizmo's arrows are on screen, in pixels; its rings and cubes are sized from it.</summary>
    public const float ScreenLength = 120;

    /// <summary>How near a handle's line the pointer takes it, in pixels.</summary>
    public const float Reach = 8;

    // Blender's axis colours.
    public static readonly uint XColour = ViewportMesh.Pack(255, 51, 82);
    public static readonly uint YColour = ViewportMesh.Pack(139, 220, 0);
    public static readonly uint ZColour = ViewportMesh.Pack(40, 144, 255);
    public static readonly uint RingColour = ViewportMesh.Pack(255, 255, 255);


    /// <summary>How long a gizmo at <paramref name="origin"/> is in the world, to be <see cref="ScreenLength"/> pixels on screen.</summary>
    public static float LengthAt(Vector3 origin, OrbitCamera camera, float height)
    {
        float depth = Math.Max(Vector3.Dot(origin - camera.Eye, camera.Forward), OrbitCamera.NearPlane * 10);
        return depth * OrbitCamera.TanHalf * 2 * ScreenLength / Math.Max(height, 1);
    }

    /// <summary>A transform's axes: the world's, or with <paramref name="local"/> its own, each of unit length.</summary>
    public static (Vector3 X, Vector3 Y, Vector3 Z) Axes(Matrix4x4 transform, bool local) => local
        ? (Unit(new Vector3(transform.M11, transform.M12, transform.M13), Vector3.UnitX),
            Unit(new Vector3(transform.M21, transform.M22, transform.M23), Vector3.UnitY),
            Unit(new Vector3(transform.M31, transform.M32, transform.M33), Vector3.UnitZ))
        : (Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);

    public static Vector3 Unit(Vector3 axis, Vector3 fallback) => axis.LengthSquared() > 1e-12f ? Vector3.Normalize(axis) : fallback;


    /// <summary>The direction from a point towards the camera.</summary>
    public static Vector3 Toward(Vector3 origin, OrbitCamera camera) =>
        Vector3.Normalize(camera.Eye - origin) is var toward && float.IsFinite(toward.X) ? toward : -camera.Forward;

    /// <summary>Where a point of the world lands in a view <paramref name="width"/> by <paramref name="height"/>; none behind the camera.</summary>
    public static Func<Vector3, Vector2?> Projector(OrbitCamera camera, float width, float height)
    {
        Matrix4x4 viewProjection = camera.ViewProjection(width / Math.Max(height, 1), camera.Eye);
        Vector3 eye = camera.Eye;
        return point =>
        {
            Vector4 clip = Vector4.Transform(new Vector4(point - eye, 1), viewProjection);
            if (clip.W <= 1e-6f)
                return null;
            return new Vector2((clip.X / clip.W * .5f + .5f) * width, (1 - (clip.Y / clip.W * .5f + .5f)) * height);
        };
    }

    /// <summary>A side and another perpendicular to an axis, for drawing round it.</summary>
    public static (Vector3 Side, Vector3 Other) Around(Vector3 axis)
    {
        Vector3 side = Vector3.Normalize(Vector3.Cross(axis, MathF.Abs(Vector3.Dot(axis, Vector3.UnitZ)) < .9f ? Vector3.UnitZ : Vector3.UnitX));
        return (side, Vector3.Cross(axis, side));
    }

    // Triangles carry no edge lines (their colour's alpha).
    public static uint Flat(uint colour) => colour & 0x00FFFFFF;

    // A handle under the pointer or taken: its colour halfway to white.
    public static uint Bright(uint colour)
    {
        byte Lift(uint channel) => (byte)(channel + (255 - channel) / 2);
        return ViewportMesh.Pack(Lift(colour & 0xFF), Lift((colour >> 8) & 0xFF), Lift((colour >> 16) & 0xFF));
    }

    public const int Sides = 12;

    public static void Cylinder(List<ViewportVertex> output, Vector3 from, Vector3 to, Vector3 side, Vector3 other, float radius, uint ink)
    {
        for (int k = 0; k < Sides; k++)
        {
            float a0 = k * MathF.Tau / Sides, a1 = (k + 1) * MathF.Tau / Sides;
            Vector3 n0 = side * MathF.Cos(a0) + other * MathF.Sin(a0), n1 = side * MathF.Cos(a1) + other * MathF.Sin(a1);
            Quad(output, from + n0 * radius, from + n1 * radius, to + n1 * radius, to + n0 * radius, n0, ink);
        }
    }

    public static void Cone(List<ViewportVertex> output, Vector3 baseCentre, Vector3 tip, Vector3 axis, Vector3 side, Vector3 other, float radius, uint ink)
    {
        for (int k = 0; k < Sides * 2; k++)
        {
            float a0 = k * MathF.PI / Sides, a1 = (k + 1) * MathF.PI / Sides;
            Vector3 p0 = baseCentre + (side * MathF.Cos(a0) + other * MathF.Sin(a0)) * radius;
            Vector3 p1 = baseCentre + (side * MathF.Cos(a1) + other * MathF.Sin(a1)) * radius;
            output.Add(new(p0, axis, ink));
            output.Add(new(p1, axis, ink));
            output.Add(new(tip, axis, ink));
            output.Add(new(baseCentre, -axis, ink));
            output.Add(new(p1, -axis, ink));
            output.Add(new(p0, -axis, ink));
        }
    }

    public static void Quad(List<ViewportVertex> output, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal, uint ink)
    {
        output.Add(new(a, normal, ink));
        output.Add(new(b, normal, ink));
        output.Add(new(c, normal, ink));
        output.Add(new(a, normal, ink));
        output.Add(new(c, normal, ink));
        output.Add(new(d, normal, ink));
    }


    /// <summary>A cube of a half size about a centre.</summary>
    public static void Cube(List<ViewportVertex> output, Vector3 centre, float half, uint ink)
    {
        foreach (Vector3 n in new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ })
        {
            Vector3 u = MathF.Abs(n.Z) > .5f ? Vector3.UnitX : Vector3.UnitZ;
            Vector3 v = Vector3.Cross(n, u);
            Vector3 f = centre + n * half;
            Quad(output, f - u * half - v * half, f + u * half - v * half, f + u * half + v * half, f - u * half + v * half, n, ink);
        }
    }

    // How far behind its centre (as the cosine away from the camera) a ring's far side is left out: a ring facing the
    // camera, tilted a little, keeps all of it; one seen from its side loses its back half.
    private const float BehindCentre = .3f;

    /// <summary>
    /// A ring round a centre in the plane of <paramref name="u"/> and <paramref name="v"/>, as a thin tube; with
    /// <paramref name="facing"/>, only its half towards that direction (the other side of what it turns).
    /// </summary>
    public static void Ring(List<ViewportVertex> output, Vector3 centre, Vector3 u, Vector3 v, float radius, float thickness, uint ink, Vector3? facing = null)
    {
        const int Segments = 64;
        Vector3 normal = Vector3.Normalize(Vector3.Cross(u, v));
        for (int k = 0; k < Segments; k++)
        {
            float a0 = k * MathF.Tau / Segments, a1 = (k + 1) * MathF.Tau / Segments;
            Vector3 d0 = u * MathF.Cos(a0) + v * MathF.Sin(a0), d1 = u * MathF.Cos(a1) + v * MathF.Sin(a1);
            if (facing is { } toward && Vector3.Dot(Vector3.Normalize(d0 + d1), toward) < -BehindCentre)
                continue;
            for (int s = 0; s < 6; s++)
            {
                float b0 = s * MathF.Tau / 6, b1 = (s + 1) * MathF.Tau / 6;
                Vector3 r00 = d0 * MathF.Cos(b0) + normal * MathF.Sin(b0), r01 = d0 * MathF.Cos(b1) + normal * MathF.Sin(b1);
                Vector3 r10 = d1 * MathF.Cos(b0) + normal * MathF.Sin(b0), r11 = d1 * MathF.Cos(b1) + normal * MathF.Sin(b1);
                Quad(output, centre + d0 * radius + r00 * thickness, centre + d1 * radius + r10 * thickness,
                    centre + d1 * radius + r11 * thickness, centre + d0 * radius + r01 * thickness, r00, ink);
            }
        }
    }

    /// <summary>A flat ring facing the camera: a band of a radius and a half width.</summary>
    public static void ViewRing(List<ViewportVertex> output, Vector3 centre, OrbitCamera camera, float radius, float halfWidth, uint ink)
    {
        const int Segments = 64;
        for (int k = 0; k < Segments; k++)
        {
            float a0 = k * MathF.Tau / Segments, a1 = (k + 1) * MathF.Tau / Segments;
            Vector3 d0 = camera.Right * MathF.Cos(a0) + camera.Up * MathF.Sin(a0), d1 = camera.Right * MathF.Cos(a1) + camera.Up * MathF.Sin(a1);
            Quad(output, centre + d0 * (radius - halfWidth), centre + d1 * (radius - halfWidth), centre + d1 * (radius + halfWidth),
                centre + d0 * (radius + halfWidth), -camera.Forward, ink);
        }
    }

    /// <summary>
    /// How far a pixel is from a ring on screen (its half facing <paramref name="facing"/> when given), sampled round it;
    /// infinity where none of it shows.
    /// </summary>
    public static float DistanceToRing(Func<Vector3, Vector2?> screen, Vector2 point, Vector3 centre, Vector3 u, Vector3 v, float radius, Vector3? facing = null)
    {
        const int Samples = 72;
        float nearest = float.PositiveInfinity;
        Vector2? previous = null;
        for (int k = 0; k <= Samples; k++)
        {
            float angle = k * MathF.Tau / Samples;
            Vector3 direction = u * MathF.Cos(angle) + v * MathF.Sin(angle);
            Vector2? now = facing is { } toward && Vector3.Dot(direction, toward) < -BehindCentre ? null : screen(centre + direction * radius);
            if (now is { } b && previous is { } a)
                nearest = Math.Min(nearest, DistanceToSegment(point, a, b));
            previous = now;
        }
        return nearest;
    }

    public static float DistanceToSegment(Vector2 point, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float t = ab.LengthSquared() < 1e-6f ? 0 : Math.Clamp(Vector2.Dot(point - a, ab) / ab.LengthSquared(), 0, 1);
        return Vector2.Distance(point, a + ab * t);
    }

    // Whether a point is inside a convex quad, as its corners go round either way.
    public static bool Inside(Vector2 point, Vector2[] corners)
    {
        int sign = 0;
        for (int i = 0; i < corners.Length; i++)
        {
            Vector2 a = corners[i], b = corners[(i + 1) % corners.Length];
            float cross = (b.X - a.X) * (point.Y - a.Y) - (b.Y - a.Y) * (point.X - a.X);
            int side = Math.Sign(cross);
            if (side == 0)
                continue;
            if (sign == 0)
                sign = side;
            else if (side != sign)
                return false;
        }
        return true;
    }
}
