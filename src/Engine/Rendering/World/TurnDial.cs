using System.Numerics;

namespace HikariHopper.Rendering.World;

/// <summary>
/// The dial under what the wheel turns: lying on a surface, its ring round it, from which way it faced to which way it
/// faces now. <paramref name="Turned"/> and <paramref name="Step"/>, between its ticks, are in radians.
/// </summary>
internal readonly record struct TurnDial(Vector3 Centre, Vector3 Normal, Vector3 From, float Turned, float Step, float Radius, float Pixel)
{
    // Its ring's size on screen, in pixels, whatever the size of what it goes round: enough to read, and not past the view.
    private const float LeastRadius = 70, MostOfView = .36f;

    // Nearer to one another than this, in pixels, its ticks are drawn a few steps apart.
    private const float TickRoom = 9;

    // How far out from the ring its arrow and ticks reach, in pixels, and how far beyond that its label goes.
    private const float ArrowReach = 22, LabelGap = 10;

    /// <summary>How far out from its middle anything of it is, in the world.</summary>
    public float Reach => Radius + (ArrowReach + 4) * Pixel;

    /// <summary>A quarter turn on from where it turns from.</summary>
    public Vector3 Across => Vector3.Cross(Normal, From);

    /// <summary>Which way it faces now.</summary>
    public Vector3 Facing => From * MathF.Cos(Turned) + Across * MathF.Sin(Turned);

    /// <summary>
    /// The dial about a point of a surface for something that <paramref name="facing"/> shows the front of, turned this
    /// many <paramref name="degrees"/> already, that reaches <paramref name="reach"/> from it; as seen by a camera.
    /// </summary>
    public static TurnDial Of(Vector3 centre, Vector3 normal, Matrix4x4 facing, float degrees, float step, float reach, OrbitCamera camera, float width, float height)
    {
        normal = GizmoShapes.Unit(normal, Vector3.UnitZ);
        // A prop's front is its -Y; of one lying on that, its X.
        Vector3 front = Flat(-Vector3.UnitY), now = front.LengthSquared() > .05f ? front : Flat(Vector3.UnitX);
        now = GizmoShapes.Unit(now, GizmoShapes.Around(normal).Side);
        float turned = float.DegreesToRadians(degrees % 360);
        Vector3 from = now * MathF.Cos(turned) - Vector3.Cross(normal, now) * MathF.Sin(turned);
        float pixel = GizmoShapes.LengthAt(centre, camera, height) / GizmoShapes.ScreenLength;
        float radius = Math.Clamp(reach / pixel, LeastRadius, Math.Max(LeastRadius, Math.Min(width, height) * MostOfView));
        float apart = float.DegreesToRadians(Math.Clamp(step, .01f, 180));
        apart *= Math.Max(1, MathF.Ceiling(TickRoom / (apart * radius)));
        return new TurnDial(centre, normal, from, turned, apart, radius * pixel, pixel);

        Vector3 Flat(Vector3 axis)
        {
            axis = GizmoShapes.Unit(Vector3.TransformNormal(axis, facing), Vector3.Zero);
            return axis - normal * Vector3.Dot(axis, normal);
        }
    }

    /// <summary>
    /// Where the top left of its label goes in the view, by the arrow's tip and clear of it, whole pixels so its text stays
    /// sharp; none with the tip behind the camera.
    /// </summary>
    public Vector2? LabelAt(OrbitCamera camera, float width, float height, Vector2 size)
    {
        Func<Vector3, Vector2?> screen = GizmoShapes.Projector(camera, width, height);
        if (screen(Centre) is not { } middle || screen(Centre + Facing * (Radius + ArrowReach * Pixel)) is not { } tip)
            return null;
        Vector2 away = tip - middle;
        away = away.LengthSquared() > 1e-6f ? Vector2.Normalize(away) : -Vector2.UnitY;
        // As far as takes the label's box off the tip whichever way that points.
        float half = MathF.Min(size.X / 2 / MathF.Max(MathF.Abs(away.X), 1e-4f), size.Y / 2 / MathF.Max(MathF.Abs(away.Y), 1e-4f));
        Vector2 at = tip + away * (half + LabelGap) - size / 2;
        return new Vector2(MathF.Round(Math.Clamp(at.X, 0, Math.Max(0, width - size.X))), MathF.Round(Math.Clamp(at.Y, 0, Math.Max(0, height - size.Y))));
    }
}
