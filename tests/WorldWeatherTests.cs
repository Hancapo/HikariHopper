using CommonFury.Hashing;
using HikariHopper.Core;
using HikariHopper.Games.Gta5.Files;
using HikariHopper.Games.Gta5.Rendering;
using HikariHopper.Rendering;
using HikariHopper.Views.Controls;

namespace HikariHopper.Tests;

/// <summary>The weathers GTA V's world can be shown in, as weather.xml lists them, and the light of each.</summary>
[Collection(ExplorerCollection.Name)]
public sealed class WorldWeatherTests
{
    private static string Item(string name, string extra = "") =>
        $"<Item><Name>{name}</Name>{extra}<TimeCycleFilename>COMMON:/DATA/TIMECYCLE/W_{name}.XML</TimeCycleFilename></Item>";

    [Fact]
    public void The_games_weathers_are_listed_in_its_order_each_with_a_picture()
    {
        string[] own = ["EXTRASUNNY", "CLEAR", "CLOUDS", "SMOG", "FOGGY", "OVERCAST", "RAIN", "THUNDER", "CLEARING", "NEUTRAL", "SNOW", "BLIZZARD",
            "SNOWLIGHT", "XMAS", "HALLOWEEN", "RAIN_HALLOWEEN", "SNOW_HALLOWEEN"];
        string mods = Item("ACID_RAIN", "<Rain value=\"1.0\"/><Lightning value=\"false\"/>") + Item("hail_storm", "<Rain value=\"1.0\"/><Lightning value=\"true\"/>") + Item("RAIN")
            + "<Item><Name>UNLIT</Name></Item>";
        IReadOnlyList<GameWeather> weathers = GameWeather.Parse($"<Contents><WeatherGpuFx>{Item("RAINSTORM_DROP")}</WeatherGpuFx><WeatherTypes>{string.Concat(own.Select(name => Item(name)))}{mods}</WeatherTypes></Contents>");
        Assert.Equal([.. own, "ACID_RAIN", "hail_storm"], weathers.Select(weather => weather.Weather.Id));
        Assert.Equal(("Extra Sunny", "w_extrasunny.xml"), (weathers[0].Weather.Name, weathers[0].Timecycle));
        Assert.All(weathers, weather => Assert.True(WeatherIcon.Has(weather.Weather.Icon), weather.Weather.Id));
        Assert.Equal(own.Length, weathers.Take(own.Length).Select(weather => weather.Weather.Icon).Distinct().Count());
        // A mod's own: named as it's written, with a picture of what falls in it.
        Assert.Equal([("Acid Rain", "rain"), ("Hail Storm", "thunder")], weathers.Skip(own.Length).Select(weather => (weather.Weather.Name, weather.Weather.Icon)));
    }

    private static Dictionary<string, float[]> Field(float value) => new() { ["postfx_exposure"] = [.. Enumerable.Repeat(value, 13)] };

    [Fact]
    public void A_weather_lights_only_where_its_placed_and_its_regions_and_modifiers_go_over_it()
    {
        try
        {
            GtaTimecycle.Use(GameTimecycle.From(Field(4), [], ("URBAN", Field(8))));
            var rain = new TimecycleWeather(Field(1), Field(2));
            var frame = new TimecycleFrame();
            var place = new TimecyclePlace { Weather = rain };
            Assert.False(place.IsGlobal);
            float At() => Timecycle.Resolve(12, place, frame).Get("postfx_exposure");
            Assert.Equal(1, At());
            place.Region = 1;
            Assert.Equal(2, At());
            place.Modifiers.Add((new TimecycleModifier(0, 0, new Dictionary<string, (float, float)> { ["postfx_exposure"] = (6, 0) }), 1));
            Assert.Equal(6, At());
            // Another view, in no weather of its own, is lit as before.
            Assert.Equal(4, Timecycle.Sample(12).Get("postfx_exposure"));

            var copy = new TimecyclePlace();
            Assert.False(copy.Matches(place));
            copy.CopyFrom(place);
            Assert.True(copy.Matches(place));
            copy.Weather = null;
            Assert.False(copy.Matches(place));
            // The sky's reflections are drawn again for it.
            Assert.Equal(1, copy.Distance(place));
            place.Clear();
            Assert.True(place.IsGlobal);
        }
        finally
        {
            GtaTimecycle.Use(null);
        }
    }

    [Fact]
    public void Rains_shore_waves_whose_least_is_over_their_most_are_kept_at_the_most()
    {
        var rain = new GameWeatherWater(.4f, 1, .42f, .25f, .5f, .5f, .25f) { ShoreWaves = (1.8f, .7f, 2, 1.5f) };
        Assert.Equal(1.5f, rain.ShoreWaveMult);
    }
}
