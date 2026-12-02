using HikariHopper.Core;

namespace HikariHopper.Tests;

public sealed class GameWeatherWaterTests
{
    private const string Xml = """
        <CContentsOfWeatherXmlFile>
          <WeatherTypes>
            <Item>
              <Name>CLOUDS</Name>
              <WindMin value="0.5"/>
              <WindMax value="1.0"/>
              <RippleBumpiness value="0.6" />
            </Item>
            <Item>
              <Name>EXTRASUNNY</Name>
              <WindMin value="0.25"/>
              <WindMax value="1.0"/>
              <RippleBumpiness value="0.420000" />
              <RippleMinBumpiness value="0.250000" />
              <RippleMaxBumpiness value="0.500000" />
              <RippleBumpinessWindScale value="0.500000" />
              <OceanBumpiness value="0.250000" />
              <RippleSpeed value="20.000000" />
              <RippleVelocityTransfer value="0.450000" />
              <RippleDisturb value="0.050000" />
            </Item>
          </WeatherTypes>
        </CContentsOfWeatherXmlFile>
        """;

    [Fact]
    public void A_weather_s_ripples_are_as_bumpy_as_its_wind_makes_them_within_its_bounds()
    {
        GameWeatherWater clear = GameWeatherWater.Parse(Xml, "EXTRASUNNY")!;
        // Half way from the least wind to the most.
        Assert.Equal(.625f, clear.Wind, 5);
        // 0.42 towards 0.42 x 0.625 by the wind scale, a half.
        Assert.Equal(.420f + (.420f * .625f - .420f) * .5f, clear.Bumpiness, 5);
        Assert.Equal(.25f, clear.OceanBumpiness);
        // How its ripples are simulated.
        Assert.Equal((20f, .45f, .05f), (clear.RippleSpeed, clear.RippleVelocityTransfer, clear.RippleDisturb));
        Assert.Null(GameWeatherWater.Parse(Xml, "THUNDER"));
    }

    [Fact]
    public void The_ocean_swells_and_the_shore_s_waves_push_as_hard_as_the_wind_makes_them_within_their_bounds()
    {
        // Clear weather's: 3.56 towards 3.56 x 0.625 by 0.7 is under its least, 3; 1.8 towards 1.8 x 0.625 by 0.7, 1.3275.
        var clear = new GameWeatherWater(.25f, 1, .42f, .25f, .5f, .5f, .25f);
        Assert.Equal(3, clear.OceanWaveMult, 5);
        Assert.Equal(1.8f + (1.8f * .625f - 1.8f) * .7f, clear.ShoreWaveMult, 5);
        // A gale's past the most.
        var gale = clear with { WindMin = 1, WindMax = 1, OceanWaves = (30, 0, 3, 18, 2.72f, 17.1f) };
        Assert.Equal(18, gale.OceanWaveMult, 5);
    }

    [Fact]
    public void A_bumpiness_past_the_weather_s_bounds_is_kept_within_them()
    {
        var gusty = new GameWeatherWater(1, 1, .9f, .25f, .5f, 0, .25f);
        Assert.Equal(.5f, gusty.Bumpiness);
        var calm = new GameWeatherWater(0, 0, .1f, .25f, .5f, 1, .25f);
        Assert.Equal(.25f, calm.Bumpiness);
    }
}
