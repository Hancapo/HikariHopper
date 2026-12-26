using System.Numerics;

namespace HikariHopper.Rendering.World;

internal enum ConnectorKind { Tube, Track }

/// <summary>An end of a piece, in model space until transformed. Out points away from the piece along the route.</summary>
internal readonly record struct WorldConnector(ConnectorKind Kind, Vector3 Center, Vector3 Out, Vector3 Up, float Width)
{
    public bool Fits(WorldConnector other) => Kind == other.Kind && MathF.Abs(Width - other.Width) <= Width * .05f;

    public bool Meets(WorldConnector other) => Fits(other) && Vector3.DistanceSquared(Center, other.Center) < .05f * .05f
        && Vector3.Dot(Out, other.Out) < -.99f;

    public WorldConnector Transformed(Matrix4x4 transform)
    {
        Vector3 across = Vector3.TransformNormal(Vector3.Cross(Out, Up), transform);
        Vector3 along = Vector3.Normalize(Vector3.TransformNormal(Out, transform));
        return new(Kind, Vector3.Transform(Center, transform), along,
            Vector3.Normalize(Vector3.Cross(across, along)), Width * across.Length());
    }

    // The two ends meet facing opposite ways. Twist is around the seam's axis, even on a banked curve.
    public Matrix4x4 Join(WorldConnector target, float twist)
    {
        Matrix4x4 local = Matrix4x4.CreateWorld(Center, Out, Up);
        Matrix4x4 facing = Matrix4x4.CreateWorld(target.Center, -target.Out, target.Up);
        Matrix4x4.Invert(local, out Matrix4x4 inverse);
        return inverse * Matrix4x4.CreateRotationZ(twist) * facing;
    }
}
