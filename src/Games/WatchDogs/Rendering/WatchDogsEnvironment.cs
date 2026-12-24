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
    private readonly FcbObject? sky, fog, clouds, bloom;

    private WatchDogsEnvironment(FcbObject preset, string name, Func<string, byte[]?> files)
    {
        this.preset = preset;
        Name = name;
        sky = ReadPreset(files, "sky", "E3_2013.Clear_Sky");
        fog = ReadPreset(files, "environmentfog", "E3_2013.Clear_Fog");
        // The first of the recipes Clear picks its clouds from.
        clouds = ReadPreset(files, "clouds", "CloudGeneric_01.CloudGeneric_01.Cumulonimbus_02");
        bloom = ReadPreset(files, "bloom", "E3_2013.Clear_Bloom");
        CloudSteps = ReadClouds(clouds);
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

    /// <summary>What the world's light probes are lit with at an hour, by the sun or the moon, whichever is the key light.</summary>
    internal WatchDogsProbeLight ProbesAt(float hours, Vector3 sun, Vector3 moon, bool bySun, Vector3 keyLight)
    {
        float t = DayCycle.Wrap(hours) / 24;
        static Vector3 White(float at) => Vector3.One;
        var dome = new WatchDogsProbeLight.Dome((sky is null ? null : SkyGradient(sky, "kfgradSkyDomeColorSunSide", t)) ?? White,
            (sky is null ? null : SkyGradient(sky, "kfgradSkyDomeColorSunOppositeSide", t)) ?? White,
            sky is null ? 0 : Curve(sky, "curveSkyDomeIntensity", t));
        var multipliers = new WatchDogsProbeLight.Multipliers(Curve(preset, "curveProbeSkyBounceMultiplier", t),
            Curve(preset, "curveProbeSkyDirectMultiplier", t), Curve(preset, "curveProbeSunBounceMultiplier", t),
            Curve(preset, "curveProbeSkySaturation", t), Curve(preset, "curveProbeScale", t),
            Curve(preset, "curveProbeLocalLightsMultiplier", t), Curve(preset, "curveProbeBackgroundAmbientStrength", t));
        return WatchDogsProbeLight.At(dome, multipliers, sun, moon, At(hours).Moon, bySun ? sun : moon, keyLight);
    }

    /// <summary>How much of the occlusion in a model's vertices darkens it, the probes having the rest.</summary>
    internal float VertexOcclusion(float hours) =>
        Child(preset, "AmbientOcclusion") is { } occlusion ? Curve(occlusion, "curveVertexAOMultiply", DayCycle.Wrap(hours) / 24) : 1;

    /// <summary>How the preset's AutoExposure exposes an hour: the luminance it aims for, the exposures it may take (in
    /// stops) and how fast it takes them.</summary>
    internal readonly record struct AutoExposure(float Target, float Minimum, float Maximum, float Speed);

    internal AutoExposure ExposureAt(float hours)
    {
        float t = DayCycle.Wrap(hours) / 24;
        return Child(preset, "AutoExposure") is { } node
            ? new(Curve(node, "curveTargetLuminance", t), Curve(node, "curveMinimumExposureValue", t),
                Curve(node, "curveMaximumExposureValue", t), Curve(node, "curveSpeed", t))
            : new(.18f, 0, 0, 1);
    }

    /// <summary>The luminance the preset's tone map shows as white (fExposedWhitePoint).</summary>
    internal float WhitePoint => preset["fExposedWhitePoint"] is { Length: 4 } white ? BinaryPrimitives.ReadSingleLittleEndian(white) : 4;

    /// <summary>The bloom's luminance threshold and intensity at an hour.</summary>
    internal (float Threshold, float Intensity) BloomAt(float hours)
    {
        float t = DayCycle.Wrap(hours) / 24;
        return bloom is null ? (2, 0) : (Curve(bloom, "curveLuminanceThreshold", t), Curve(bloom, "curveIntensity", t));
    }

    /// <summary>atmosphere.wgsl's fog, sky and clouds: its vectors from fog_density to the end of sky_opposite.</summary>
    internal const int AtmosphereVectors = 12 + 2 * SkySteps;
    private const int SkySteps = 16;

    internal void Atmosphere(float hours, float exposure, Span<Vector4> values)
    {
        float hour = DayCycle.Wrap(hours), t = hour / 24;
        values.Clear();
        // The exponential height fog the PC draws with. Its curves are keyed in hours, its colour like the rest by day.
        if (fog is not null && Child(fog, "FogNextGen") is { } next && Child(next, "FogBottom") is { } bottom && Child(next, "FogTop") is { } top)
        {
            float Scalar(FcbObject node, string name, float fallback) =>
                node[name] is { Length: 4 } value ? BinaryPrimitives.ReadSingleLittleEndian(value) : fallback;
            values[0] = new(Curve(bottom, "curveDensity", hour), Curve(top, "curveDensity", hour),
                Curve(bottom, "curveHeightFalloff", hour), Curve(top, "curveHeightFalloff", hour));
            values[1] = new(Scalar(bottom, "fHeightBase", 0), Scalar(top, "fHeightBase", 0), Curve(next, "curveFogMax", hour), Scalar(next, "fGamma", 1));
            values[2] = new(Gradient(next, "gradColor", t), 0);
        }
        if (sky is not null)
        {
            float intensity = Curve(sky, "curveSkyDomeIntensity", t) * exposure;
            values[3] = new(Curve(sky, "curveSunSpriteIntensity", t) * exposure, Curve(sky, "curveMoonSpriteIntensity", t) * exposure, 0, 0);
            SkyRamp(sky, "kfgradSkyDomeColorSunSide", t, intensity, values.Slice(12, SkySteps));
            SkyRamp(sky, "kfgradSkyDomeColorSunOppositeSide", t, intensity, values.Slice(12 + SkySteps, SkySteps));
        }
        if (clouds is not null && CloudsAt(hour) is { } step)
        {
            values[4] = new(Gradient(clouds, "gradAmbientColor", t), Curve(clouds, "curvePlaneShapeIntensity", t) * exposure);
            values[5] = new(Gradient(clouds, "gradSubsurfaceLowerLayerColor", t), Curve(clouds, "curveRingShapeIntensity", t) * exposure);
            values[6] = new(Gradient(clouds, "gradSubsurfaceUpperLayerColor", t), step.Plane.SubsurfacePower);
            values[7] = new(Gradient(clouds, "gradSubsurfaceBorderColor", t), step.Ring.SubsurfacePower);
            values[8] = new(step.Plane.Lower.Tiling, step.Plane.Upper.Tiling, step.Plane.Lower.Speed, step.Plane.Upper.Speed);
            values[9] = new(step.Ring.Lower.Tiling, step.Ring.Upper.Tiling, step.Ring.Lower.Speed, step.Ring.Upper.Speed);
            values[10] = new(step.Plane.VerticalScale, step.Plane.VerticalOffset, step.Ring.VerticalScale, step.Ring.VerticalOffset);
            float start = clouds["fCrossFadeStart"] is { Length: 4 } from ? BinaryPrimitives.ReadSingleLittleEndian(from) : 0;
            float end = clouds["fCrossFadeEnd"] is { Length: 4 } to ? BinaryPrimitives.ReadSingleLittleEndian(to) : 1;
            values[11] = new(start, 1 / MathF.Max(end - start, .001f), 0, 0);
        }
    }

    // A sky gradient is keyed by hour, then by the angle down from straight up. Sampled more densely at the horizon,
    // where the colours change over just a few degrees.
    private static void SkyRamp(FcbObject sky, string name, float t, float intensity, Span<Vector4> ramp)
    {
        if (SkyGradient(sky, name, t) is not { } colour)
            return;
        for (int i = 0; i < ramp.Length; i++)
        {
            float h = (float)i / (ramp.Length - 1);
            ramp[i] = new Vector4(colour(1 - h * h) * intensity, 1);
        }
    }

    // The gradient at an hour, from 0 straight up to 1 at the horizon.
    private static Func<float, Vector3>? SkyGradient(FcbObject sky, string name, float t)
    {
        var keys = Knots(sky, name).Where(k => k["Position"] is { Length: 4 })
            .OrderBy(k => k.Get<float>("Position")).ToArray();
        if (keys.Length == 0)
            return null;
        var a = keys.LastOrDefault(k => k.Get<float>("Position") <= t) ?? keys[0];
        var b = keys.FirstOrDefault(k => k.Get<float>("Position") >= t) ?? keys[^1];
        float start = a.Get<float>("Position");
        float weight = a == b ? 0 : (t - start) / (b.Get<float>("Position") - start);
        var first = Colours(a, "Gradient");
        var second = a == b ? first : Colours(b, "Gradient");
        return at => Vector3.Lerp(Interpolate(first, at), Interpolate(second, at), weight);
    }

    internal readonly record struct CloudLayer(string Texture, float Tiling, float Speed);
    internal readonly record struct CloudShape(CloudLayer Lower, CloudLayer Upper, float SubsurfacePower, float VerticalScale, float VerticalOffset);
    /// <summary>The clouds from <see cref="Hour"/> on: a shallow dome of them overhead and a ring round the horizon.</summary>
    internal sealed record CloudStep(int Hour, CloudShape Plane, CloudShape Ring);

    internal IReadOnlyList<CloudStep> CloudSteps { get; }

    /// <summary>The clouds at an hour: the last step's until the first starts, as the game wraps them round the day.</summary>
    internal CloudStep? CloudsAt(float hours) =>
        CloudSteps.LastOrDefault(step => step.Hour <= DayCycle.Wrap(hours)) ?? CloudSteps.LastOrDefault();

    private static IReadOnlyList<CloudStep> ReadClouds(FcbObject? clouds)
    {
        if (clouds is null || Child(clouds, "TimeOfDaySteps") is not { } steps)
            return [];
        CloudLayer Layer(FcbObject? shape, string name)
        {
            if (shape is null || Child(shape, name) is not { } layer)
                return new("", 1, 0);
            string path = layer["text_fileAlbedo"] is { Length: > 1 } text ? Encoding.ASCII.GetString(text, 0, text.Length - 1) : "";
            return new(path, layer["vector2Tiling"] is { Length: 8 } ? layer.Get<Vector2>("vector2Tiling").X : 1,
                layer["fSpeed"] is { Length: 4 } ? layer.Get<float>("fSpeed") : 0);
        }
        CloudShape Shape(FcbObject step, string name)
        {
            FcbObject? shape = Child(step, name);
            if (shape?["bEnabled"] is [0, ..])
                shape = null;
            float Scalar(string field, float fallback) => shape?[field] is { Length: 4 } ? shape.Get<float>(field) : fallback;
            return new(Layer(shape, "LowerLayer"), Layer(shape, "UpperLayer"), Scalar("fSubsurfacePower", 1),
                Scalar("fVerticalScale", 1), Scalar("fVerticalOffset", 0));
        }
        return [.. steps.Children.Where(step => step["iHour"] is { Length: > 0 })
            .Select(step => new CloudStep(step["iHour"]![0], Shape(step, "PlaneShape"), Shape(step, "RingShape"))).OrderBy(step => step.Hour)];
    }

    private static FcbObject? Child(FcbObject parent, string name)
    {
        uint hash = NameHash.Compute(name);
        return parent.Children.FirstOrDefault(child => child.NameHash == hash);
    }

    internal Vector4 CityLights(float hours)
    {
        float t = DayCycle.Wrap(hours) / 24;
        return new(Curve(preset, "curveGlobalLightsIntensity0", t), Curve(preset, "curveGlobalLightsIntensity1", t),
            Curve(preset, "curveGlobalLightsIntensity2", t), Curve(preset, "curveGlobalLightsIntensity3", t));
    }

    private static IReadOnlyList<FcbObject> Knots(FcbObject preset, string name)
    {
        return Child(preset, name)?.Children.FirstOrDefault()?.Children ?? [];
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
