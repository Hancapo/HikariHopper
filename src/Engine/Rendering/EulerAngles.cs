using System.Numerics;

namespace HikariHopper.Rendering;

/// <summary>
/// Rotations as angles in degrees about X, Y and Z, applied in that order (as the game's entity rotations read): the
/// heading about Z, then the pitch and roll.
/// </summary>
internal static class EulerAngles
{
    public static Vector3 Of(Quaternion q)
    {
        // Row-vector rotation: X first, then Y, then Z.
        double sinX = 2 * (q.W * q.X + q.Y * q.Z), cosX = 1 - 2 * (q.X * q.X + q.Y * q.Y);
        double sinY = Math.Clamp(2 * (q.W * q.Y - q.Z * q.X), -1, 1);
        double sinZ = 2 * (q.W * q.Z + q.X * q.Y), cosZ = 1 - 2 * (q.Y * q.Y + q.Z * q.Z);
        // A hair off nought reads as nought, not -0.0°.
        static float Degrees(double radians)
        {
            float degrees = (float)(radians * 180 / Math.PI);
            return Math.Abs(degrees) < 0.05f ? 0 : degrees;
        }
        return new Vector3(Degrees(Math.Atan2(sinX, cosX)), Degrees(Math.Asin(sinY)), Degrees(Math.Atan2(sinZ, cosZ)));
    }

    /// <summary>The rotation of such angles.</summary>
    public static Quaternion Rotation(Vector3 degrees)
    {
        Vector3 turn = degrees * (MathF.PI / 180);
        return Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, turn.Z) * Quaternion.CreateFromAxisAngle(Vector3.UnitY, turn.Y) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, turn.X));
    }
}
