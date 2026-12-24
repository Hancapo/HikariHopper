using System.Numerics;

namespace HikariHopper.Games.WatchDogs;

/// <summary>
/// What the light probes are lit with at an hour, as the engine works it out: the sky dome's light in spherical harmonics
/// (constant, y, z, x), the sun's or the moon's, and the multipliers of the lighting preset.
/// </summary>
/// <param name="Relight">probes_relight.wgsl's WdRelight.</param>
/// <param name="Elsewhere">The probe for where there are none, along a probe's four directions.</param>
internal readonly record struct WatchDogsProbeLight(Vector4[] Relight, Vector3[] Elsewhere)
{
    /// <summary>How the sky's preset lights: its dome's colour by the angle down from straight up (0 to 1 at the horizon)
    /// towards the sun and away from it, and its intensity.</summary>
    internal readonly record struct Dome(Func<float, Vector3> SunSide, Func<float, Vector3> OppositeSide, float Intensity);

    /// <summary>The preset's probe multipliers.</summary>
    internal readonly record struct Multipliers(float SkyBounce, float SkyDirect, float SunBounce, float SkySaturation, float Scale,
        float StaticLights, float Elsewhere);

    private static readonly Vector4[] Directions =
    [
        new(.282095f, -.345495f, .282095f, -.199471f), new(.282095f, .345495f, .282095f, -.199471f),
        new(.282095f, 0, .282095f, .398943f), new(.282095f, 0, -.488603f, 0),
    ];

    /// <param name="sun">The way towards the sun.</param>
    /// <param name="moon">The way towards the moon.</param>
    /// <param name="moonlight">The moon's light, which the sky's takes in.</param>
    /// <param name="key">The way towards what lights the world, the sun or the moon.</param>
    /// <param name="keyLight">Its light.</param>
    internal static WatchDogsProbeLight At(in Dome dome, in Multipliers multipliers, Vector3 sun, Vector3 moon, Vector3 moonlight, Vector3 key, Vector3 keyLight)
    {
        Vector4[] sky = Sky(dome, multipliers.SkySaturation, sun);
        Vector4 fromMoon = Along(moon) with { X = .282095f * 2 } * .5f;
        for (int c = 0; c < 3; c++)
            sky[c] += fromMoon * moonlight[c];
        Vector4 fromKey = Along(key);
        var values = new Vector4[11];
        for (int c = 0; c < 3; c++)
        {
            values[c] = sky[c] * multipliers.SkyDirect;
            values[3 + c] = sky[c] * multipliers.SkyBounce;
            values[6 + c] = fromKey * (multipliers.SunBounce * keyLight[c]);
        }
        values[9] = new(key, multipliers.Scale * 10);
        values[10] = new(multipliers.StaticLights, 0, 0, 0);
        return new(values, Unshadowed(values, multipliers.Elsewhere));
    }

    // An impulse of light from a direction.
    private static Vector4 Along(Vector3 direction) => new(.282095f, .488603f * direction.Y, .488603f * direction.Z, .488603f * direction.X);

    // The dome's light: the brightness a clear sky has (the CIE's, over what it has at the sun) in the dome's colours, most
    // of their hue taken out, down either side from straight up to the horizon.
    internal static Vector4[] Sky(in Dome dome, float saturation, Vector3 sun)
    {
        const int Steps = 48;
        const float Step = MathF.PI / 2 / Steps;
        float sunHeight = MathF.Max(sun.Z, 1e-4f), sunAngle = MathF.Acos(Math.Clamp(sun.Z, -1, 1));
        float across = MathF.Max(MathF.Sqrt(MathF.Max(1 - sun.Z * sun.Z, 0)), 1e-4f);
        var towards = new Vector2(sun.X, sun.Y) / across;
        float atSun = Clear(0, sunHeight);
        var sky = new Vector4[3];
        for (int side = 1; side >= -1; side -= 2)
            for (int i = 0; i < Steps; i++)
            {
                float down = (i + .5f) * Step, height = MathF.Max(MathF.Cos(down), 1e-4f);
                Vector3 colour = (side > 0 ? dome.SunSide : dome.OppositeSide)((i + .5f) / Steps);
                float luminance = Vector3.Dot(colour, new(.2126f, .7152f, .0722f)) + 1e-4f;
                colour = Vector3.Lerp(Vector3.One, colour / luminance, saturation);
                float weight = Clear(MathF.Abs(sunAngle - side * down), height) / atSun * Step * dome.Intensity;
                Vector2 level = towards * (side * MathF.Sqrt(1 - height * height));
                var projected = new Vector4(.886227f, .50114f * level.Y, .50114f * height, .50114f * level.X) * weight;
                for (int c = 0; c < 3; c++)
                    sky[c] += projected * colour[c];
            }
        return sky;
    }

    // The CIE's clear sky: its brightness this far from the sun, at this height.
    private static float Clear(float fromSun, float height)
    {
        float cosine = MathF.Cos(fromSun);
        return (1 - MathF.Exp(-.08f / height)) * (.77f + 24 * MathF.Exp(-3 * fromSun) + .3f * cosine * cosine);
    }

    // A probe out in the open, as the engine makes one up: a little bounce, and most of the sky seen.
    private static Vector3[] Unshadowed(Vector4[] light, float strength)
    {
        ReadOnlySpan<Vector2> bounce = [new(4, 4), new(0, 0), new(4, 4), new(13, 15)];
        ReadOnlySpan<float> visibility = [.791f, .791f, .796f, 0];
        var key = new Vector3(light[9].X, light[9].Y, light[9].Z);
        // What bounces comes from straight up in all of them.
        float tightness = MathF.Pow(MathF.Max(key.Z, 0), 4);
        var colours = new Vector3[4];
        for (int i = 0; i < 4; i++)
        {
            var transfer = new Vector4(bounce[i].X, 0, bounce[i].Y, 0) / 1024;
            for (int c = 0; c < 3; c++)
                colours[i][c] = MathF.Max(Vector4.Dot(light[3 + c], transfer), 0) + MathF.Max(Vector4.Dot(light[6 + c], transfer), 0) * tightness
                    + MathF.Max(Vector4.Dot(light[c], Directions[i]), 0) * visibility[i];
            colours[i] *= light[9].W * strength;
        }
        return colours;
    }
}
