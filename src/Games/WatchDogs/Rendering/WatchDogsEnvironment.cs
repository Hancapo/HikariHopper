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

    private const string LibraryPath = @"generated\databases\generic\environmentlighting.lib";

    private readonly FcbObject preset;

    private WatchDogsEnvironment(FcbObject preset, string name)
    {
        this.preset = preset;
        Name = name;
    }

    public string Name { get; }

    /// <summary>The light at <paramref name="hours"/> (0 to 24).</summary>
    public readonly record struct Sample(Vector3 SunFront, Vector3 AmbientSky, Vector3 AmbientGround, float ExposureValue, float ShadowContribution)
    {
        /// <summary>ExposureScale, which the deferred lighting multiplies its output by.</summary>
        public float ExposureScale => MathF.Pow(2, ExposureValue);
    }

    /// <summary>The preset <paramref name="name"/> from the game's library, or null when the game has neither.</summary>
    public static WatchDogsEnvironment? Read(Func<string, byte[]?>? files, string name = ClearPreset)
    {
        if (files?.Invoke(LibraryPath) is not { } bytes)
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
                return new WatchDogsEnvironment(candidate, name);
        return null;
    }

    public Sample At(float hours)
    {
        float t = (((hours % 24) + 24) % 24) / 24;
        Vector3 Light(string gradient, string curve) => Gradient(gradient, t) * Curve(curve, t);
        return new Sample(
            Light("gradSunLightColor", "curveSunLightIntensity"),
            Light("gradAmbientSkyColor", "curveAmbientSkyIntensity"),
            Light("gradAmbientGroundColor", "curveAmbientGroundIntensity"),
            Curve("curveExposureValue", t),
            Curve("curveWorldShadowContribution", t));
    }

    private IReadOnlyList<FcbObject> Knots(string name)
    {
        uint hash = NameHash.Compute(name);
        return preset.Children.FirstOrDefault(child => child.NameHash == hash)?.Children.FirstOrDefault()?.Children ?? [];
    }

    // A gradient's colour at t: its knots' colours (ABGR, red in the low byte, sRGB) interpolated in linear light.
    private Vector3 Gradient(string name, float t)
    {
        var points = new List<(float Position, Vector3 Colour)>();
        foreach (FcbObject knot in Knots(name))
            if (knot["Position"] is { Length: 4 } position && knot["Color"] is { Length: 4 } colour)
                points.Add((BinaryPrimitives.ReadSingleLittleEndian(position), Linear(BinaryPrimitives.ReadUInt32LittleEndian(colour))));
        if (points.Count == 0)
            return Vector3.Zero;
        points.Sort((a, b) => a.Position.CompareTo(b.Position));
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
    private float Curve(string name, float t)
    {
        var knots = new List<Vector4>();
        foreach (FcbObject knot in Knots(name))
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
