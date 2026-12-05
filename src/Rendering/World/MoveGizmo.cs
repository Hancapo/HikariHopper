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
/// The World side's move gizmo over a placement: an arrow along each axis, red for X, green for Y and blue for Z, and
/// a square between each two that moves it in their plane, the same size on screen however far it is. The axes are the
/// world's, or with <c>local</c> the placement's own. It's drawn as overlay lines, over everything, and taken by the
/// pointer within a few pixels of its lines; a drag moves the placement by where the pointer's ray meets the axis or the
/// plane, against where it met it when pressed.
/// </summary>
internal readonly record struct MoveGizmo(Vector3 Origin, Vector3 X, Vector3 Y, Vector3 Z, float Length)
{
    /// <summary>How long each arrow is on screen, in pixels.</summary>
    public const float ScreenLength = 110;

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

    /// <summary>Its lines, relative to <paramref name="eye"/> as the overlay draws them; the handle taken or hovered in yellow.</summary>
    public void Segments(List<ViewportSegment> output, Vector3 eye, GizmoHandle lit)
    {
        Vector3 o = Origin - eye;
        foreach (var (handle, axis, colour) in new[] { (GizmoHandle.X, X, XColour), (GizmoHandle.Y, Y, YColour), (GizmoHandle.Z, Z, ZColour) })
        {
            uint ink = lit == handle ? TakenColour : colour;
            Vector3 tip = o + axis * Length;
            output.Add(new(o, tip, ink, lit == handle ? 4 : 3));
            // The arrow's head: a cone of lines from its tip back around the axis.
            Vector3 side = Vector3.Normalize(Vector3.Cross(axis, MathF.Abs(axis.Z) < .9f ? Vector3.UnitZ : Vector3.UnitX));
            Vector3 other = Vector3.Cross(axis, side);
            Vector3 back = tip - axis * Length * .16f;
            float spread = Length * .055f;
            for (int k = 0; k < 8; k++)
            {
                float angle = k * MathF.PI / 4;
                Vector3 rim = back + (side * MathF.Cos(angle) + other * MathF.Sin(angle)) * spread;
                output.Add(new(tip, rim, ink, 2));
            }
        }
        foreach (var (handle, colour) in new[] { (GizmoHandle.XY, ZColour), (GizmoHandle.XZ, YColour), (GizmoHandle.YZ, XColour) })
        {
            (Vector3 u, Vector3 v) = Plane(handle);
            uint ink = lit == handle ? TakenColour : colour;
            float width = lit == handle ? 3 : 2;
            Vector3 a = o + (u * SquareNear + v * SquareNear) * Length, b = o + (u * SquareFar + v * SquareNear) * Length;
            Vector3 c = o + (u * SquareFar + v * SquareFar) * Length, d = o + (u * SquareNear + v * SquareFar) * Length;
            output.Add(new(a, b, ink, width));
            output.Add(new(b, c, ink, width));
            output.Add(new(c, d, ink, width));
            output.Add(new(d, a, ink, width));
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
