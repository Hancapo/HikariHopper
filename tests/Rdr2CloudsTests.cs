using System.Numerics;
using System.Text;
using HikariHopper.Games.Rdr2.Rendering;
using HikariHopper.Gpu;
using HikariHopper.Rendering;
using HikariHopper.Textures;
using Surface = CommonFury.Textures.TextureSurface;
using SurfaceFormat = CommonFury.Textures.TextureFormat;

namespace HikariHopper.Tests;

/// <summary>An RDR2 world's clouds: what the weather says of them, the constants they're marched with, and a sky they cover.</summary>
[Collection(ExplorerCollection.Name)]
public class Rdr2CloudsTests
{
    // A texture of one colour, blue first.
    private static DictionaryTexture Flat(string name, byte blue, byte green, byte red, byte alpha) => new(name,
        new Surface(4, 4, SurfaceFormat.B8G8R8A8Unorm, 1, Enumerable.Range(0, 16).SelectMany(_ => (byte[])[blue, green, red, alpha]).ToArray()));

    // Clouds everywhere they can be: every noise and profile at its most.
    private static Rdr2Clouds Overcast(Vector2 wind = default) => new([.. Enumerable.Repeat((byte)255, 32 * 32 * 32)], Flat("atlas", 255, 255, 255, 255),
        Flat("swirl", 128, 128, 128, 255), Flat("cirrus", 0, 0, 0, 255), Flat("map", 255, 255, 255, 255), null, .05f, wind);

    private static Rdr2Sky Sky(Rdr2Clouds clouds, params (string Field, float Value)[] fields) => Rdr2Sky.Read(
        path => path != Rdr2Sky.WeatherPath(Rdr2Sky.Weather) ? null : Encoding.UTF8.GetBytes(FormattableString.Invariant(
            $"<timecycle_keyframe_data version=\"1\"><cycle name=\"W\" regions=\"1\"><region name=\"GLOBAL\">{string.Concat(fields.Select(f =>
                FormattableString.Invariant($"<{f.Field}>{string.Join(' ', Enumerable.Repeat(FormattableString.Invariant($"{f.Value}"), 13))}</{f.Field}>")))}</region></cycle></timecycle_keyframe_data>")),
        clouds: () => clouds)!;

    [Fact]
    public void A_weathers_clouds_and_wind_are_read_from_weather_xml_by_its_name()
    {
        const string Xml = """
            <CWeather><Drops><Item><Name>SUNNY</Name></Item></Drops><Types>
            <Item><Name>MISTY</Name><CloudType value="0.08"/></Item>
            <Item><Name>SUNNY</Name><CloudType value="0.05"/><WindMin value="1"/><WindMax value="3"/><WindAngle value="270"/></Item>
            </Types></CWeather>
            """;
        var (type, wind) = Rdr2Clouds.Weather(Xml, "sunny");
        Assert.Equal(.05f, type);
        // East, midway between its least and most.
        Assert.Equal(2, wind.X, 4);
        Assert.Equal(0, wind.Y, 4);
        Assert.Equal(default, Rdr2Clouds.Weather(Xml, "HAIL"));
        Assert.Equal(default, Rdr2Clouds.Weather("<broken", "SUNNY"));
    }

    [Fact]
    public void The_clouds_are_the_timecycles_drifting_with_the_wind_within_what_their_noises_repeat_over()
    {
        Rdr2Sky sky = Sky(Overcast(new Vector2(2, 0)), ("local_atmosphere_cloud_height", 200), ("local_atmosphere_cloud_height_top", 1500),
            ("local_atmosphere_cloud_shadow_alpha", .75f), ("local_atmosphere_large_scale_wind_vertical_speed", 0));
        var values = new Vector4[Rdr2CloudPasses.Vectors];
        sky.WriteClouds(values, 12, 500);
        Assert.Equal(new Vector4(200, 1500, 1 / 1300f, 8000), values[0]);
        Assert.Equal(-1000, values[2].X, 2);
        Assert.Equal(0, values[2].Z);
        // The sixth and seventh of the atlas's 128 columns: 0.05 is in the seventh.
        Assert.Equal(6.5f / 128, values[17].W, 6);
        Assert.Equal(.25f, values[Rdr2CloudPasses.Frame + 6].Y, 5);
        sky.WriteClouds(values, 12, 2500);
        Assert.Equal(-1000, values[2].X, 2);
    }

    [Fact]
    public void Clouds_cover_the_sky_and_shade_the_ground_by_the_timecycles_alpha_and_a_clear_weather_does_neither()
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            const int Width = 64, Height = 32;
            var renderer = new ViewportRenderer(gpu);
            HikariHopper.Gpu.Texture target = gpu.Device.CreateTexture(new TextureDescriptor
            {
                Usage = TextureUsage.RenderAttachment | TextureUsage.CopySrc,
                Dimension = TextureDimension.D2,
                Size = new Extent3D(Width, Height, 1),
                Format = renderer.PresentFormat,
                MipLevelCount = 1,
                SampleCount = 1,
            });
            renderer.Resize(Width, Height);
            renderer.WorldShown = true;
            renderer.Camera.Free = true;
            renderer.Camera.Place(new Vector3(0, 0, 100), 0, -.6f);
            renderer.SetTime(12);
            gpu.Device.PushErrorScope(ErrorFilter.Validation);
            (Vector4 Clouds, float Shade) Shown(float density)
            {
                var passes = new Rdr2WorldPasses(renderer, Sky(Overcast(), ("local_atmosphere_cloud_density", density), ("local_atmosphere_cloud_height", 200),
                    ("local_atmosphere_cloud_height_top", 1500), ("local_atmosphere_cloud_shadow_alpha", .5f), ("postfx_exposure_min", -20),
                    ("postfx_exposure_max", 32), ("local_atmosphere_cloud_cirrus_density_y", 0)));
                renderer.ShowWorldPasses(passes);
                for (int i = 0; i < 30; i++)
                    renderer.RenderTo(target.CreateView());
                return (Rdr2AmbientMapTests.Texel(gpu, passes.Clouds!.Marched!, Width / 4, Height / 4, 0), Rdr2AmbientMapTests.Texel(gpu, passes.Clouds!.ShadowMap, 256, 256, 0).X);
            }
            var covered = Shown(1);
            var clear = Shown(0);
            var (type, message) = gpu.Device.PopErrorScopeSync(5_000_000_000);
            Assert.True(type == ErrorType.NoError, message);
            // Half the light left, squared.
            Assert.Equal(.75f, covered.Shade, 2);
            Assert.Equal(0, clear.Shade, 3);
            // Nothing seen through the ones, lit; everything through the others.
            Assert.Equal(0, covered.Clouds.W, 2);
            Assert.True(covered.Clouds.X > 0);
            Assert.Equal(new Vector4(0, 0, 0, 1), clear.Clouds);
            renderer.Dispose();
            target.Destroy();
        }
    }

    [Fact]
    public void What_is_shiny_reflects_the_clouds_and_the_ground_is_lit_by_them_again_as_they_move()
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            var renderer = new ViewportRenderer(gpu);
            HikariHopper.Gpu.Texture target = gpu.Device.CreateTexture(new TextureDescriptor
            {
                Usage = TextureUsage.RenderAttachment,
                Size = new Extent3D(64, 32, 1),
                Format = renderer.PresentFormat,
            });
            renderer.Resize(64, 32);
            renderer.WorldShown = true;
            renderer.Camera.Free = true;
            renderer.Camera.Place(new Vector3(0, 0, 110), 0, 0);
            renderer.SetTime(12);
            gpu.Device.PushErrorScope(ErrorFilter.Validation);
            (Vector4 Above, Vector4 Light) Shown(float density)
            {
                var passes = new Rdr2WorldPasses(renderer, Sky(Overcast(), ("local_atmosphere_cloud_density", density), ("local_atmosphere_cloud_height", 200),
                    ("local_atmosphere_cloud_height_top", 1500), ("local_atmosphere_cloud_cirrus_density_y", 0)), Rdr2AmbientMapTests.Ground(0xF800));
                renderer.ShowWorldPasses(passes);
                for (int i = 0; i < 1000 && passes.Ambient!.Busy; i++)
                {
                    renderer.RenderTo(target.CreateView());
                    Thread.Sleep(5);
                }
                // Nothing changes but the clouds, which come round in under a hundred frames.
                int builds = passes.Ambient!.Builds;
                for (int i = 0; i < 200; i++)
                    renderer.RenderTo(target.CreateView());
                Assert.InRange(passes.Ambient.Builds, builds + 2, builds + 5);
                const uint Middle = Rdr2AmbientMap.ReflectionTexels / 2;
                return (Rdr2AmbientMapTests.Texel(gpu, passes.Ambient.Views[5].Texture, Middle, Middle, 0),
                    Rdr2AmbientMapTests.Texel(gpu, passes.Ambient.Views[1].Texture, 64, 64, 0));
            }
            var covered = Shown(1);
            var clear = Shown(0);
            var (type, message) = gpu.Device.PopErrorScopeSync(5_000_000_000);
            Assert.True(type == ErrorType.NoError, message);
            // Clouds are less blue than the sky.
            Assert.True(clear.Above.X > 0 && covered.Above.X > 0, $"{covered} {clear}");
            Assert.True(covered.Above.Z / covered.Above.X < clear.Above.Z / clear.Above.X * .9f, $"{covered} {clear}");
            Assert.NotEqual(covered.Light, clear.Light);
            renderer.Dispose();
            target.Destroy();
        }
    }

    [Fact]
    public void The_games_clouds_are_read_from_its_files()
    {
        var sources = RedFury.World.WorldGameSource.ForGame(TestGames.Rdr2(), Rdr2Keys.Bundled.Crypto);
        Rdr2Clouds clouds = Rdr2Clouds.Read(sources, Rdr2Keys.Bundled.Crypto, Rdr2Sky.Weather) ?? throw new InvalidOperationException("no clouds");
        Assert.Equal(32 * 32 * 32, clouds.Noise.Length);
        Assert.Equal(128, clouds.Atlas.Width);
        Assert.NotNull(clouds.Dither);
        Assert.InRange(clouds.Type, .001f, .999f);
        Assert.InRange(clouds.Wind.Length(), .1f, 30);
    }
}
