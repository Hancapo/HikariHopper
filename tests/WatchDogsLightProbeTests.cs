using System.Numerics;
using HikariHopper.Games.WatchDogs;
using HikariHopper.Rendering;

namespace HikariHopper.Tests;

/// <summary>What Watch Dogs' light probes are lit with, which of them are read, and their relighting on the GPU.</summary>
[Collection(ExplorerCollection.Name)]
public sealed class WatchDogsLightProbeTests
{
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
