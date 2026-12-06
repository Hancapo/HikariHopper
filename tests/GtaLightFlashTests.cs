using System.Numerics;
using System.Runtime.InteropServices;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;
using RedFury.World;

namespace HikariHopper.Tests;

// GTA V's light flashiness (GtaLightFlash): each kind's flashing by the game's clock, and the lights and coronas it reaches.
public sealed class GtaLightFlashTests
{
    private static float At(byte flashiness, uint milliseconds, Vector3 position = default) =>
        GtaLightFlash.Multiplier(flashiness, milliseconds, position);

    [Fact]
    public void The_games_random_numbers_come_out_as_its_own()
    {
        var random = new GameRandom(1);
        Assert.Equal(1558051496, random.NextInt());
        Assert.Equal(603362200, random.NextInt());
        Assert.Equal(.7342119216918945f, new GameRandom(1).NextFloat());
        Assert.Equal(.8461732864379883f, new GameRandom(12345).NextFloat());
        // Nought is reset as one.
        Assert.Equal(new GameRandom(1).NextInt() == new GameRandom(0).NextInt(), false);
    }

    [Theory]
    [InlineData(GtaLightFlash.Constant, 0, 1)]
    [InlineData(GtaLightFlash.Off, 512, 0)]
    [InlineData(GtaLightFlash.Unused, 512, 0)]
    [InlineData(GtaLightFlash.OnWhenRaining, 512, 0)]
    [InlineData(GtaLightFlash.Plane, 0, 0)]
    [InlineData(25, 512, 0)]
    [InlineData(GtaLightFlash.Alarm, 30, 1)]
    [InlineData(GtaLightFlash.Alarm, 100, 0)]
    [InlineData(GtaLightFlash.Alarm, 512 + 30, 1)]
    [InlineData(GtaLightFlash.OnceSecond, 0, 0)]
    [InlineData(GtaLightFlash.OnceSecond, 600, 1)]
    [InlineData(GtaLightFlash.Disco, 600, 1)]
    [InlineData(GtaLightFlash.TwiceSecond, 600, 0)]
    [InlineData(GtaLightFlash.TwiceSecond, 1100, 1)]
    [InlineData(GtaLightFlash.FiveSecond, 1100, 0)]
    [InlineData(GtaLightFlash.FiveSecond, 2100, 1)]
    [InlineData(GtaLightFlash.Strobe, 0, 1)]
    [InlineData(GtaLightFlash.Strobe, 33, 0)]
    [InlineData(GtaLightFlash.Strobe, 132, 1)]
    // Flickering: off only where both the frame's bits and the two-second steps are nought.
    [InlineData(GtaLightFlash.Random, 0, 0)]
    [InlineData(GtaLightFlash.Random, 33 * 32, 1)]
    [InlineData(GtaLightFlash.Random, 2048, 1)]
    [InlineData(GtaLightFlash.RandomOverrideIfWet, 0, 0)]
    [InlineData(GtaLightFlash.RandomFlashiness, 0, 0)]
    [InlineData(GtaLightFlash.RandomFlashiness, 33 * 64, 1)]
    public void Each_kind_is_on_when_the_game_has_it_on(byte flashiness, uint milliseconds, float expected) =>
        Assert.Equal(expected, At(flashiness, milliseconds));

    [Fact]
    public void Cycling_lights_fade_in_stay_fade_out_and_rest_a_third_apart_moved_along_by_where_they_are()
    {
        Assert.Equal(0, At(GtaLightFlash.Cycle1, 0));
        Assert.Equal(555 / 1111f, At(GtaLightFlash.Cycle1, 555), 4);
        Assert.Equal(1, At(GtaLightFlash.Cycle1, 2000));
        Assert.Equal(1 - 667 / 1111f, At(GtaLightFlash.Cycle1, 4000), 4);
        Assert.Equal(0, At(GtaLightFlash.Cycle1, 5000));
        Assert.Equal(1, At(GtaLightFlash.Cycle2, 0));
        Assert.Equal(0, At(GtaLightFlash.Cycle3, 0));
        // 10 m along x is 200 ms on, 10 along y 100.
        Assert.Equal(At(GtaLightFlash.Cycle1, 555), At(GtaLightFlash.Cycle1, 255, new Vector3(10, 10, 99)), 5);
    }

    [Fact]
    public void Candles_and_fires_flicker_together_and_electric_lights_each_on_their_own()
    {
        const uint Time = 33 * 1000 + 5;
        float candle = At(GtaLightFlash.Candle, Time);
        Assert.Equal(new GameRandom(1000).NextFloat() * .15f + .85f, candle, 6);
        Assert.Equal(candle, At(GtaLightFlash.Candle, Time, new Vector3(100, -40, 3)));
        Assert.Equal(new GameRandom(1000).NextFloat() * .5f + .5f, At(GtaLightFlash.Fire, Time), 6);
        var values = new HashSet<float>();
        for (uint i = 0; i < 200; i++)
        {
            float electric = At(GtaLightFlash.Electric, i * 33, new Vector3(i, 2, 3));
            Assert.InRange(electric, 1 - .012f * 31 - 1e-6f, 1);
            Assert.Equal(electric, At(GtaLightFlash.Electric, i * 33, new Vector3(i, 2, 3)));
            values.Add(electric);
            Assert.InRange(At(GtaLightFlash.Threshold, i * 33, new Vector3(i, 2, 3)), 0, 1);
            Assert.InRange(At(GtaLightFlash.Candle, i * 33), .85f, 1);
            Assert.InRange(At(GtaLightFlash.Fire, i * 33), .5f, 1);
        }
        Assert.True(values.Count > 10);
    }

    [Fact]
    public void A_gta_lights_flashiness_reaches_the_frame_which_leaves_it_out_while_its_off()
    {
        var definition = new WorldLightDefinition(Vector3.Zero, -Vector3.UnitZ, Vector3.UnitY, Vector3.One, 4, 10, 2, 1, -1, GtaLightRules.AlwaysOn, 0,
            20, 40, Vector3.Zero, Vector3.Zero, Flashiness: GtaLightFlash.OnceSecond);
        LocalLight light = WorldLightBinding.ToLocal(definition, Matrix4x4.CreateTranslation(0, 10, 0), new GtaLightValues(Vector4.Zero, 0, 0))!.Value;
        Assert.Equal(GtaLightFlash.OnceSecond, light.Flashiness);
        var frame = new LocalLightFrame();
        frame.Update([light], Vector3.Zero, Vector3.UnitY, .1f, 1, Vector3.Zero, 12, 0);
        Assert.Equal(0, frame.Count);
        frame.Update([light], Vector3.Zero, Vector3.UnitY, .1f, 1, Vector3.Zero, 12, 600);
        Assert.Equal(1, frame.Count);
        Assert.Equal(4, MemoryMarshal.Cast<byte, float>(frame.LightData)[4]);
        frame.Update([light with { Flashiness = GtaLightFlash.Candle }], Vector3.Zero, Vector3.UnitY, .1f, 1, Vector3.Zero, 12, 33 * 1000);
        Assert.Equal(4 * (new GameRandom(1000).NextFloat() * .15f + .85f), MemoryMarshal.Cast<byte, float>(frame.LightData)[4], 5);
    }

    [Fact]
    public void A_map_lights_corona_fades_and_flashes_with_its_light_and_a_lod_lights_stays_whole()
    {
        WorldLightDefinition light = new(Vector3.Zero, -Vector3.UnitZ, Vector3.UnitX, Vector3.One, 4, 10, 2, 1, -1, 0xF0003F | 1u << 26, 0,
            20, 40, Vector3.Zero, Vector3.Zero, Flashiness: GtaLightFlash.Strobe);
        GtaCoronaInstance corona = GtaCoronas.FromLight(new WorldCoronaLight(Vector3.One, -Vector3.UnitZ, light, new DrawableLightCorona(1, 1, 0), false),
            new GtaCoronaVisuals())!.Value;
        Assert.Equal(0xF0003Fu, corona.TimeFlags);
        Assert.Equal(GtaLightFlash.Strobe, corona.Flashiness);
        var lod = new GtaLodLights.Light(Vector3.Zero, 0xFFFFFFFF, -Vector3.UnitZ, 0xFFFFFF | 1u << 26, 0, 255, 1, 5, 1);
        GtaCoronaInstance lodCorona = GtaCoronas.FromLodLight(lod, 12)!.Value;
        GtaCoronaInstance[] coronas = [corona, lodCorona];
        var on = new float[2];
        GtaCoronas.LightMultipliers(coronas, 19 + 59.5f / 60, 0, on);
        Assert.Equal(.5f, on[0], 4);
        Assert.Equal(1, on[1]);
        GtaCoronas.LightMultipliers(coronas, 23, 33, on);
        Assert.Equal([0f, 1f], on);
        GtaCoronas.LightMultipliers(coronas, 12, 0, on);
        Assert.Equal([0f, 1f], on);
        Assert.Equal(GtaCoronaInstance.Bytes, Marshal.SizeOf<GtaCoronaInstance>());
    }
}
