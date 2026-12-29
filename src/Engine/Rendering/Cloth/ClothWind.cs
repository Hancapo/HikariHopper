using System.Numerics;

namespace HikariHopper.Rendering.Cloth;

/// <summary>
/// The wind cloths move in: how fast it blows across the ground, in metres a second, its gusts and its eddies worked out
/// from where and when alone, so every cloth of a place feels the same gust, and it's the same however often it's asked.
/// </summary>
internal readonly record struct ClothWind(Vector2 Velocity)
{
    /// <summary>A breeze, for what has no weather of its own.</summary>
    internal const float Breeze = 5;

    /// <summary>The way it blows where nothing else says.</summary>
    internal static readonly Vector2 Heading = Vector2.Normalize(new Vector2(.8f, .6f));

    internal float Speed => Velocity.Length();

    /// <summary>
    /// The wind's eddies as they pass: what each of the wind's directions (along it, across it, up) has of the wind's speed
    /// at a place is a few waves, each going by with the wind.
    /// </summary>
    internal Gust At(double seconds)
    {
        float speed = Speed;
        if (speed < 1e-3f)
            return default;
        var along = new Vector3(Velocity / speed, 0);
        // The gusts come and go over several seconds, never twice the same way; the wind veers a little with them.
        float strength = 1 + .22f * Wave(seconds, .31) + .16f * Wave(seconds, .83) + .1f * Wave(seconds, 1.97);
        float veer = .22f * Wave(seconds, .19) + .12f * Wave(seconds, .57);
        (float sin, float cos) = MathF.SinCos(veer);
        along = new Vector3(along.X * cos - along.Y * sin, along.X * sin + along.Y * cos, 0);
        // How far the eddies have been carried, kept small for the waves' precision; each wave's turn on its own.
        double carried = speed * seconds;
        return new Gust(along, speed * strength, Turn(carried, Gust.Long), Turn(carried, Gust.Middle), Turn(carried, Gust.Short));
    }

    private static float Wave(double seconds, double rate) => (float)Math.Sin(seconds * rate % Math.Tau);

    private static float Turn(double carried, float number) => (float)(carried * number % Math.Tau);

    /// <summary>The wind at a moment.</summary>
    internal readonly record struct Gust(Vector3 Along, float Speed, float First, float Second, float Third)
    {
        // The eddies' wave numbers: about four metres, a metre and a half, and three quarters of one.
        internal const float Long = 1.6f, Middle = 4.3f, Short = 8.7f;

        internal bool Calm => Speed <= 0;

        /// <summary>The wind at a place.</summary>
        internal Vector3 At(Vector3 place)
        {
            float ahead = Vector3.Dot(place, Along), aside = place.X * -Along.Y + place.Y * Along.X, up = place.Z;
            float first = MathF.Sin(ahead * Long + up * .9f + aside * .6f - First);
            float second = MathF.Sin(ahead * Middle - up * 2.1f + aside * 1.7f - Second);
            float third = MathF.Sin(ahead * Short + up * 3.7f - aside * 2.9f - Third);
            float across = .3f * first + .22f * second + .12f * third, lift = .16f * second - .1f * first + .06f * third;
            return new Vector3(Along.X - Along.Y * across, Along.Y + Along.X * across, lift) * (Speed * (1 + .12f * second));
        }
    }
}
