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
    /// <paramref name="pressed"/> when pressed; in the tool's steps with <paramref name="snap"/>. None where the pointer's
    /// ray can't say.
    /// </summary>
    Matrix4x4? Drag(GizmoPress press, Matrix4x4 pressed, OrbitCamera camera, float width, float height, Vector2 pointer, bool snap);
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
}
