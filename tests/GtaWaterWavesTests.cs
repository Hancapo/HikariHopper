using System.Numerics;
using HikariHopper.Core;
using HikariHopper.Rendering;

namespace HikariHopper.Tests;

/// <summary>GTA V's water waves, simulated on the GPU each frame (GtaLighting.WaterWaves.cs).</summary>
public sealed class GtaWaterWavesTests
{
    private const string Weather = """
        <CContentsOfWeatherXmlFile>
          <WeatherTypes>
            <Item>
              <Name>EXTRASUNNY</Name>
              <WindMin value="0.25"/>
              <WindMax value="1.0"/>
            </Item>
          </WeatherTypes>
        </CContentsOfWeatherXmlFile>
        """;

    [Fact]
    public void The_waves_bind_what_they_did_last_frame_rather_than_taking_new_descriptors_every_frame()
    {
        // 0.4.0 made the passes' bind groups anew every frame and dropped them: freed only by their finalizers, which an
        // app that allocates little may not run for minutes, they took the descriptor heap's million descriptors and
        // the app crashed ("The bind groups' 1000000 descriptors are all in use", in DrawWaterWaves).
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            var renderer = new ViewportRenderer(gpu);
            HikariHopper.Gpu.Texture target = gpu.Device.CreateTexture(new HikariHopper.Gpu.TextureDescriptor
            {
                Usage = HikariHopper.Gpu.TextureUsage.RenderAttachment,
                Dimension = HikariHopper.Gpu.TextureDimension.D2,
                Size = new HikariHopper.Gpu.Extent3D(64, 64, 1),
                Format = renderer.PresentFormat,
                MipLevelCount = 1,
                SampleCount = 1,
            });
            HikariHopper.Gpu.TextureView view = target.CreateView();
            renderer.Resize(64, 64);
            renderer.WorldShown = true;
            var eye = new Vector3(0, 0, 20);
            renderer.Camera.Frame(eye, 20);
            renderer.Camera.Free = true;
            renderer.Camera.Place(eye, 0, .3f);
            renderer.SetTime(12);
            static HikariHopper.Textures.DictionaryTexture Waves(string name) =>
                Gta5Textures.Of(new FiveFury.Textures.Texture(name, 4, 4, CommonFury.Textures.TextureFormat.R8Unorm, 1, [.. Enumerable.Range(0, 16).Select(i => (byte)(i * 16))]))!;
            // A shore wave quad and a calming quad around the camera, so every pass runs.
            var waves = new GtaWaterWaves(Waves("oceanwaves"), Waves("shorewaves"), GameWeatherWater.Parse(Weather, "EXTRASUNNY")!,
                [new GtaCalmingQuad(new Vector4(-40, -40, -20, -20), .5f)], [new GtaWaveQuad(new Vector4(-20, -20, 20, 20), 1, Vector2.UnitX)]);
            renderer.Gta().ShowWorldSky(GtaCoronaTests.Dome() with { Waves = waves });
            HikariHopper.Gpu.ShaderHeaps heaps = gpu.Device.Heaps;
            for (int frame = 0; frame < 30; frame++)
                renderer.RenderTo(view);
            Assert.NotNull(renderer.GtaLighting().WaveHeights);
            int settled = heaps.RangesTaken;
            for (int frame = 0; frame < 300; frame++)
                renderer.RenderTo(view);
            // Six groups a frame before: 1800 more over these frames.
            Assert.InRange(heaps.RangesTaken - settled, -1000, 8);
            renderer.Dispose();
            target.Destroy();
        }
    }
}
