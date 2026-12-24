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
        var values = new Vector4[WatchDogsEnvironment.AtmosphereVectors];
        env.Atmosphere(6, .5f, values);
        // From the horizon up to straight overhead.
        Assert.Equal(new Vector4(.5f, 0, .5f, 1), values[12]);
        Assert.Equal(new Vector4(0, 0, 0, 1), values[27]);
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

    private static FcbObject Node(string name, params FcbObject[] children)
    {
        var node = new FcbObject(name);
        node.Children.AddRange(children);
        return node;
    }

    private static byte[] LibraryOf(string name, params FcbObject[] children)
    {
        var preset = Node("preset", children);
        preset.SetString("text_hidName", name);
        return new FcbFile(Node("lib", preset)).Write();
    }

    [Fact]
    public void Fog_curves_are_keyed_in_hours()
    {
        FcbObject Layer(string name, float height, float noon)
        {
            var layer = Node(name, Curve("curveDensity", new(0, 0, 4, noon / 3), new(12, noon, -4, -noon / 3)), Curve("curveHeightFalloff", new Vector4(0, .5f, 0, 0)));
            layer.Set("fHeightBase", height);
            return layer;
        }
        var fog = Node("FogNextGen", Layer("FogBottom", 80, 2), Layer("FogTop", 500, 4), Gradient("gradColor", (0, 0xFFFFFFFF)), Curve("curveFogMax", new Vector4(0, .4f, 0, 0)));
        fog.Set("fGamma", 2f);
        byte[] bytes = LibraryOf("E3_2013.Clear_Fog", fog);
        Func<string, byte[]?> lighting = Library();
        var environment = WatchDogsEnvironment.Read(path => path.EndsWith("environmentfog.lib", StringComparison.Ordinal) ? bytes : lighting(path))!;
        var values = new Vector4[WatchDogsEnvironment.AtmosphereVectors];
        environment.Atmosphere(6, 1, values);
        Assert.Equal(1, values[0].X, 3);
        Assert.Equal(2, values[0].Y, 3);
        Assert.Equal(new Vector2(.5f), new Vector2(values[0].Z, values[0].W));
        Assert.Equal(new Vector4(80, 500, .4f, 2), values[1]);
        Assert.Equal(new Vector4(1, 1, 1, 0), values[2]);
    }

    [Fact]
    public void Clouds_follow_the_hours_steps_round_the_day()
    {
        FcbObject Shape(string name, string texture)
        {
            var lower = new FcbObject("LowerLayer");
            lower.SetString("text_fileAlbedo", texture);
            lower.Set("vector2Tiling", new Vector2(5, 5));
            lower.Set("fSpeed", -.05f);
            var shape = Node(name, lower);
            shape.Set("fVerticalScale", 2f);
            return shape;
        }
        FcbObject Step(byte hour)
        {
            var step = Node("Step", Shape("PlaneShape", $"plane{hour}.xbt"), Shape("RingShape", $"ring{hour}.xbt"));
            step.Fields[DogsFury.Hashing.NameHash.Compute("iHour")] = [hour];
            return step;
        }
        byte[] bytes = LibraryOf("CloudGeneric_01.CloudGeneric_01.Cumulonimbus_02", Node("TimeOfDaySteps", Step(13), Step(7)));
        Func<string, byte[]?> lighting = Library();
        var environment = WatchDogsEnvironment.Read(path => path.EndsWith("clouds.lib", StringComparison.Ordinal) ? bytes : lighting(path))!;
        Assert.Equal([7, 13], environment.CloudSteps.Select(step => step.Hour));
        Assert.Equal(7, environment.CloudsAt(12.9f)!.Hour);
        Assert.Equal(13, environment.CloudsAt(23)!.Hour);
        // Before the first step, the day before's last still holds.
        Assert.Equal(13, environment.CloudsAt(3)!.Hour);
        var plane = environment.CloudsAt(8)!.Plane;
        Assert.Equal(new("plane7.xbt", 5, -.05f), plane.Lower);
        Assert.Equal("", plane.Upper.Texture);
        Assert.Equal(2, plane.VerticalScale);
        Assert.Null(WatchDogsEnvironment.Read(lighting)!.CloudsAt(12));
    }

    [Fact]
    public void The_skys_light_comes_from_above_and_from_the_suns_side()
    {
        var dome = new WatchDogsProbeLight.Dome(_ => new(.2f, .4f, .8f), _ => new(.2f, .4f, .8f), 10);
        Vector4[] overhead = WatchDogsProbeLight.Sky(dome, .3f, Vector3.UnitZ);
        // Constant, y, z, x: the same all round under an overhead sun, more from above, a little blue.
        Assert.All(overhead, colour => Assert.True(colour.X > 0 && colour.Z > 0 && MathF.Abs(colour.Y) < 1e-3f * colour.X && MathF.Abs(colour.W) < 1e-3f * colour.X));
        Assert.True(overhead[2].X > overhead[0].X);
        Vector4[] east = WatchDogsProbeLight.Sky(dome, .3f, Vector3.Normalize(new(1, 0, 1)));
        Assert.True(east[0].W > 0 && MathF.Abs(east[0].Y) < 1e-3f * east[0].X);
        // No hue left at all without the saturation.
        Vector4[] grey = WatchDogsProbeLight.Sky(dome, 0, Vector3.UnitZ);
        Assert.Equal(grey[0].X, grey[2].X, 4);
    }

    [Theory]
    [InlineData(10, 10, true, 996, 996)]
    [InlineData(-1, 130, true, 994, 998)]
    [InlineData(10, 10, false, 984, 984)]
    [InlineData(-300, 260, false, 976, 988)]
    public void Probe_windows_keep_the_camera_in_the_middle(float x, float y, bool fine, int cornerX, int cornerY)
    {
        var corner = WatchDogsLightProbes.Corner(new(x, y, 0), fine);
        Assert.Equal((cornerX, cornerY), (corner.X, corner.Y));
        float middle = corner.Size * (fine ? 2 : 4);
        Assert.InRange(x - corner.Corner.X, middle, middle + corner.Size);
        Assert.InRange(y - corner.Corner.Y, middle, middle + corner.Size);
    }

    // A volume of the probe the engine makes up for the open comes out as that probe does: the GPU's relighting and the
    // CPU's are the same.
    [Fact]
    public void Probes_are_relit_as_the_engine_lights_one()
    {
        const int Count = 24 * 24 * 20;
        var file = new byte[8 + 128 + Count * 64];
        void Words(int at, params ushort[] words) => System.Runtime.InteropServices.MemoryMarshal.AsBytes(words.AsSpan()).CopyTo(file.AsSpan(at));
        void Floats(int at, params float[] numbers) => System.Runtime.InteropServices.MemoryMarshal.AsBytes(numbers.AsSpan()).CopyTo(file.AsSpan(at));
        BitConverter.TryWriteBytes(file, DogsFury.Worlds.LightProbeFile.Magic);
        Words(4, 0x209, 1);
        Floats(8, 64, 64, 70, 128, 128, 150);
        Words(8 + 24, 24, 24, 20, 3);
        Floats(8 + 32, 1.6f, 3.5f);
        BitConverter.TryWriteBytes(file.AsSpan(8 + 120), 128);
        BitConverter.TryWriteBytes(file.AsSpan(8 + 124), Count * 64);
        for (int i = 0; i < Count; i++)
        {
            int at = 8 + 128 + i * 64;
            Words(at, 4, 0, 4, 0, 0, 0, 0, 0, 4, 0, 4, 0, 13, 0, 15, 0);
            Words(at + 56, (ushort)MathF.Round(.791f * 32767), (ushort)MathF.Round(.791f * 32767), (ushort)MathF.Round(.796f * 32767), 0);
        }
        var dome = new WatchDogsProbeLight.Dome(_ => new(.2f, .4f, .8f), _ => new(.4f, .4f, .5f), 20);
        var sun = Vector3.Normalize(new(.3f, .5f, .9f));
        var light = WatchDogsProbeLight.At(dome, new(1, .6f, 24, .3f, .2f, 1, 1), sun, -sun, new(.1f), sun, new(100, 90, 80));
        Assert.All(light.Elsewhere, colour => Assert.True(colour.X > 0 && colour.Y > 0 && colour.Z > 0));

        var gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            using var renderer = new ViewportRenderer(gpu);
            using var probes = new WatchDogsLightProbes(renderer, path => path.EndsWith("lightprobes_hi_1000_1000.lipr.bin", StringComparison.Ordinal) ? file : null);
            var shown = gpu.Device.CreateBuffer(new() { Size = WatchDogsLightProbes.Bytes, Usage = HikariHopper.Gpu.BufferUsage.Uniform | HikariHopper.Gpu.BufferUsage.CopyDst });
            var clock = System.Diagnostics.Stopwatch.StartNew();
            do
            {
                var encoder = gpu.Device.CreateCommandEncoder();
                probes.Update(encoder, new(10, 10, 72), light, shown);
                gpu.Queue.Submit(encoder.Finish());
                Thread.Sleep(1);
            }
            while (probes.Busy && clock.Elapsed < TimeSpan.FromSeconds(20));
            Assert.False(probes.Busy);
            Vector4[] texels = [.. Enumerable.Range(0, 3).Select(atlas => probes.Texel(atlas, 5, 6, 7))];
            for (int i = 0; i < 3; i++)
                for (int c = 0; c < 3; c++)
                    Assert.Equal(light.Elsewhere[i][c], texels[i][c], .01f * light.Elsewhere[i][c]);
            for (int c = 0; c < 3; c++)
                Assert.Equal(light.Elsewhere[3][c], texels[c].W, .01f * light.Elsewhere[3][c]);
            shown.Destroy();
        }
    }
}
