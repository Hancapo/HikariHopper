using System.Numerics;
using static HikariHopper.Rendering.GizmoShapes;

namespace HikariHopper.Rendering;

/// <summary>
/// The World side's scale gizmo, as Blender draws its own: a line along each of the placement's own axes with a cube
/// at its end, in the axes' colours, and a white ring at the centre facing the camera that scales it evenly. The maps
/// keep one scale for X and Y together and one for Z, so the X and Y handles scale both together and the Z handle Z
/// alone. A drag scales by how much further out (or in) along the handle the pointer is than where it pressed, in
/// steps with snap.
/// </summary>
internal readonly record struct ScaleGizmo(Vector3 Origin, Vector3 X, Vector3 Y, Vector3 Z, float Length) : ITransformGizmo
{
    private const float ShaftStart = .2f, CubeAt = .9f, RingRadius = .16f;

    public static ScaleGizmo For(Matrix4x4 transform, OrbitCamera camera, float height)
    {
        (Vector3 x, Vector3 y, Vector3 z) = Axes(transform, local: true);
        return new ScaleGizmo(transform.Translation, x, y, z, LengthAt(transform.Translation, camera, height));
    }

    private Vector3 Axis(GizmoHandle handle) => handle switch { GizmoHandle.X => X, GizmoHandle.Y => Y, _ => Z };

    private bool Shown(Vector3 axis, OrbitCamera camera) => MathF.Abs(Vector3.Dot(axis, Toward(Origin, camera))) < .96f;

    public void Triangles(List<ViewportVertex> solid, List<ViewportVertex> seeThrough, OrbitCamera camera, GizmoHandle lit)
    {
        Vector3 o = Origin - camera.Eye;
        // X and Y scale together: either lit lights both.
        bool xy = lit is GizmoHandle.X or GizmoHandle.Y;
        foreach (var (handle, axis, colour) in new[] { (GizmoHandle.X, X, XColour), (GizmoHandle.Y, Y, YColour), (GizmoHandle.Z, Z, ZColour) })
        {
            if (!Shown(axis, camera))
                continue;
            bool on = handle == GizmoHandle.Z ? lit == GizmoHandle.Z : xy;
            uint ink = Flat(on ? Bright(colour) : colour);
            (Vector3 side, Vector3 other) = Around(axis);
            Cylinder(solid, o + axis * Length * ShaftStart, o + axis * Length * CubeAt, side, other, Length * (on ? .016f : .011f), ink);
            Cube(solid, o + axis * Length * CubeAt, Length * (on ? .05f : .042f), ink);
        }
        ViewRing(solid, o, camera, Length * RingRadius, Length * .009f * (lit == GizmoHandle.View ? 1.6f : 1),
            Flat(lit == GizmoHandle.View ? ViewportMesh.Pack(255, 236, 140) : RingColour));
    }

    public GizmoHandle HandleAt(OrbitCamera camera, float width, float height, Vector2 pointer)
    {
        Func<Vector3, Vector2?> screen = Projector(camera, width, height);
        GizmoHandle best = GizmoHandle.None;
        float nearest = Reach;
        foreach (GizmoHandle handle in new[] { GizmoHandle.X, GizmoHandle.Y, GizmoHandle.Z })
        {
            Vector3 axis = Axis(handle);
            if (!Shown(axis, camera) || screen(Origin + axis * Length * ShaftStart) is not { } from || screen(Origin + axis * Length * (CubeAt + .05f)) is not { } to)
                continue;
            float distance = DistanceToSegment(pointer, from, to);
            if (distance < nearest)
            {
                nearest = distance;
                best = handle;
            }
        }
        if (best == GizmoHandle.None && screen(Origin) is { } centre && screen(Origin + camera.Right * Length * RingRadius) is { } rim
            && Vector2.Distance(pointer, centre) <= Vector2.Distance(rim, centre) + Reach / 2)
            best = GizmoHandle.View;
        return best;
    }

    // How far out a pixel is along a handle: along its axis on screen for an axis, from the centre for the ring.
    private float Outward(GizmoHandle handle, OrbitCamera camera, float width, float height, Vector2 pointer)
    {
        Func<Vector3, Vector2?> screen = Projector(camera, width, height);
        if (screen(Origin) is not { } centre)
            return 0;
        if (handle == GizmoHandle.View)
            return Vector2.Distance(pointer, centre);
        if (screen(Origin + Axis(handle) * Length) is not { } end || Vector2.DistanceSquared(end, centre) < 1)
            return 0;
        Vector2 along = Vector2.Normalize(end - centre);
        return Vector2.Dot(pointer - centre, along);
    }

    public GizmoPress? Press(GizmoHandle handle, OrbitCamera camera, float width, float height, Vector2 pointer)
    {
        if (handle == GizmoHandle.None)
            return null;
        float measure = Outward(handle, camera, width, height, pointer);
        return measure > 2 ? new GizmoPress(handle, Origin, measure) : null;
    }

    public Matrix4x4? Drag(GizmoPress press, Matrix4x4 pressed, OrbitCamera camera, float width, float height, Vector2 pointer, float? snap)
    {
        float factor = Math.Max(Outward(press.Handle, camera, width, height, pointer), 0) / press.Measure;
        if (!Matrix4x4.Decompose(pressed, out Vector3 scale, out Quaternion rotation, out Vector3 position))
            return null;
        float xy = scale.X, z = scale.Z;
        float Scaled(float value)
        {
            float result = value * factor;
            return snap is { } step ? MathF.Round(result / step) * step : result;
        }
        if (press.Handle != GizmoHandle.Z)
            xy = Scaled(xy);
        if (press.Handle is GizmoHandle.Z or GizmoHandle.View)
            z = Scaled(z);
        // Never down to nothing, which would leave no transform to invert.
        xy = Math.Max(xy, .01f);
        z = Math.Max(z, .01f);
        return Matrix4x4.CreateScale(xy, xy, z) * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(position);
    }
}
