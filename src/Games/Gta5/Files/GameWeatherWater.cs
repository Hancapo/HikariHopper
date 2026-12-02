using System.Globalization;
using System.Xml;
namespace HikariHopper.Core;

/// <summary>
/// What a GTA V weather type sets of its water, as weather.xml has it: its wind, between the least and the most it
/// blows, the ripples' bumpiness and the ocean's static bumpiness it tunes the water with, and how its ripples are
/// simulated (how fast, how much of their velocity carries into their height, and how hard the noise pushes them).
/// </summary>
internal sealed record GameWeatherWater(float WindMin, float WindMax, float RippleBumpiness, float RippleMinBumpiness,
    float RippleMaxBumpiness, float RippleBumpinessWindScale, float OceanBumpiness, float RippleSpeed = 20,
    float RippleVelocityTransfer = .45f, float RippleDisturb = .05f)
{
    private static readonly (string Archive, string Path)[] Places =
        [("update/update.rpf", "common/data/levels/gta5/weather.xml"), ("common.rpf", "data/levels/gta5/weather.xml")];

    /// <summary>The wind the viewer takes: half way from the least to the most, where the game's wanders between them.</summary>
    public float Wind => WindMin + (WindMax - WindMin) * .5f;

    /// <summary>
    /// The ripples' bumpiness, as the game sets it by the wind: from the weather's bumpiness towards it scaled by the
    /// wind, by the wind scale, kept between the weather's least and most.
    /// </summary>
    public float Bumpiness => Math.Clamp(RippleBumpiness + (RippleBumpiness * Wind - RippleBumpiness) * RippleBumpinessWindScale,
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
                Value("RippleVelocityTransfer", .45f), Value("RippleDisturb", .05f));
        }
        return null;
    }
}
