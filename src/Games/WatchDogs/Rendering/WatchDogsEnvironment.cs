using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using DogsFury.Hashing;
using DogsFury.Objects;

using HikariHopper.Rendering;

namespace HikariHopper.Games.WatchDogs;

/// <summary>
/// Watch Dogs' light at an hour, from one of the game's environment lighting presets: the
/// <c>generated\databases\generic\environmentlighting.lib</c> preset the open world's Clear weather names
/// (windy_city.game.xml's EnvironmentSettings: <c>E3_2013.Clear_Lighting</c>), its gradients and curves read at the hour.
/// </summary>
/// <remarks>
/// The engine turns a preset into the deferred lighting's constants in code that isn't in the files. Taken here by name:
/// the sun's light (gradSunLightColor times curveSunLightIntensity) as LightFrontColor, with no back colour; the ambient
/// sky and ground (each gradient times its intensity curve) as AmbientSkyColor and AmbientGroundColor; the exposure value
/// as ExposureScale = 2^EV; the world shadow contribution as how much the shadow darkens. The sun-front and sun-back
/// ambients, the probes' multipliers and the painted GI feed the game's light probes, which a model has none of. Gradient
/// colours are read as sRGB. Curves are cubic Béziers between knots, each knot holding one handle (time, value).
/// </remarks>
internal sealed class WatchDogsEnvironment
{
    /// <summary>The preset the open world's Clear weather lights with.</summary>
    public const string ClearPreset = "E3_2013.Clear_Lighting";

    private readonly FcbObject preset;
    private readonly FcbObject? sky, fog, clouds;

    private WatchDogsEnvironment(FcbObject preset, string name, Func<string, byte[]?> files)
    {
        this.preset = preset;
        Name = name;
        sky = ReadPreset(files, "sky", "E3_2013.Clear_Sky");
        fog = ReadPreset(files, "environmentfog", "E3_2013.Clear_Fog");
        clouds = ReadPreset(files, "clouds", "CloudGeneric_01.CloudGeneric_01");
    }

    public string Name { get; }

    /// <summary>The light at <paramref name="hours"/> (0 to 24).</summary>
    public readonly record struct Sample(Vector3 SunFront, Vector3 AmbientSky, Vector3 AmbientGround, float ExposureValue, float ShadowContribution)
    {
        public Vector3 Moon { get; init; }
        /// <summary>ExposureScale, which the deferred lighting multiplies its output by.</summary>
        public float ExposureScale => MathF.Pow(2, ExposureValue);
    }

    /// <summary>The preset <paramref name="name"/> from the game's library, or null when the game has neither.</summary>
    public static WatchDogsEnvironment? Read(Func<string, byte[]?>? files, string name = ClearPreset)
    {
        return files is not null && ReadPreset(files, "environmentlighting", name) is { } light
            ? new WatchDogsEnvironment(light, name, files) : null;
    }

    private static FcbObject? ReadPreset(Func<string, byte[]?> files, string libraryName, string name)
    {
        if (files($@"generated\databases\generic\{libraryName}.lib") is not { } bytes)
            return null;
        FcbFile library;
        try
        {
            library = FcbFile.Read(bytes);
        }
        catch (InvalidDataException)
        {
            return null;
        }
        foreach (FcbObject candidate in library.Root.Children)
            if (candidate["text_hidName"] is { Length: > 1 } text && Encoding.ASCII.GetString(text, 0, text.Length - 1) == name)
                return candidate;
        return null;
    }

    public Sample At(float hours)
    {
        float t = DayCycle.Wrap(hours) / 24;
        Vector3 Light(string gradient, string curve) => Gradient(preset, gradient, t) * Curve(preset, curve, t);
        return new Sample(
            Light("gradSunLightColor", "curveSunLightIntensity"),
            Light("gradAmbientSkyColor", "curveAmbientSkyIntensity"),
            Light("gradAmbientGroundColor", "curveAmbientGroundIntensity"),
            Curve(preset, "curveExposureValue", t),
            Curve(preset, "curveWorldShadowContribution", t))
        {
            Moon = Light("gradMoonLightColor", "curveMoonLightIntensity"),
        };
    }

    // Sky gradients are keyed twice, first by hour and then by elevation. Sample more densely
    // at the horizon, where the colours change over just a few degrees.
    private static void SkyRamp(FcbObject sky, string name, float t, float intensity, Span<Vector4> ramp)
    {
        var keys = Knots(sky, name).Where(k => k["Position"] is { Length: 4 })
            .OrderBy(k => k.Get<float>("Position")).ToArray();
        if (keys.Length == 0)
            return;
        var a = keys.LastOrDefault(k => k.Get<float>("Position") <= t) ?? keys[0];
        var b = keys.FirstOrDefault(k => k.Get<float>("Position") >= t) ?? keys[^1];
        float start = a.Get<float>("Position");
        float weight = a == b ? 0 : (t - start) / (b.Get<float>("Position") - start);
        var first = Colours(a, "Gradient");
        var second = a == b ? first : Colours(b, "Gradient");
        for (int i = 0; i < ramp.Length; i++)
        {
            float h = (float)i / (ramp.Length - 1);
            float u = 1 - h * h;
            ramp[i] = new Vector4(Vector3.Lerp(Interpolate(first, u), Interpolate(second, u), weight) * intensity, 1);
        }
    }

    internal void Atmosphere(float hours, float exposure, Span<Vector4> values)
    {
        float t = DayCycle.Wrap(hours) / 24;
        values.Clear();
        if (fog is not null)
        {
            float F(string key) => Curve(fog, key, t);
            Vector4 Colour(string side) => new(Gradient(fog, "gradColor" + side, t) * F("curveColor" + side + "Intensity") * exposure, 0);
            values[0] = new(F("curveStart"), F("curveEnd"), F("curveStartOpacity"), F("curveEndOpacity"));
            values[1] = new(F("curveStartHeight"), F("curveEndHeight"), F("curveStartHeightOpacity"), F("curveEndHeightOpacity"));
            values[2] = Colour("SunSide");
            values[3] = Colour("Sides");
            values[4] = Colour("SunOppositeSide");
        }
        if (sky is not null)
        {
            float intensity = Curve(sky, "curveSkyDomeIntensity", t) * exposure;
            values[5] = new(Curve(sky, "curveSunSpriteIntensity", t) * exposure, Curve(sky, "curveMoonSpriteIntensity", t) * exposure, 0, 0);
            SkyRamp(sky, "kfgradSkyDomeColorSunSide", t, intensity, values[8..16]);
            SkyRamp(sky, "kfgradSkyDomeColorSunOppositeSide", t, intensity, values[16..24]);
        }
        if (clouds is not null)
        {
            values[6] = new(Gradient(clouds, "gradAmbientColor", t), Curve(clouds, "curveRingShapeIntensity", t) * exposure);
            values[7] = new(Gradient(clouds, "gradSubsurfaceBorderColor", t), Curve(clouds, "curvePlaneShapeIntensity", t) * exposure);
        }
    }

    internal Vector4 CityLights(float hours)
    {
        float t = DayCycle.Wrap(hours) / 24;
        return new(Curve(preset, "curveGlobalLightsIntensity0", t), Curve(preset, "curveGlobalLightsIntensity1", t),
            Curve(preset, "curveGlobalLightsIntensity2", t), Curve(preset, "curveGlobalLightsIntensity3", t));
    }

    private static IReadOnlyList<FcbObject> Knots(FcbObject preset, string name)
    {
        uint hash = NameHash.Compute(name);
        return preset.Children.FirstOrDefault(child => child.NameHash == hash)?.Children.FirstOrDefault()?.Children ?? [];
    }

    // A gradient's colour at t: its knots' colours (ABGR, red in the low byte, sRGB) interpolated in linear light.
    private static Vector3 Gradient(FcbObject preset, string name, float t) => Interpolate(Colours(preset, name), t);

    private static List<(float Position, Vector3 Colour)> Colours(FcbObject preset, string name)
    {
        var points = new List<(float Position, Vector3 Colour)>();
        foreach (FcbObject knot in Knots(preset, name))
            if (knot["Position"] is { Length: 4 } position && knot["Color"] is { Length: 4 } colour)
                points.Add((BinaryPrimitives.ReadSingleLittleEndian(position), Linear(BinaryPrimitives.ReadUInt32LittleEndian(colour))));
        points.Sort((a, b) => a.Position.CompareTo(b.Position));
        return points;
    }

    private static Vector3 Interpolate(List<(float Position, Vector3 Colour)> points, float t)
    {
        if (points.Count == 0)
            return Vector3.Zero;
        if (t <= points[0].Position)
            return points[0].Colour;
        for (int i = 1; i < points.Count; i++)
            if (t <= points[i].Position)
                return Vector3.Lerp(points[i - 1].Colour, points[i].Colour, (t - points[i - 1].Position) / MathF.Max(1e-6f, points[i].Position - points[i - 1].Position));
        return points[^1].Colour;
    }

    private static Vector3 Linear(uint abgr)
    {
        static float Channel(uint value)
        {
            float c = value / 255f;
            return c <= .04045f ? c / 12.92f : MathF.Pow((c + .055f) / 1.055f, 2.4f);
        }
        return new Vector3(Channel(abgr & 255), Channel((abgr >> 8) & 255), Channel((abgr >> 16) & 255));
    }

    // A curve's value at t: from one knot to the next later one, a cubic Bézier whose inner control points are the two
    // knots' handles; a split point is two knots at one time, the first holding the handle in, the second the one out.
    private static float Curve(FcbObject preset, string name, float t)
    {
        var knots = new List<Vector4>();
        foreach (FcbObject knot in Knots(preset, name))
            if (knot["Value"] is { Length: 16 } value)
                knots.Add(new Vector4(BinaryPrimitives.ReadSingleLittleEndian(value), BinaryPrimitives.ReadSingleLittleEndian(value.AsSpan(4)),
                    BinaryPrimitives.ReadSingleLittleEndian(value.AsSpan(8)), BinaryPrimitives.ReadSingleLittleEndian(value.AsSpan(12))));
        if (knots.Count == 0)
            return 0;
        if (t <= knots[0].X)
            return knots[0].Y;
        for (int i = 0; i + 1 < knots.Count; i++)
        {
            Vector4 a = knots[i], b = knots[i + 1];
            if (b.X <= a.X || t > b.X)
                continue;
            float x0 = a.X, x1 = a.X + a.Z, x2 = b.X + b.Z, x3 = b.X;
            float lo = 0, hi = 1;
            for (int step = 0; step < 32; step++)
            {
                float mid = (lo + hi) / 2;
                if (Bezier(x0, x1, x2, x3, mid) < t)
                    lo = mid;
                else
                    hi = mid;
            }
            return Bezier(a.Y, a.Y + a.W, b.Y + b.W, b.Y, (lo + hi) / 2);
        }
        return knots[^1].Y;
    }

    private static float Bezier(float a, float b, float c, float d, float s)
    {
        float u = 1 - s;
        return u * u * u * a + 3 * u * u * s * b + 3 * u * s * s * c + s * s * s * d;
    }
}
