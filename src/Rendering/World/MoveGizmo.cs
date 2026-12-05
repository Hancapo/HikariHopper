using System.Numerics;

namespace HikariHopper.Rendering;

/// <summary>
/// A part of the move gizmo the pointer can take: an axis's arrow, the square between two axes, or the ring at its
/// centre, which moves in the view's plane.
/// </summary>
internal enum GizmoHandle
{
    None,
    X,
    Y,
    Z,
    XY,
    XZ,
    YZ,
    View,
}

/// <summary>
/// The World side's move gizmo over a placement, drawn as Blender draws its own: a thin arrow along each axis with a cone
/// at its tip, in Blender's red, green and blue for X, Y and Z; a small see-through square between each two axes, in the
/// third's colour, that moves it in their plane; and a white ring facing the camera at the centre, which moves it in the
/// view's plane. All in flat colours, the same size on screen however far it is; the handle under the pointer or taken
/// brightens. The axes are the world's, or with <c>local</c> the placement's own. It's taken by the pointer within a few
/// pixels of an arrow or the ring, or inside a square; a drag moves the placement by where the pointer's ray meets the
/// axis or the plane, against where it met it when pressed.
/// </summary>
internal readonly record struct MoveGizmo(Vector3 Origin, Vector3 X, Vector3 Y, Vector3 Z, float Length)
{
    /// <summary>How long each arrow is on screen, in pixels.</summary>
    public const float ScreenLength = 120;

    /// <summary>How near an arrow or the ring the pointer takes it, in pixels.</summary>
    public const float Reach = 8;

    /// <summary>Where an arrow's shaft starts, past the ring, and where its cone starts, as shares of its length.</summary>
    private const float ShaftStart = .2f, ConeStart = .84f;

    /// <summary>Where the squares between the axes sit along them, as shares of an arrow.</summary>
    private const float SquareNear = .26f, SquareFar = .4f;

    /// <summary>The ring at the centre: its radius, and its line's half width, as shares of an arrow.</summary>
    private const float RingRadius = .16f, RingHalfWidth = .009f;

    // As Blender does: an arrow pointing nearly along the view, which couldn't be dragged along, is hidden, and so is a
    // square seen nearly edge-on.
    private bool Shown(Vector3 axis, OrbitCamera camera) => MathF.Abs(Vector3.Dot(axis, Toward(camera))) < .96f;

    private bool Shown(GizmoHandle square, OrbitCamera camera)
    {
        (Vector3 u, Vector3 v) = Plane(square);
        return MathF.Abs(Vector3.Dot(Vector3.Normalize(Vector3.Cross(u, v)), Toward(camera))) > .2f;
    }

    private Vector3 Toward(OrbitCamera camera) => Vector3.Normalize(camera.Eye - Origin) is var toward && float.IsFinite(toward.X) ? toward : -camera.Forward;

    // Blender's axis colours.
    public static readonly uint XColour = ViewportMesh.Pack(255, 51, 82);
    public static readonly uint YColour = ViewportMesh.Pack(139, 220, 0);
    public static readonly uint ZColour = ViewportMesh.Pack(40, 144, 255);
    public static readonly uint RingColour = ViewportMesh.Pack(255, 255, 255);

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
    /// Its shapes as flat triangles, relative to the camera's eye as the gizmo pass draws them: the arrows' shafts and
    /// cones and the ring, solid; the squares, see-through. The handle taken or under the pointer, <paramref name="lit"/>,
    /// brightens.
    /// </summary>
    public void Triangles(List<ViewportVertex> solid, List<ViewportVertex> seeThrough, OrbitCamera camera, GizmoHandle lit)
    {
        Vector3 o = Origin - camera.Eye;
        foreach (var (handle, axis, colour) in new[] { (GizmoHandle.X, X, XColour), (GizmoHandle.Y, Y, YColour), (GizmoHandle.Z, Z, ZColour) })
        {
            if (!Shown(axis, camera))
                continue;
            uint ink = Flat(lit == handle ? Bright(colour) : colour);
            Vector3 side = Vector3.Normalize(Vector3.Cross(axis, MathF.Abs(Vector3.Dot(axis, Vector3.UnitZ)) < .9f ? Vector3.UnitZ : Vector3.UnitX));
            Vector3 other = Vector3.Cross(axis, side);
            float shaft = Length * (lit == handle ? .016f : .011f);
            Cylinder(solid, o + axis * Length * ShaftStart, o + axis * Length * ConeStart, side, other, shaft, ink);
            Cone(solid, o + axis * Length * ConeStart, o + axis * Length, axis, side, other, Length * (lit == handle ? .06f : .052f), ink);
        }
        foreach (var (handle, colour) in new[] { (GizmoHandle.XY, ZColour), (GizmoHandle.XZ, YColour), (GizmoHandle.YZ, XColour) })
        {
            if (!Shown(handle, camera))
                continue;
            (Vector3 u, Vector3 v) = Plane(handle);
            uint ink = Flat(lit == handle ? Bright(colour) : colour);
            Vector3 normal = Vector3.Normalize(Vector3.Cross(u, v));
            Quad(lit == handle ? solid : seeThrough, o + (u * SquareNear + v * SquareNear) * Length, o + (u * SquareFar + v * SquareNear) * Length,
                o + (u * SquareFar + v * SquareFar) * Length, o + (u * SquareNear + v * SquareFar) * Length, normal, ink);
        }
        // The ring faces the camera.
        float width = Length * RingHalfWidth * (lit == GizmoHandle.View ? 1.6f : 1);
        uint ring = Flat(lit == GizmoHandle.View ? ViewportMesh.Pack(255, 236, 140) : RingColour);
        const int Segments = 48;
        for (int k = 0; k < Segments; k++)
        {
            float a0 = k * MathF.Tau / Segments, a1 = (k + 1) * MathF.Tau / Segments;
            Vector3 d0 = camera.Right * MathF.Cos(a0) + camera.Up * MathF.Sin(a0), d1 = camera.Right * MathF.Cos(a1) + camera.Up * MathF.Sin(a1);
            float inner = Length * RingRadius - width, outer = Length * RingRadius + width;
            Quad(solid, o + d0 * inner, o + d1 * inner, o + d1 * outer, o + d0 * outer, -camera.Forward, ring);
        }
    }

    // Triangles carry no edge lines (their colour's alpha).
    private static uint Flat(uint colour) => colour & 0x00FFFFFF;

    // A handle under the pointer or taken: its colour halfway to white.
    private static uint Bright(uint colour)
    {
        byte Lift(uint channel) => (byte)(channel + (255 - channel) / 2);
        return ViewportMesh.Pack(Lift(colour & 0xFF), Lift((colour >> 8) & 0xFF), Lift((colour >> 16) & 0xFF));
    }

    private const int Sides = 12;

    private static void Cylinder(List<ViewportVertex> output, Vector3 from, Vector3 to, Vector3 side, Vector3 other, float radius, uint ink)
    {
        for (int k = 0; k < Sides; k++)
        {
            float a0 = k * MathF.Tau / Sides, a1 = (k + 1) * MathF.Tau / Sides;
            Vector3 n0 = side * MathF.Cos(a0) + other * MathF.Sin(a0), n1 = side * MathF.Cos(a1) + other * MathF.Sin(a1);
            Quad(output, from + n0 * radius, from + n1 * radius, to + n1 * radius, to + n0 * radius, n0, ink);
        }
    }

    private static void Cone(List<ViewportVertex> output, Vector3 baseCentre, Vector3 tip, Vector3 axis, Vector3 side, Vector3 other, float radius, uint ink)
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

    private static void Quad(List<ViewportVertex> output, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal, uint ink)
    {
        output.Add(new(a, normal, ink));
        output.Add(new(b, normal, ink));
        output.Add(new(c, normal, ink));
        output.Add(new(a, normal, ink));
        output.Add(new(c, normal, ink));
        output.Add(new(d, normal, ink));
    }

    /// <summary>
    /// The handle under a pixel of a view <paramref name="width"/> by <paramref name="height"/>: a square the pointer is
    /// inside, else the arrow whose line it's nearest within <see cref="Reach"/> pixels, else the ring when it's on it or
    /// inside it; none otherwise.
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
            if (!Shown(handle, camera))
                continue;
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
            if (!Shown(Axis(handle), camera))
                continue;
            if (Screen(Origin + Axis(handle) * Length * ShaftStart) is not { } from || Screen(Origin + Axis(handle) * Length) is not { } to)
                continue;
            float distance = DistanceToSegment(pointer, from, to);
            if (distance < nearest)
            {
                nearest = distance;
                best = handle;
            }
        }
        if (best == GizmoHandle.None && Screen(Origin) is { } centre && Screen(Origin + camera.Right * Length * RingRadius) is { } rim
            && Vector2.Distance(pointer, centre) <= Vector2.Distance(rim, centre) + Reach / 2)
            best = GizmoHandle.View;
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
        Vector3 normal;
        if (handle == GizmoHandle.View)
            normal = camera.Forward;
        else
        {
            (Vector3 u, Vector3 v) = Plane(handle);
            normal = Vector3.Normalize(Vector3.Cross(u, v));
        }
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
            GizmoHandle.View => [X, Y, Z],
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
