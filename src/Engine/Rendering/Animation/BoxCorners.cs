using System.Numerics;
using CommonFury.Numerics;

namespace HikariHopper.Rendering.Animation;

internal static class BoxCorners
{
    /// <summary>One of a box's eight corners: the greater end of X, Y and Z by the number's first, second and third bits.</summary>
    public static Vector3 Corner(this in Aabb3 box, int corner) =>
        new((corner & 1) == 0 ? box.Minimum.X : box.Maximum.X, (corner & 2) == 0 ? box.Minimum.Y : box.Maximum.Y, (corner & 4) == 0 ? box.Minimum.Z : box.Maximum.Z);
}
