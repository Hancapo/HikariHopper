using System.Globalization;
using System.Xml;
using HikariHopper.Core;
namespace HikariHopper.Games.Gta5.Files;

/// <summary>
/// What a GTA V weather type sets of its water, as weather.xml has it: its wind, between the least and the most it
/// blows, the ripples' bumpiness and the ocean's static bumpiness it tunes the water with, and how its ripples are
/// simulated (how fast, how much of their velocity carries into their height, and how hard the noise pushes them).
/// </summary>
internal sealed record GameWeatherWater(float WindMin, float WindMax, float RippleBumpiness, float RippleMinBumpiness,
    float RippleMaxBumpiness, float RippleBumpinessWindScale, float OceanBumpiness, float RippleSpeed = 20,
    float RippleVelocityTransfer = .45f, float RippleDisturb = .05f)
{
    /// <summary>
    /// The ocean's swell (OceanWaveAmplitude, its wind scale, least and most), how much more the deep ocean far from the
    /// map swells (DeepOceanScale), and the least its noise pushes the water (OceanNoiseMinAmplitude).
    /// </summary>
    public (float Amplitude, float WindScale, float Min, float Max, float DeepScale, float NoiseMin) OceanWaves { get; init; } =
        (3.56f, .7f, 3, 18, 2.72f, 17.1f);

    /// <summary>How much foam the waves' crests raise (OceanFoamIntensity).</summary>
    public float OceanFoamIntensity { get; init; } = .14f;

    /// <summary>The waves water.xml's wave quads drive onto the shore (ShoreWaveAmplitude, its wind scale, least and most).</summary>
    public (float Amplitude, float WindScale, float Min, float Max) ShoreWaves { get; init; } = (1.8f, .7f, .2f, 1.5f);

    /// <summary>How strongly the ocean swells for the wind, as the game sets it, before the deep ocean's scale.</summary>
    public float OceanWaveMult => Clamp(OceanWaves.Amplitude + (OceanWaves.Amplitude * Wind - OceanWaves.Amplitude) * OceanWaves.WindScale,
        OceanWaves.Min, OceanWaves.Max);

    /// <summary>How strongly the shore's waves push for the wind, as the game sets it.</summary>
    public float ShoreWaveMult => Clamp(ShoreWaves.Amplitude + (ShoreWaves.Amplitude * Wind - ShoreWaves.Amplitude) * ShoreWaves.WindScale,
        ShoreWaves.Min, ShoreWaves.Max);

    // The game's: kept under the most even where the least is over it, as rain's shore waves have them (2 to 1.5).
    private static float Clamp(float value, float least, float most) => MathF.Min(MathF.Max(value, least), most);

    private static readonly (string Archive, string Path)[] Places =
        [("update/update.rpf", "common/data/levels/gta5/weather.xml"), ("common.rpf", "data/levels/gta5/weather.xml")];

    /// <summary>The wind the viewer takes: half way from the least to the most, where the game's wanders between them.</summary>
    public float Wind => WindMin + (WindMax - WindMin) * .5f;

    /// <summary>
    /// The ripples' bumpiness, as the game sets it by the wind: from the weather's bumpiness towards it scaled by the
    /// wind, by the wind scale, kept between the weather's least and most.
    /// </summary>
    public float Bumpiness => Clamp(RippleBumpiness + (RippleBumpiness * Wind - RippleBumpiness) * RippleBumpinessWindScale,
        RippleMinBumpiness, RippleMaxBumpiness);

    /// <summary>A weather type's water from the game's weather.xml; null when it can't be read or has no such type.</summary>
    public static GameWeatherWater? Read(LoadedGame game, string type = "EXTRASUNNY")
    {
        try
        {
            return GameFiles.ReadText(game, Places) is { } xml ? Parse(xml, type) : null;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or XmlException)
        {
            return null;
        }
    }

    /// <summary>A weather type's water from weather.xml's text; null without that type.</summary>
    internal static GameWeatherWater? Parse(string xml, string type)
    {
        var document = new XmlDocument();
        document.LoadXml(xml);
        foreach (XmlElement item in document.SelectNodes("//WeatherTypes/Item")!.OfType<XmlElement>())
        {
            if (!string.Equals(item["Name"]?.InnerText.Trim(), type, StringComparison.OrdinalIgnoreCase))
                continue;
            float Value(string name, float fallback) =>
                item[name]?.GetAttribute("value") is { Length: > 0 } text && float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value)
                    ? value : fallback;
            return new GameWeatherWater(Value("WindMin", 0), Value("WindMax", 0), Value("RippleBumpiness", .356f), Value("RippleMinBumpiness", 0),
                Value("RippleMaxBumpiness", 1), Value("RippleBumpinessWindScale", 0), Value("OceanBumpiness", .25f), Value("RippleSpeed", 20),
                Value("RippleVelocityTransfer", .45f), Value("RippleDisturb", .05f))
            {
                OceanWaves = (Value("OceanWaveAmplitude", 3.56f), Value("OceanWaveWindScale", .7f), Value("OceanWaveMinAmplitude", 3),
                    Value("OceanWaveMaxAmplitude", 18), Value("DeepOceanScale", 2.72f), Value("OceanNoiseMinAmplitude", 17.1f)),
                ShoreWaves = (Value("ShoreWaveAmplitude", 1.8f), Value("ShoreWaveWindScale", .7f), Value("ShoreWaveMinAmplitude", .2f),
                    Value("ShoreWaveMaxAmplitude", 1.5f)),
                OceanFoamIntensity = Value("OceanFoamIntensity", .14f),
            };
        }
        return null;
    }
}
