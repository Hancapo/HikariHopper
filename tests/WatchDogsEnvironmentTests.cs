using HikariHopper.Games.WatchDogs;
using System.Numerics;
using DogsFury.Objects;
using HikariHopper.Rendering;

namespace HikariHopper.Tests;

/// <summary>A Watch Dogs environment lighting preset read at an hour, from a library made here.</summary>
public sealed class WatchDogsEnvironmentTests
{
    private static FcbObject Gradient(string name, params (float Position, uint Abgr)[] knots)
    {
        var gradient = new FcbObject(name);
        var list = new FcbObject("Knots");
        foreach (var (position, abgr) in knots)
        {
            var knot = new FcbObject("Knot");
            knot.Set("Position", position);
            knot.Set("Color", abgr);
            list.Children.Add(knot);
        }
        gradient.Children.Add(list);
        return gradient;
    }

    private static FcbObject Curve(string name, params Vector4[] knots)
    {
        var curve = new FcbObject(name);
        var list = new FcbObject("Knots");
        foreach (Vector4 value in knots)
        {
            var knot = new FcbObject("Knot");
            knot.Set("Value", value);
            list.Children.Add(knot);
        }
        curve.Children.Add(list);
        return curve;
    }

    private static Func<string, byte[]?> Library()
    {
        var preset = new FcbObject(0x72DE4948);
        preset.SetString("text_hidName", WatchDogsEnvironment.ClearPreset);
        // Red at midnight to white at noon, stored ABGR: red in the low byte.
        preset.Children.Add(Gradient("gradSunLightColor", (0, 0xFF0000FF), (.5f, 0xFFFFFFFF), (1, 0xFF0000FF)));
        // A straight line from 0 at midnight to 100 at noon (handles a third of the way along), and back down.
        preset.Children.Add(Curve("curveSunLightIntensity", new(0, 0, 1 / 6f, 100 / 3f), new(.5f, 100, -1 / 6f, -100 / 3f),
            new(.5f, 100, 1 / 6f, -100 / 3f), new(1, 0, -1 / 6f, 100 / 3f)));
        preset.Children.Add(Gradient("gradAmbientSkyColor", (0, 0xFFFFFFFF)));
        preset.Children.Add(Curve("curveAmbientSkyIntensity", new(0, 4, .1f, 0), new(1, 4, -.1f, 0)));
        preset.Children.Add(Curve("curveExposureValue", new(0, -2, .1f, 0), new(1, -2, -.1f, 0)));
        preset.Children.Add(Curve("curveGlobalLightsIntensity0", new(0, 1, .1f, 0), new(.5f, 0, -.1f, 0)));
        preset.Children.Add(Curve("curveGlobalLightsIntensity2", new Vector4(0, .25f, 0, 0)));
        var other = new FcbObject(0x72DE4948);
        other.SetString("text_hidName", "Interior.Lighting");
        var root = new FcbObject("lib");
        root.Children.Add(other);
        root.Children.Add(preset);
        byte[] bytes = new FcbFile(root).Write();
        return path => path == @"generated\databases\generic\environmentlighting.lib" ? bytes : null;
    }

    [Fact]
    public void Sky_colours_interpolate_across_both_time_and_elevation()
    {
        var lighting = Library();
        var sky = new FcbObject("sky");
        sky.SetString("text_hidName", "E3_2013.Clear_Sky");
        var ramp = new FcbObject("kfgradSkyDomeColorSunSide");
        var knots = new FcbObject("Knots");
        foreach (var (time, colour) in new[] { (0f, 0xFF0000FFu), (.5f, 0xFFFF0000u) })
        {
            var key = new FcbObject("Knot");
            key.Set("Position", time);
            key.Children.Add(Gradient("Gradient", (0, 0xFF000000), (1, colour)));
            knots.Children.Add(key);
        }
        ramp.Children.Add(knots);
        sky.Children.Add(ramp);
        sky.Children.Add(Curve("curveSkyDomeIntensity", new Vector4(0, 2, 0, 0)));
        var root = new FcbObject("lib");
        root.Children.Add(sky);
        byte[] bytes = new FcbFile(root).Write();
        var env = WatchDogsEnvironment.Read(path => path.EndsWith(@"\sky.lib", StringComparison.Ordinal) ? bytes : lighting(path))!;
        var values = new Vector4[24];
        env.Atmosphere(6, .5f, values);
        Assert.Equal(new Vector4(.5f, 0, .5f, 1), values[8]);
        Assert.Equal(new Vector4(0, 0, 0, 1), values[15]);
        Assert.Equal(Vector4.Zero, values[0]);
        Assert.Equal(new Vector4(1, 0, .25f, 0), env.CityLights(24));
        Assert.Equal(new Vector4(0, 0, .25f, 0), env.CityLights(12));
    }

    [Fact]
    public void The_clear_preset_is_read_at_an_hour()
    {
        WatchDogsEnvironment environment = WatchDogsEnvironment.Read(Library())!;
        Assert.Equal(WatchDogsEnvironment.ClearPreset, environment.Name);

        var noon = environment.At(12);
        // White at full intensity, in linear light.
        Assert.Equal(100, noon.SunFront.X, 2);
        Assert.Equal(100, noon.SunFront.Z, 2);
        // At six, half way along the line; the colour half way from red to white in linear light (sRGB 0x80ish blue
        // reads as the linear mean of 0 and 1, not 0.5 in sRGB).
        var six = environment.At(6);
        Assert.Equal(50, six.SunFront.X, 1);
        Assert.Equal(25, six.SunFront.Z, 1);
        Assert.Equal(new Vector3(4, 4, 4), noon.AmbientSky);
        Assert.Equal(.25f, noon.ExposureScale, 4);
        // Hours wrap around the day.
        Assert.Equal(environment.At(6).SunFront, environment.At(30).SunFront);
        Assert.Null(WatchDogsEnvironment.Read(Library(), "No.Such.Preset"));
        Assert.Null(WatchDogsEnvironment.Read(_ => null));
    }
}
