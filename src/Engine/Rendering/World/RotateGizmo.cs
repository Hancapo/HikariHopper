using System.Numerics;
using static HikariHopper.Rendering.GizmoShapes;

namespace HikariHopper.Rendering;

/// <summary>
/// The World side's rotate gizmo, as Blender draws its own: a ring round each axis in its colour, only its half towards
/// the camera, and a white ring round them facing the camera that turns the placement about the view. A drag on a ring
/// turns the placement about that axis through its origin by the angle the pointer goes round it, in steps with
/// snap. The axes are the world's, or with <c>local</c> the placement's own; a ring seen nearly edge-on is hidden.
/// </summary>
internal readonly record struct RotateGizmo(Vector3 Origin, Vector3 X, Vector3 Y, Vector3 Z, float Length) : ITransformGizmo
{
    private const float AxisRadius = .8f, ViewRadius = .98f, Thickness = .011f;

    public static RotateGizmo For(Matrix4x4 transform, bool local, OrbitCamera camera, float height)
    {
        (Vector3 x, Vector3 y, Vector3 z) = Axes(transform, local);
        return new RotateGizmo(transform.Translation, x, y, z, LengthAt(transform.Translation, camera, height));
    }

    private Vector3 Axis(GizmoHandle handle, OrbitCamera camera) => handle switch
    {
        GizmoHandle.X => X,
        GizmoHandle.Y => Y,
        GizmoHandle.Z => Z,
        _ => -camera.Forward,
    };

    // The ring's plane: two directions across its axis.
    private static (Vector3 U, Vector3 V) Across(Vector3 axis) => Around(axis);

    // A ring seen nearly edge-on can't be turned by going round it.
    private bool Shown(Vector3 axis, OrbitCamera camera) => MathF.Abs(Vector3.Dot(axis, Toward(Origin, camera))) > .12f;

    public void Triangles(List<ViewportVertex> solid, List<ViewportVertex> seeThrough, OrbitCamera camera, GizmoHandle lit)
    {
        Vector3 o = Origin - camera.Eye, toward = Toward(Origin, camera);
        foreach (var (handle, axis, colour) in new[] { (GizmoHandle.X, X, XColour), (GizmoHandle.Y, Y, YColour), (GizmoHandle.Z, Z, ZColour) })
        {
            if (!Shown(axis, camera))
                continue;
            (Vector3 u, Vector3 v) = Across(axis);
            Ring(solid, o, u, v, Length * AxisRadius, Length * Thickness * (lit == handle ? 1.5f : 1), Flat(lit == handle ? Bright(colour) : colour), toward);
        }
        ViewRing(solid, o, camera, Length * ViewRadius, Length * Thickness * (lit == GizmoHandle.View ? 1.5f : 1),
            Flat(lit == GizmoHandle.View ? ViewportMesh.Pack(255, 236, 140) : RingColour));
    }

    public GizmoHandle HandleAt(OrbitCamera camera, float width, float height, Vector2 pointer)
    {
        Func<Vector3, Vector2?> screen = Projector(camera, width, height);
        Vector3 toward = Toward(Origin, camera);
        GizmoHandle best = GizmoHandle.None;
        float nearest = Reach;
        foreach (GizmoHandle handle in new[] { GizmoHandle.X, GizmoHandle.Y, GizmoHandle.Z })
        {
            Vector3 axis = Axis(handle, camera);
            if (!Shown(axis, camera))
                continue;
            (Vector3 u, Vector3 v) = Across(axis);
            float distance = DistanceToRing(screen, pointer, Origin, u, v, Length * AxisRadius, toward);
            if (distance < nearest)
            {
                nearest = distance;
                best = handle;
            }
        }
        float view = DistanceToRing(screen, pointer, Origin, camera.Right, camera.Up, Length * ViewRadius);
        if (view < nearest)
            best = GizmoHandle.View;
        return best;
    }

    // The angle round the gizmo's centre on screen, counter-clockwise as seen, of a pixel.
    private float ScreenAngle(OrbitCamera camera, float width, float height, Vector2 pointer) =>
        Projector(camera, width, height)(Origin) is { } centre ? MathF.Atan2(-(pointer.Y - centre.Y), pointer.X - centre.X) : 0;

    public GizmoPress? Press(GizmoHandle handle, OrbitCamera camera, float width, float height, Vector2 pointer) =>
        handle == GizmoHandle.None ? null : new GizmoPress(handle, Axis(handle, camera), ScreenAngle(camera, width, height, pointer));

    public Matrix4x4? Drag(GizmoPress press, Matrix4x4 pressed, OrbitCamera camera, float width, float height, Vector2 pointer, float? snap)
    {
        // Round the centre on screen: counter-clockwise turns about an axis towards the camera the right-handed way.
        Vector3 axis = press.Point;
        float turned = ScreenAngle(camera, width, height, pointer) - press.Measure;
        turned = MathF.IEEERemainder(turned, MathF.Tau);
        float angle = Vector3.Dot(axis, Toward(Origin, camera)) >= 0 ? turned : -turned;
        if (snap is { } degrees)
        {
            float step = float.DegreesToRadians(degrees);
            angle = MathF.Round(angle / step) * step;
        }
        return pressed * Matrix4x4.CreateTranslation(-Origin) * Matrix4x4.CreateFromAxisAngle(axis, angle) * Matrix4x4.CreateTranslation(Origin);
    }
}
