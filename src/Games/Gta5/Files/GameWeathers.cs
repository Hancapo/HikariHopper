using System.Globalization;
using System.Xml;
using HikariHopper.Core;

namespace HikariHopper.Games.Gta5.Files;

/// <summary>A GTA V weather type, as weather.xml has it: its name, and the timecycle file it's lit with (w_rain.xml).</summary>
internal sealed record GameWeather(WorldWeather Weather, string Timecycle)
{
    private static readonly (string Archive, string Path)[] Places =
        [("update/update.rpf", "common/data/levels/gta5/weather.xml"), ("common.rpf", "data/levels/gta5/weather.xml")];

    // The game's own, by the names its players know them by, each with its icon.
    private static readonly Dictionary<string, (string Name, string Icon)> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["EXTRASUNNY"] = ("Extra Sunny", "sunny"), ["CLEAR"] = ("Clear", "clear"), ["CLOUDS"] = ("Clouds", "clouds"), ["SMOG"] = ("Smog", "smog"),
        ["FOGGY"] = ("Foggy", "fog"), ["OVERCAST"] = ("Overcast", "overcast"), ["RAIN"] = ("Rain", "rain"), ["THUNDER"] = ("Thunder", "thunder"),
        ["CLEARING"] = ("Clearing", "clearing"), ["NEUTRAL"] = ("Neutral", "neutral"), ["SNOW"] = ("Snow", "snow"), ["BLIZZARD"] = ("Blizzard", "blizzard"),
        ["SNOWLIGHT"] = ("Snowlight", "snowlight"), ["XMAS"] = ("Xmas", "xmas"), ["HALLOWEEN"] = ("Halloween", "halloween"),
        ["RAIN_HALLOWEEN"] = ("Rain Halloween", "halloween-rain"), ["SNOW_HALLOWEEN"] = ("Snow Halloween", "halloween-snow"),
    };

    /// <summary>The weathers of the GTA V game <paramref name="game"/>, in its order; none when its file can't be read.</summary>
    public static IReadOnlyList<GameWeather> Read(LoadedGame game)
    {
        try
        {
            return GameFiles.ReadText(game, Places) is { } xml ? Parse(xml) : [];
        }
        catch (Exception error) when (error is IOException or InvalidDataException or XmlException)
        {
            return [];
        }
    }

    /// <summary>The weathers in weather.xml's text. One a mod adds has its name as it's written, and an icon by what falls in it.</summary>
    internal static IReadOnlyList<GameWeather> Parse(string xml)
    {
        var document = new XmlDocument();
        document.LoadXml(xml);
        var weathers = new List<GameWeather>();
        foreach (XmlElement item in document.SelectNodes("//WeatherTypes/Item")!.OfType<XmlElement>())
        {
            if (item["Name"]?.InnerText.Trim() is not { Length: > 0 } id || item["TimeCycleFilename"]?.InnerText.Trim() is not { Length: > 0 } file
                || weathers.Any(known => string.Equals(known.Weather.Id, id, StringComparison.OrdinalIgnoreCase)))
                continue;
            var (name, icon) = Known.TryGetValue(id, out var own) ? own
                : (CultureInfo.InvariantCulture.TextInfo.ToTitleCase(id.Replace('_', ' ').ToLowerInvariant()),
                    item["Lightning"]?.GetAttribute("value") == "true" ? "thunder" : Some("Snow") ? "snow" : Some("Rain") ? "rain" : Some("Fog") ? "fog" : "clouds");
            weathers.Add(new GameWeather(new WorldWeather(id, name, icon), file.Split('/', '\\')[^1].ToLowerInvariant()));

            bool Some(string amount) => float.TryParse(item[amount]?.GetAttribute("value"), NumberStyles.Float, CultureInfo.InvariantCulture, out float value) && value > .1f;
        }
        return weathers;
    }
}
