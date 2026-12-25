using System.Numerics;

namespace HikariHopper.Rendering.World;

/// <summary>Where an object's picture is taken from: the side that shows most of it, as close as shows it whole.</summary>
internal static class ObjectPictureView
{
    // How much of an object is looked at to choose: enough for any, few enough for a building not to take longer.
    private const int Triangles = 6000;

    // How much of the picture the object fills, across or down.
    private const float Fill = .9f;

    // How much of what the best side shows the usual one must, to be kept: only what is nearly flat, or open at the
    // back, is looked at from elsewhere.
    private const float Usual = .5f;

    private const float Yaw = -1, Pitch = .35f;

    /// <summary>Turns the camera to the object; false for one with nothing to see.</summary>
    public static bool Aim(OrbitCamera camera, DrawableScene scene)
    {
        (List<Vector3> points, List<Vector3> facing) = Sample(scene);
        if (points.Count == 0)
            return false;
        Vector3 min = points[0], max = points[0];
        foreach (Vector3 point in points)
            (min, max) = (Vector3.Min(min, point), Vector3.Max(max, point));
        float radius = Math.Max((max - min).Length() / 2, .01f);
        camera.Frame((min + max) / 2, radius);
        (float yaw, float pitch) = Side(facing);
        camera.Restore(camera.Current with { Yaw = yaw, Pitch = pitch });
        // The nearest eye that sees every point, a pyramid of the picture's sides pushed forward until it touches them:
        // along each axis, the furthest point out on either side says where the two sides meet.
        (Vector3 right, Vector3 up, Vector3 forward) = (camera.Right, camera.Up, camera.Forward);
        float slope = OrbitCamera.TanHalf * Fill;
        Vector2 positive = new(float.MinValue), negative = new(float.MinValue);
        float first = float.MaxValue, last = float.MinValue;
        foreach (Vector3 point in points)
        {
            var across = new Vector2(Vector3.Dot(point, right), Vector3.Dot(point, up));
            float depth = Vector3.Dot(point, forward);
            positive = Vector2.Max(positive, across - new Vector2(slope * depth));
            negative = Vector2.Max(negative, -across - new Vector2(slope * depth));
            (first, last) = (Math.Min(first, depth), Math.Max(last, depth));
        }
        Vector2 middle = (positive - negative) / 2, meet = (positive + negative) / (-2 * slope);
        float back = Math.Min(Math.Min(meet.X, meet.Y), first - radius * .05f), distance = (first + last) / 2 - back;
        Vector3 eye = right * middle.X + up * middle.Y + forward * back;
        camera.Restore(camera.Current with { Center = eye + forward * distance, Distance = distance });
        return true;
    }

    // The usual side, or the one of the eight around the object, from above and from below, that shows the most surface.
    private static (float Yaw, float Pitch) Side(List<Vector3> facing)
    {
        float Shown(float yaw, float pitch)
        {
            var toward = new Vector3(MathF.Cos(pitch) * MathF.Cos(yaw), MathF.Cos(pitch) * MathF.Sin(yaw), MathF.Sin(pitch));
            float shown = 0;
            foreach (Vector3 surface in facing)
                shown += Math.Max(0, Vector3.Dot(surface, toward));
            return shown;
        }
        (float Yaw, float Pitch) best = (Yaw, Pitch);
        float usual = Shown(Yaw, Pitch), most = usual;
        foreach (float pitch in (ReadOnlySpan<float>)[Pitch, -Pitch])
            for (int quarter = 0; quarter < 4; quarter++)
            {
                float yaw = MathF.IEEERemainder(Yaw + quarter * MathF.PI / 2, MathF.Tau), shown = Shown(yaw, pitch);
                if (shown > most)
                    (best, most) = ((yaw, pitch), shown);
            }
        return usual >= most * Usual ? (Yaw, Pitch) : best;
    }

    // Corners of the triangles drawn, and each triangle's area towards where its corners' normals face.
    private static (List<Vector3> Points, List<Vector3> Facing) Sample(DrawableScene scene)
    {
        var points = new List<Vector3>();
        var facing = new List<Vector3>();
        SurfacePart[] parts = [.. scene.Parts.Where(part => part.Primary && part.Shown)];
        long triangles = parts.Sum(part => (long)part.TriangleCount);
        uint step = (uint)Math.Max(1, triangles / Triangles);
        foreach (SurfacePart part in parts)
            for (uint triangle = 0; triangle < part.TriangleCount; triangle += step)
            {
                SurfaceVertex Corner(uint corner) => scene.Vertices[scene.Indices[part.FirstIndex + triangle * 3 + corner] + part.BaseVertex];
                SurfaceVertex a = Corner(0), b = Corner(1), c = Corner(2);
                Vector3 area = Vector3.Cross(b.Position - a.Position, c.Position - a.Position);
                if (!float.IsFinite(area.LengthSquared()))
                    continue;
                points.Add(a.Position + scene.Origin);
                points.Add(b.Position + scene.Origin);
                points.Add(c.Position + scene.Origin);
                Vector3 normal = a.Normal + b.Normal + c.Normal;
                facing.Add(Vector3.Dot(area, normal) < 0 ? -area : area);
            }
        return (points, facing);
    }
}
