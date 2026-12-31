using System.Numerics;
using System.Text;
using HikariHopper.Games.Rdr2.Rendering;
using HikariHopper.Gpu;
using HikariHopper.Rendering;
using Buffer = HikariHopper.Gpu.Buffer;
using Texture = HikariHopper.Gpu.Texture;

namespace HikariHopper.Tests;

/// <summary>The light an RDR2 world takes from around it: the tiles it's read from, and the maps built from them.</summary>
public class Rdr2AmbientMapTests
{
    private static Rdr2Sky Sky(string fields = "") => Rdr2Sky.Read(path => path == Rdr2Sky.WeatherPath(Rdr2Sky.Weather)
        ? Encoding.UTF8.GetBytes($"<timecycle_keyframe_data version=\"1\"><cycle name=\"W\" regions=\"1\"><region name=\"GLOBAL\">{fields}</region></cycle></timecycle_keyframe_data>")
        : null)!;

    // A BC1 image of one colour (5:6:5).
    private static byte[] Flat(ushort colour, int texels)
    {
        var data = new byte[texels / 2];
        for (int i = 0; i < data.Length; i += 8)
            BitConverter.TryWriteBytes(data.AsSpan(i), colour);
        return data;
    }

    private static byte[] Repeated(byte[] texel, int count) => [.. Enumerable.Repeat(texel, count).SelectMany(bytes => bytes)];

    // Flat, open ground, red: its bent normals up with the whole sky open, 100 m up, nothing near.
    internal static Rdr2AmbientFiles Ground(ushort albedo, List<string>? asked = null)
    {
        const int Tile = 256 * 256;
        byte[] height = BitConverter.GetBytes((Half)(157f / 786)), open = Flat(0b10000_100000_11111, Tile), colour = Flat(albedo, Tile);
        byte[] worldHeight = Repeated([.. height, .. height, .. height, 0, 0x3C], Tile), tileHeight = Repeated(height, Tile);
        byte[] volume = Repeated([255, 255, 255, 255], 64 * 64 * 8);
        Dictionary<string, ReadOnlyMemory<byte>> One(byte[] data) => new() { ["any"] = data };
        return new Rdr2AmbientFiles(name =>
        {
            lock (asked ?? [])
                asked?.Add(name);
            return name switch
            {
                "ambientmap_bent_normals_gfb" => One(open),
                "ambientmap_albedo_gfb" => One(colour),
                "ambientmap_height_gfb" => One(worldHeight),
                _ when name.StartsWith("ambientmapdata-", StringComparison.Ordinal) => new Dictionary<string, ReadOnlyMemory<byte>>
                    { ["bent_normals"] = open, ["albedo"] = colour, ["height"] = tileHeight },
                _ => new Dictionary<string, ReadOnlyMemory<byte>>
                {
                    ["heightmap"] = Repeated(BitConverter.GetBytes(100f), 64 * 64), ["texture0"] = volume, ["texture1"] = volume,
                    ["bouncemap"] = Repeated([255, 255, 255, 255], 128 * 128),
                },
            };
        });
    }

    [Fact]
    public void The_tiles_are_counted_from_the_west_then_the_north_and_Guarmas_and_the_corrected_volumes_have_names_of_their_own()
    {
        var asked = new List<string>();
        Rdr2AmbientFiles files = Ground(0xF800, asked);
        Assert.NotNull(files.ReadTile(3, 2));
        Assert.NotNull(files.ReadTile(15, 20));
        Assert.NotNull(files.ReadVolume(5, 1));
        Assert.NotNull(files.ReadVolume(631 % 48, 631 / 48));
        Assert.Equal(["ambientmapdata-51", "ambientmapdata-guarma-495", "amvg-53", "amvg-631-fix"], asked);
        // A game without them, or with something else by the name.
        Assert.Null(new Rdr2AmbientFiles(_ => null).ReadTile(0, 0));
        Assert.Null(new Rdr2AmbientFiles(_ => new Dictionary<string, ReadOnlyMemory<byte>> { ["albedo"] = new byte[8] }).ReadWorld());
    }

    [Fact]
    public void The_tiles_round_the_camera_are_those_within_reach_and_in_the_world()
    {
        // The world's north-west corner is at -7680, 4096.
        var tiles = Rdr2AmbientMap.Round(new Vector3(-7680 + 512 * 3.5f, 4096 - 512 * 2.5f, 0), false).ToArray();
        Assert.Equal(9, tiles.Length);
        Assert.Equal(3 + 2 * 24, tiles.MinBy(tile => tile.Away).Tile);
        Assert.Equal(4, Rdr2AmbientMap.Round(new Vector3(-7680, 4096, 0), false).Count());
        Assert.Equal(49, Rdr2AmbientMap.Round(Vector3.Zero, true).Count());
        Assert.Empty(Rdr2AmbientMap.Round(new Vector3(20000, 0, 0), true));
    }

    // As a tab going from RDR2's world to another game's does, its view changing size before the next frame.
    [Fact]
    public void A_world_let_go_of_leaves_the_view_nothing_of_it_to_light_by()
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            using var renderer = new ViewportRenderer(gpu);
            Texture target = gpu.Device.CreateTexture(new TextureDescriptor
            {
                Usage = TextureUsage.RenderAttachment,
                Size = new Extent3D(64, 32, 1),
                Format = renderer.PresentFormat,
            });
            renderer.Resize(64, 32);
            renderer.WorldShown = true;
            renderer.ShowWorldPasses(new Rdr2WorldPasses(renderer, Sky(), Ground(0xF800)));
            renderer.RenderTo(target.CreateView());
            renderer.ShowWorldPasses(null);
            // What it held is freed once the GPU is done with it.
            gpu.Device.Poll(true);
            renderer.Resize(48, 32);
            renderer.Resize(64, 32);
            renderer.RenderTo(target.CreateView());
            target.Destroy();
        }
    }

    [Fact]
    public void The_hours_values_are_the_timecycles_or_the_games_defaults()
    {
        Rdr2AmbientValues plain = Sky().AmbientAt(12);
        Assert.Equal(new Vector4(1, 1, 1, .1f), plain.Sky);
        Assert.Equal(new Vector4(1, 1, 0, 0), plain.Bounce);
        Assert.Equal(1, plain.Indirect);
        // The fade always has somewhere to go.
        Assert.True(plain.Falloff.X < plain.Falloff.Y);
    }

    [Fact]
    public void The_maps_hold_the_skys_light_and_what_the_ground_sends_back_and_are_built_again_only_when_something_changes()
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            var renderer = new ViewportRenderer(gpu);
            Texture target = gpu.Device.CreateTexture(new TextureDescriptor
            {
                Usage = TextureUsage.RenderAttachment,
                Size = new Extent3D(64, 32, 1),
                Format = renderer.PresentFormat,
            });
            gpu.Device.PushErrorScope(ErrorFilter.Validation);
            try
            {
                renderer.Resize(64, 32);
                renderer.WorldShown = true;
                renderer.Camera.Frame(new Vector3(0, 0, 110), 20);
                renderer.Camera.Free = true;
                renderer.Camera.Place(new Vector3(0, 0, 110), 0, 0);
                renderer.SetTime(12);
                var passes = new Rdr2WorldPasses(renderer, Sky(), Ground(0xF800));
                renderer.ShowWorldPasses(passes);
                Rdr2AmbientMap ambient = passes.Ambient!;
                void Settle()
                {
                    renderer.RenderTo(target.CreateView());
                    for (int i = 0; i < 1000 && ambient.Busy; i++)
                    {
                        Thread.Sleep(5);
                        renderer.RenderTo(target.CreateView());
                    }
                    renderer.RenderTo(target.CreateView());
                    Assert.False(ambient.Busy);
                }
                Settle();
                int builds = ambient.Builds;
                Assert.True(builds > 0);
                // Nothing moved: nothing built. A step: still nothing. A street further, and another hour: built again.
                renderer.RenderTo(target.CreateView());
                renderer.Camera.Place(new Vector3(4, 0, 110), 0, 0);
                renderer.RenderTo(target.CreateView());
                Assert.Equal(builds, ambient.Builds);
                renderer.Camera.Place(new Vector3(40, 0, 110), 0, 0);
                renderer.RenderTo(target.CreateView());
                Assert.Equal(builds + 1, ambient.Builds);
                foreach (int map in (int[])[0, 1])
                {
                    // The mean light, then its lean up (the sky's blue) and down (the ground's red).
                    Vector4 mean = Texel(gpu, ambient.Views[map].Texture, 64, 64, 0), up = Texel(gpu, ambient.Views[map].Texture, 64, 64, 2);
                    Assert.True(mean.Z > 0 && float.IsFinite(mean.X), $"{mean}");
                    Assert.True(up.X < 0 && up.Z > 0, $"{map}: {mean} {up}");
                    Assert.True(mean.X > mean.Y, $"{map}: {mean}");
                }
                // Reflected: the blue sky straight up, in the middle, and the red ground straight down, at the corners.
                Texture reflection = ambient.Views[5].Texture;
                Vector4 above = Texel(gpu, reflection, Rdr2AmbientMap.ReflectionTexels / 2, Rdr2AmbientMap.ReflectionTexels / 2, 0), below = Texel(gpu, reflection, 0, 0, 0);
                Assert.True(above.Z > above.X && above.X > 0, $"{above}");
                Assert.True(below.X > 0 && below.X > 4 * below.Z, $"{below}");
                renderer.SetTime(15);
                renderer.RenderTo(target.CreateView());
                Assert.True(ambient.Builds > builds + 1);
                // A game without the maps keeps the sky's ambient alone.
                var bare = new Rdr2WorldPasses(renderer, Sky(), new Rdr2AmbientFiles(_ => null));
                renderer.ShowWorldPasses(bare);
                ambient = bare.Ambient!;
                Settle();
                Assert.Equal(0, bare.Ambient!.Builds);
                var (type, message) = gpu.Device.PopErrorScopeSync(5_000_000_000);
                Assert.True(type == ErrorType.NoError, message);
            }
            finally
            {
                renderer.Dispose();
                target.Destroy();
            }
        }
    }

    // The GPU's memory is used again as it was left, so what a new texture holds is whatever was there before.
    [Fact]
    public void There_are_no_clouds_all_round_until_they_are_drawn()
    {
        const uint Texels = Rdr2AmbientMap.ReflectionTexels;
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            Half[] bright = [.. Enumerable.Repeat((Half)7712, (int)(Texels * Texels * 4))];
            Texture[] before = [.. Enumerable.Range(0, 48).Select(_ => gpu.Device.CreateTexture(new TextureDescriptor
            {
                Usage = TextureUsage.TextureBinding | TextureUsage.StorageBinding | TextureUsage.CopyDst,
                Size = new Extent3D(Texels, Texels, 1),
                Format = TextureFormat.RGBA16Float,
                MipLevelCount = 5,
            }))];
            foreach (Texture texture in before)
                gpu.Device.Queue.WriteTexture(new TexelCopyTextureInfo { Texture = texture }, bright,
                    new TexelCopyBufferLayout { BytesPerRow = Texels * 8, RowsPerImage = Texels }, new Extent3D(Texels, Texels, 1));
            Texel(gpu, before[0], 0, 0, 0);
            // Every other one goes, so that what's between them keeps their memory from going back to the system.
            for (int i = 0; i < before.Length; i += 2)
                before[i].Destroy();
            gpu.Device.Poll(true);
            using var renderer = new ViewportRenderer(gpu);
            using var passes = new Rdr2WorldPasses(renderer, Sky(), Ground(0xF800));
            foreach (uint at in (uint[])[0, Texels / 2, Texels - 1])
                Assert.Equal(Vector4.Zero, Texel(gpu, passes.Ambient!.CloudsRound.Texture, at, at, 0));
            foreach (Texture texture in before)
                texture.Destroy();
        }
    }

    internal static Vector4 Texel(GpuDevice gpu, Texture texture, uint x, uint y, uint layer)
    {
        Buffer readback = gpu.Device.CreateBuffer(new BufferDescriptor { Size = 256, Usage = BufferUsage.CopyDst | BufferUsage.MapRead });
        CommandEncoder encoder = gpu.Device.CreateCommandEncoder();
        encoder.CopyTextureToBuffer(new TexelCopyTextureInfo { Texture = texture, Origin = new Origin3D(x, y, layer) },
            new TexelCopyBufferInfo { Buffer = readback, Layout = new TexelCopyBufferLayout { BytesPerRow = 256, RowsPerImage = 1 } }, new Extent3D(1, 1, 1));
        gpu.Device.Queue.Submit(encoder.Finish());
        readback.MapSync(MapMode.Read);
        Half[] read = readback.GetConstMappedRange<Half[], Half>(0, 4, span => span.ToArray());
        readback.Unmap();
        readback.Destroy();
        return new((float)read[0], (float)read[1], (float)read[2], (float)read[3]);
    }
}
