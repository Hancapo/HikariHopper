using System.Numerics;
using HikariHopper.Core;
using static HikariHopper.Rendering.GizmoShapes;

namespace HikariHopper.Rendering;

/// <summary>A box's edges, as thin as a line on screen wherever they are: around what's picked that has no outline of its own.</summary>
internal static class BoxEdges
{
    private const float Pixels = 1.6f;

    /// <summary>Its edges as flat triangles facing the eye.</summary>
    public static void Triangles(List<ViewportVertex> output, MapBox box, OrbitCamera camera, float height, uint ink)
    {
        for (int corner = 0; corner < 8; corner++)
            for (int axis = 0; axis < 3; axis++)
                if ((corner >> axis & 1) == 0)
                    Edge(At(corner), At(corner | 1 << axis));

        Vector3 At(int corner) => new((corner & 1) == 0 ? box.Min.X : box.Max.X, (corner & 2) == 0 ? box.Min.Y : box.Max.Y, (corner & 4) == 0 ? box.Min.Z : box.Max.Z);

        void Edge(Vector3 from, Vector3 to)
        {
            // Only what's before the eye: its width there is that of its depth.
            float a = Vector3.Dot(from - camera.Eye, camera.Forward), b = Vector3.Dot(to - camera.Eye, camera.Forward);
            const float Near = .1f;
            if (a < Near && b < Near)
                return;
            if (a < Near)
                from = Vector3.Lerp(from, to, (Near - a) / (b - a));
            else if (b < Near)
                to = Vector3.Lerp(to, from, (Near - b) / (a - b));
            (Vector3 one, Vector3 other) = (Side(from), Side(to));
            Quad(output, from - camera.Eye - one, from - camera.Eye + one, to - camera.Eye + other, to - camera.Eye - other, -camera.Forward, ink);

            Vector3 Side(Vector3 at)
            {
                Vector3 across = Vector3.Cross(to - from, at - camera.Eye);
                return across.LengthSquared() < 1e-12f ? default : Vector3.Normalize(across) * (LengthAt(at, camera, height) / ScreenLength * Pixels / 2);
            }
        }
    }
}
