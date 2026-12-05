using System.Numerics;

namespace HikariHopper.Rendering;

/// <summary>A part of the move gizmo the pointer can take: an axis's arrow, or the square between two axes.</summary>
internal enum GizmoHandle
{
    None,
    X,
    Y,
    Z,
    XY,
    XZ,
    YZ,
}

/// <summary>
/// The World side's move gizmo over a placement: a solid arrow along each axis, red for X, green for Y and blue for Z,
/// and a filled square between each two that moves it in their plane, the same size on screen however far it is. The
/// axes are the world's, or with <c>local</c> the placement's own. It's drawn solid and lit over everything, and taken
/// by the pointer within a few pixels of an arrow or inside a square; a drag moves the placement by where the pointer's ray meets the axis or the
/// plane, against where it met it when pressed.
/// </summary>
internal readonly record struct MoveGizmo(Vector3 Origin, Vector3 X, Vector3 Y, Vector3 Z, float Length)
{
    /// <summary>How long each arrow is on screen, in pixels.</summary>
    public const float ScreenLength = 130;

    /// <summary>How near its lines the pointer takes a handle, in pixels.</summary>
    public const float Reach = 9;

    /// <summary>Where the squares between the axes sit along them, as shares of an arrow.</summary>
    private const float SquareNear = .22f, SquareFar = .42f;

    public static readonly uint XColour = ViewportMesh.Pack(229, 83, 75);
    public static readonly uint YColour = ViewportMesh.Pack(123, 201, 111);
    public static readonly uint ZColour = ViewportMesh.Pack(94, 139, 208);
    public static readonly uint TakenColour = ViewportMesh.Pack(240, 205, 90);

    /// <summary>
    /// The gizmo over a placement's transform, seen by <paramref name="camera"/> in a view <paramref name="height"/>
    /// pixels tall: at its origin, along the world's axes or with <paramref name="local"/> its own.
    /// </summary>
    public static MoveGizmo For(Matrix4x4 transform, bool local, OrbitCamera camera, float height)
    {
        Vector3 origin = transform.Translation;
        Vector3 x = Vector3.UnitX, y = Vector3.UnitY, z = Vector3.UnitZ;
        if (local)
        {
            x = Unit(new Vector3(transform.M11, transform.M12, transform.M13), x);
            y = Unit(new Vector3(transform.M21, transform.M22, transform.M23), y);
            z = Unit(new Vector3(transform.M31, transform.M32, transform.M33), z);
        }
        // As long as ScreenLength pixels at its distance along the view.
        float depth = Math.Max(Vector3.Dot(origin - camera.Eye, camera.Forward), OrbitCamera.NearPlane * 10);
        float length = depth * OrbitCamera.TanHalf * 2 * ScreenLength / Math.Max(height, 1);
        return new MoveGizmo(origin, x, y, z, length);
    }

    private static Vector3 Unit(Vector3 axis, Vector3 fallback) => axis.LengthSquared() > 1e-12f ? Vector3.Normalize(axis) : fallback;

    /// <summary>An axis by its handle.</summary>
    private Vector3 Axis(GizmoHandle handle) => handle switch { GizmoHandle.X => X, GizmoHandle.Y => Y, _ => Z };

    /// <summary>A square's two axes by its handle.</summary>
    private (Vector3 U, Vector3 V) Plane(GizmoHandle handle) => handle switch
    {
        GizmoHandle.XY => (X, Y),
        GizmoHandle.XZ => (X, Z),
        _ => (Y, Z),
    };

    /// <summary>
    /// Its solid shapes as lit triangles, relative to <paramref name="eye"/> as the gizmo pass draws them: a shaft and a
    /// cone for each arrow, a filled square between each two axes and a cube at the centre; the handle taken or hovered
    /// in yellow.
    /// </summary>
    public void Triangles(List<ViewportVertex> output, Vector3 eye, GizmoHandle lit)
    {
        Vector3 o = Origin - eye;
        foreach (var (handle, axis, colour) in new[] { (GizmoHandle.X, X, XColour), (GizmoHandle.Y, Y, YColour), (GizmoHandle.Z, Z, ZColour) })
        {
            uint ink = Solid(lit == handle ? TakenColour : colour);
            Vector3 side = Vector3.Normalize(Vector3.Cross(axis, MathF.Abs(Vector3.Dot(axis, Vector3.UnitZ)) < .9f ? Vector3.UnitZ : Vector3.UnitX));
            Vector3 other = Vector3.Cross(axis, side);
            float shaft = Length * (lit == handle ? .042f : .034f);
            Cylinder(output, o + axis * Length * .08f, o + axis * Length * .76f, axis, side, other, shaft, ink);
            Cone(output, o + axis * Length * .74f, o + axis * Length, axis, side, other, Length * .1f, ink);
        }
        foreach (var (handle, colour) in new[] { (GizmoHandle.XY, ZColour), (GizmoHandle.XZ, YColour), (GizmoHandle.YZ, XColour) })
        {
            (Vector3 u, Vector3 v) = Plane(handle);
            uint ink = Solid(lit == handle ? TakenColour : colour);
            Vector3 normal = Vector3.Normalize(Vector3.Cross(u, v));
            Vector3 a = o + (u * SquareNear + v * SquareNear) * Length, b = o + (u * SquareFar + v * SquareNear) * Length;
            Vector3 c = o + (u * SquareFar + v * SquareFar) * Length, d = o + (u * SquareNear + v * SquareFar) * Length;
            Quad(output, a, b, c, d, normal, ink);
        }
        Cube(output, o, Length * .07f, Solid(ViewportMesh.Pack(235, 235, 240)));
    }

    // Triangles carry no edge lines (their colour's alpha), as a gizmo's shapes are smooth.
    private static uint Solid(uint colour) => colour & 0x00FFFFFF;

    private const int Sides = 16;

    private static void Cylinder(List<ViewportVertex> output, Vector3 from, Vector3 to, Vector3 axis, Vector3 side, Vector3 other, float radius, uint ink)
    {
        for (int k = 0; k < Sides; k++)
        {
            float a0 = k * MathF.Tau / Sides, a1 = (k + 1) * MathF.Tau / Sides;
            Vector3 n0 = side * MathF.Cos(a0) + other * MathF.Sin(a0), n1 = side * MathF.Cos(a1) + other * MathF.Sin(a1);
            Vector3 p0 = from + n0 * radius, p1 = from + n1 * radius, q0 = to + n0 * radius, q1 = to + n1 * radius;
            output.Add(new(p0, n0, ink));
            output.Add(new(p1, n1, ink));
            output.Add(new(q1, n1, ink));
            output.Add(new(p0, n0, ink));
            output.Add(new(q1, n1, ink));
            output.Add(new(q0, n0, ink));
            // The far end's cap.
            output.Add(new(from, -axis, ink));
            output.Add(new(p1, -axis, ink));
            output.Add(new(p0, -axis, ink));
        }
    }

    private static void Cone(List<ViewportVertex> output, Vector3 baseCentre, Vector3 tip, Vector3 axis, Vector3 side, Vector3 other, float radius, uint ink)
    {
        float height = Vector3.Distance(baseCentre, tip);
        for (int k = 0; k < Sides; k++)
        {
            float a0 = k * MathF.Tau / Sides, a1 = (k + 1) * MathF.Tau / Sides, mid = (a0 + a1) / 2;
            Vector3 r0 = side * MathF.Cos(a0) + other * MathF.Sin(a0), r1 = side * MathF.Cos(a1) + other * MathF.Sin(a1);
            Vector3 rm = side * MathF.Cos(mid) + other * MathF.Sin(mid);
            // The slant's normal: out from the axis, tipped towards the point.
            Vector3 Slant(Vector3 r) => Vector3.Normalize(r * height + axis * radius);
            Vector3 p0 = baseCentre + r0 * radius, p1 = baseCentre + r1 * radius;
            output.Add(new(p0, Slant(r0), ink));
            output.Add(new(p1, Slant(r1), ink));
            output.Add(new(tip, Slant(rm), ink));
            output.Add(new(baseCentre, -axis, ink));
            output.Add(new(p1, -axis, ink));
            output.Add(new(p0, -axis, ink));
        }
    }

    private static void Quad(List<ViewportVertex> output, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal, uint ink)
    {
        output.Add(new(a, normal, ink));
        output.Add(new(b, normal, ink));
        output.Add(new(c, normal, ink));
        output.Add(new(a, normal, ink));
        output.Add(new(c, normal, ink));
        output.Add(new(d, normal, ink));
    }

    private static void Cube(List<ViewportVertex> output, Vector3 centre, float half, uint ink)
    {
        foreach (Vector3 n in new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ })
        {
            Vector3 u = MathF.Abs(n.Z) > .5f ? Vector3.UnitX : Vector3.UnitZ;
            Vector3 v = Vector3.Cross(n, u);
            Vector3 f = centre + n * half;
            Quad(output, f - u * half - v * half, f + u * half - v * half, f + u * half + v * half, f - u * half + v * half, n, ink);
        }
    }

    /// <summary>
    /// The handle under a pixel of a view <paramref name="width"/> by <paramref name="height"/>: a square the pointer is
    /// inside, else the arrow whose line it's nearest within <see cref="Reach"/> pixels; none otherwise.
    /// </summary>
    public GizmoHandle HandleAt(OrbitCamera camera, float width, float height, Vector2 pointer)
    {
        Matrix4x4 viewProjection = camera.ViewProjection(width / Math.Max(height, 1), camera.Eye);
        Vector2? Screen(Vector3 point)
        {
            Vector4 clip = Vector4.Transform(new Vector4(point - camera.Eye, 1), viewProjection);
            if (clip.W <= 1e-6f)
                return null;
            return new Vector2((clip.X / clip.W * .5f + .5f) * width, (1 - (clip.Y / clip.W * .5f + .5f)) * height);
        }
        foreach (GizmoHandle handle in new[] { GizmoHandle.XY, GizmoHandle.XZ, GizmoHandle.YZ })
        {
            (Vector3 u, Vector3 v) = Plane(handle);
            Vector2?[] corners =
            [
                Screen(Origin + (u * SquareNear + v * SquareNear) * Length), Screen(Origin + (u * SquareFar + v * SquareNear) * Length),
                Screen(Origin + (u * SquareFar + v * SquareFar) * Length), Screen(Origin + (u * SquareNear + v * SquareFar) * Length),
            ];
            if (corners.All(corner => corner is not null) && Inside(pointer, [.. corners.Select(corner => corner!.Value)]))
                return handle;
        }
        GizmoHandle best = GizmoHandle.None;
        float nearest = Reach;
        foreach (GizmoHandle handle in new[] { GizmoHandle.X, GizmoHandle.Y, GizmoHandle.Z })
        {
            if (Screen(Origin) is not { } from || Screen(Origin + Axis(handle) * Length) is not { } to)
                continue;
            float distance = DistanceToSegment(pointer, from, to);
            if (distance < nearest)
            {
                nearest = distance;
                best = handle;
            }
        }
        return best;
    }

    /// <summary>
    /// Where the pointer's ray through a pixel meets a handle: the nearest point of its axis's line to the ray, or where
    /// the ray crosses its square's plane; none when the ray runs along the axis or the plane.
    /// </summary>
    public Vector3? PointOn(GizmoHandle handle, OrbitCamera camera, float width, float height, Vector2 pointer)
    {
        (Vector3 origin, Vector3 direction) = camera.Ray(pointer.X, pointer.Y, width, height);
        if (handle is GizmoHandle.X or GizmoHandle.Y or GizmoHandle.Z)
        {
            Vector3 axis = Axis(handle);
            float along = Vector3.Dot(axis, direction);
            float denominator = 1 - along * along;
            if (denominator < 1e-4f)
                return null;
            Vector3 between = Origin - origin;
            float s = (along * Vector3.Dot(direction, between) - Vector3.Dot(axis, between)) / denominator;
            return Origin + axis * s;
        }
        if (handle == GizmoHandle.None)
            return null;
        (Vector3 u, Vector3 v) = Plane(handle);
        Vector3 normal = Vector3.Normalize(Vector3.Cross(u, v));
        float facing = Vector3.Dot(normal, direction);
        if (MathF.Abs(facing) < 1e-4f)
            return null;
        float t = Vector3.Dot(normal, Origin - origin) / facing;
        return t <= 0 ? null : origin + direction * t;
    }

    /// <summary>
    /// How far a drag from <paramref name="pressed"/> to <paramref name="now"/> (both on the handle) moves the placement:
    /// along the axis, or in the plane; with <paramref name="step"/>, each axis's share in whole steps.
    /// </summary>
    public Vector3 Offset(GizmoHandle handle, Vector3 pressed, Vector3 now, float? step)
    {
        Vector3 delta = now - pressed;
        Vector3[] axes = handle switch
        {
            GizmoHandle.X => [X],
            GizmoHandle.Y => [Y],
            GizmoHandle.Z => [Z],
            GizmoHandle.XY => [X, Y],
            GizmoHandle.XZ => [X, Z],
            GizmoHandle.YZ => [Y, Z],
            _ => [],
        };
        Vector3 offset = Vector3.Zero;
        foreach (Vector3 axis in axes)
        {
            float amount = Vector3.Dot(delta, axis);
            if (step is { } size and > 0)
                amount = MathF.Round(amount / size) * size;
            offset += axis * amount;
        }
        return offset;
    }

    private static float DistanceToSegment(Vector2 point, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float t = ab.LengthSquared() < 1e-6f ? 0 : Math.Clamp(Vector2.Dot(point - a, ab) / ab.LengthSquared(), 0, 1);
        return Vector2.Distance(point, a + ab * t);
    }

    // Whether a point is inside a convex quad, as its corners go round either way.
    private static bool Inside(Vector2 point, Vector2[] corners)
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
