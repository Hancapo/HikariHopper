using System.Numerics;
using HikariHopper.Rendering.Cloth;

namespace HikariHopper.Rendering.World;

/// <summary>
/// The wind over the ground as the shaders that bend plants read it (World/wind.hlsl): the cloths' own at the moment, and
/// how far its gusts have rolled. They cross the fields as waves, so a whole meadow leans and rights itself in turn.
/// </summary>
internal static class GroundWind
{
    // The gusts' wave numbers, as World/wind.hlsl has them: about 35 metres long, 14 and 6.
    internal const float Long = .18f, Middle = .45f, Short = 1.05f;

    // The gusts are carried by the wind above the ground, which blows faster.
    private const float Carried = 1.7f;

    // How long the shaders' seconds run before they begin again, which keeps their sines precise.
    private const double Clock = 3600;

    /// <summary>
    /// Scene/scene.hlsl's wind, its velocity now and the way it blows, and wind_waves, each gust's turn and the seconds.
    /// </summary>
    internal static (Vector4 Wind, Vector4 Waves) At(Vector2 velocity, double seconds)
    {
        float speed = velocity.Length();
        Vector2 heading = speed > 1e-3f ? velocity / speed : ClothWind.Heading;
        ClothWind.Gust now = new ClothWind(velocity).At(seconds);
        double rolled = speed * Carried * seconds;
        return (new Vector4(now.Along.X * now.Speed, now.Along.Y * now.Speed, heading.X, heading.Y),
            new Vector4(Turn(rolled * Long), Turn(rolled * Middle), Turn(rolled * Short), (float)(seconds % Clock)));
    }

    private static float Turn(double radians) => (float)(radians % Math.Tau);
}
