using System.Numerics;
using HikariHopper.Core;

namespace HikariHopper.Rendering;

/// <summary>Where a press took a gizmo's handle: which, the point it met in the world, and a measure the drag starts from.</summary>
internal readonly record struct GizmoPress(GizmoHandle Handle, Vector3 Point, float Measure);

/// <summary>
/// One of the World side's gizmos over a placement (move, rotate or scale): its handles, its shapes, and the transform
/// a drag on one gives.
/// </summary>
internal interface ITransformGizmo
{
    /// <summary>The handle under a pixel of a view <paramref name="width"/> by <paramref name="height"/>; none where there's none.</summary>
    GizmoHandle HandleAt(OrbitCamera camera, float width, float height, Vector2 pointer);

    /// <summary>Its shapes as flat triangles, relative to the eye: solid, and see-through; <paramref name="lit"/> brightened.</summary>
    void Triangles(List<ViewportVertex> solid, List<ViewportVertex> seeThrough, OrbitCamera camera, GizmoHandle lit);

    /// <summary>A press on a handle at a pixel; none when the pointer's ray can't take it there.</summary>
    GizmoPress? Press(GizmoHandle handle, OrbitCamera camera, float width, float height, Vector2 pointer);

    /// <summary>
    /// The transform a drag from <paramref name="press"/> to the pointer gives the placement, which stood at
    /// <paramref name="pressed"/> when pressed; snapped by <paramref name="snap"/> (metres, degrees or scale) when given. None where the pointer's
    /// ray can't say.
    /// </summary>
    Matrix4x4? Drag(GizmoPress press, Matrix4x4 pressed, OrbitCamera camera, float width, float height, Vector2 pointer, float? snap);
}

/// <summary>The gizmo of a tool over a placement.</summary>
internal static class TransformGizmos
{
    /// <summary>The tool's gizmo over a transform seen by a camera in a view <paramref name="height"/> pixels tall; none for Select.</summary>
    public static ITransformGizmo? For(WorldTool tool, Matrix4x4 transform, bool local, OrbitCamera camera, float height) => tool switch
    {
        WorldTool.Move => MoveGizmo.For(transform, local, camera, height),
        WorldTool.Rotate => RotateGizmo.For(transform, local, camera, height),
        WorldTool.Scale => ScaleGizmo.For(transform, camera, height),
        _ => null,
    };

    /// <summary>
    /// What the gizmo stands over for several placements: the middle of where they stand, turned as the last of them is.
    /// One's own transform for one.
    /// </summary>
    public static Matrix4x4 Middle(IReadOnlyList<Matrix4x4> transforms)
    {
        if (transforms.Count == 1)
            return transforms[0];
        Vector3 middle = default;
        foreach (Matrix4x4 transform in transforms)
            middle += transform.Translation / transforms.Count;
        Quaternion turned = Matrix4x4.Decompose(transforms[^1], out _, out Quaternion rotation, out _) ? rotation : Quaternion.Identity;
        return Matrix4x4.CreateFromQuaternion(turned) * Matrix4x4.CreateTranslation(middle);
    }

    /// <summary>
    /// Where one of several placements goes with a drag that took their middle from <paramref name="from"/> to
    /// <paramref name="to"/>: moved and turned round the middle with it, or for one that <paramref name="scales"/>,
    /// scaled along its own axes and as much further from the middle.
    /// </summary>
    public static Matrix4x4 With(Matrix4x4 transform, Matrix4x4 from, Matrix4x4 to, bool scales)
    {
        if (!Matrix4x4.Invert(from, out Matrix4x4 back))
            return transform;
        Matrix4x4 change = back * to;
        if (!scales)
            return transform * change;
        if (!Matrix4x4.Decompose(to, out Vector3 scale, out _, out _))
            return transform;
        Matrix4x4 scaled = Matrix4x4.CreateScale(scale) * transform;
        scaled.Translation = Vector3.Transform(transform.Translation, change);
        return scaled;
    }
}
