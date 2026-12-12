using System.Numerics;
using CommonFury.Numerics;
using FiveFury.Colors;
using FiveFury.Ymap;
using HikariHopper.Rendering;

namespace HikariHopper.Tests;

public sealed class GtaDistantLightsTests
{
    [Theory]
    [InlineData(12, 0)]
    [InlineData(18.5f, 0)]
    [InlineData(19, 0)]
    [InlineData(19.5f, .5f)]
    [InlineData(20, 1)]
    [InlineData(23.75f, 1)]
    [InlineData(0, 1)]
    [InlineData(4.9f, 1)]
    [InlineData(5.25f, .75f)]
    [InlineData(6, 0)]
    [InlineData(7, 0)]
    public void The_distant_lights_fade_in_the_hour_before_they_start_and_out_the_hour_before_they_end(float hours, float expected) =>
        Assert.Equal(expected, GtaDistantLights.HourFade(hours, 20, 6), 4);

    // A distlodlights_* map: its lights in a row along x, the first of them its street lights, streamed in within its box.
    private static Ymap Map(LodLightCategory category, int count, int streetLights, Aabb3 streaming, Vector3 at, uint rgbi = 0xFFFF0000)
    {
        var ymap = new Ymap { StreamingExtents = streaming };
        ymap.DistantLights.Category = category;
        ymap.DistantLights.StreetLightCount = (ushort)streetLights;
        for (int i = 0; i < count; i++)
            ymap.DistantLights.Lights.Add(new DistantLodLight { Position = at + new Vector3(i, 0, 0), Color = RgbIntensity.FromPacked(rgbi) });
        return ymap;
    }

    [Fact]
    public void Only_the_medium_and_large_maps_lights_are_kept_and_each_maps_first_are_its_street_lights()
    {
        var everywhere = new Aabb3(new Vector3(-10000), new Vector3(10000));
        GtaDistantLights lights = GtaDistantLights.From(
        [
            Map(LodLightCategory.Small, 5, 0, everywhere, Vector3.Zero),
            Map(LodLightCategory.Medium, 3, 2, everywhere, Vector3.Zero),
            Map(LodLightCategory.Large, 2, 0, new Aabb3(new Vector3(500, -100, -100), new Vector3(900, 100, 100)), Vector3.Zero),
        ]);
        Assert.Equal(5, lights.Lights.Length);
        Assert.Equal([1u | GtaDistantLights.KindStreet, 1u | GtaDistantLights.KindStreet, 1u, 2u, 2u], lights.Lights.Select(light => light.Kind));
        Assert.Equal(0xFFFF0000u, lights.Lights[0].Rgbi);
        // At the origin only the medium map is streamed in; inside the large one's box, both, as one run.
        var runs = new List<(int First, int Count)>();
        lights.Streamed(Vector3.Zero, runs);
        Assert.Equal([(0, 3)], runs);
        lights.Streamed(new Vector3(600, 0, 0), runs);
        Assert.Equal([(0, 5)], runs);
    }

    [Fact]
    public void A_distant_light_far_ahead_is_drawn_at_night_and_not_by_day()
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            var renderer = new ViewportRenderer(gpu);
            // Wide enough for its smallest (12/1024 of the half width) to cover pixels.
            const int Width = 1024, Height = 512;
            HikariHopper.Gpu.Texture target = gpu.Device.CreateTexture(new HikariHopper.Gpu.TextureDescriptor
            {
                Usage = HikariHopper.Gpu.TextureUsage.RenderAttachment | HikariHopper.Gpu.TextureUsage.CopySrc,
                Dimension = HikariHopper.Gpu.TextureDimension.D2,
                Size = new HikariHopper.Gpu.Extent3D(Width, Height, 1),
                Format = renderer.PresentFormat,
                MipLevelCount = 1,
                SampleCount = 1,
            });
            gpu.Device.PushErrorScope(HikariHopper.Gpu.ErrorFilter.Validation);
            renderer.Resize(Width, Height);
            renderer.WorldShown = true;
            var eye = new Vector3(0, 0, 50);
            renderer.Camera.Frame(eye, 20);
            renderer.Camera.Free = true;
            renderer.Camera.Place(eye, 0, 0);
            renderer.Gta().ShowWorldSky(GtaCoronaTests.Dome());
            // A white sprite, and a medium light 600 m straight ahead, past its corona range, its map streamed in here.
            var glow = Gta5Textures.Of(new FiveFury.Textures.Texture("distant_light", 16, 16, CommonFury.Textures.TextureFormat.R8Unorm, 1, Enumerable.Repeat((byte)255, 256).ToArray()))!;
            GtaDistantLights lights = GtaDistantLights.From([Map(LodLightCategory.Medium, 1, 0, new Aabb3(new Vector3(-5000), new Vector3(5000)),
                eye + renderer.Camera.Forward * 600)]);
            renderer.Gta().ShowWorldCoronas(new GtaCoronaData(glow, null, new GtaCoronaVisuals(), GtaLodLights.Empty, null, lights, glow, null));
            float Middle(float hours)
            {
                renderer.SetTime(hours);
                renderer.RenderTo(target.CreateView());
                // HdrRed reads at a 64 by 32 grid over the target: its middle.
                return GtaCoronaTests.HdrRed(gpu, renderer, 32, 16);
            }
            float day = Middle(12);
            Assert.Equal(0, renderer.Gta().WorldDistantLightsDrawn);
            float night = Middle(23);
            Assert.Equal(1, renderer.Gta().WorldDistantLightsDrawn);
            Assert.True(night > day + .5f, $"{night} at night, {day} by day");

            // A wall 100 m ahead, between the camera and the light: the light is behind it, and adds nothing.
            HikariHopper.Rendering.World.WorldAssetKey key = new(1, 2);
            Assert.True(renderer.AddWorldAsset(Wall(key, eye + renderer.Camera.Forward * 100, -renderer.Camera.Forward), new HashSet<HikariHopper.Rendering.World.WorldAssetKey>(), long.MaxValue));
            while (renderer.HasPendingWorldUpload)
                renderer.ProcessWorldUploads();
            var node = new HikariHopper.Rendering.World.WorldLodNode(new HikariHopper.Rendering.World.WorldEntityId(1, 0), null, key, Matrix4x4.Identity, Vector3.Zero, 1000, 1000, 0, 0);
            renderer.SetWorldSelection(new HikariHopper.Rendering.World.WorldSelection([node], [key]));
            float hidden = Middle(23);
            Assert.True(hidden < night - .5f, $"{hidden} behind the wall, {night} in the open");
            var (type, message) = gpu.Device.PopErrorScopeSync(5_000_000_000);
            Assert.True(type == HikariHopper.Gpu.ErrorType.NoError, message);
            renderer.ClearWorld();
            renderer.Dispose();
            target.Destroy();
        }
    }

    // A 400 m square wall of a GTA V model, its middle at a place, facing a way.
    private static Rendering.World.WorldAsset Wall(HikariHopper.Rendering.World.WorldAssetKey key, Vector3 middle, Vector3 facing)
    {
        Vector3 across = Vector3.Normalize(Vector3.Cross(Vector3.UnitZ, facing)) * 200, up = Vector3.UnitZ * 200;
        Vector3[] positions = [middle - across - up, middle + across - up, middle + across + up, middle - across + up];
        var mesh = new FiveFury.Drawables.DrawableMeshInput(positions, [0, 1, 2, 0, 2, 3], "surface");
        mesh.SetChannel(CommonFury.Vertices.VertexSemantic.Normal, [.. Enumerable.Repeat(new Vector4(facing, 0), 4)]);
        mesh.SetChannel(CommonFury.Vertices.VertexSemantic.Color0, [.. Enumerable.Repeat(Vector4.One, 4)]);
        mesh.SetChannel(CommonFury.Vertices.VertexSemantic.TexCoord0, [.. Enumerable.Repeat(Vector4.Zero, 4)]);
        var builder = new FiveFury.Drawables.DrawableBuilder { Name = "wall" };
        builder.Materials.Add(new FiveFury.Drawables.DrawableMaterialInput { Name = "surface", Shader = "default" });
        var model = new FiveFury.Drawables.DrawableModelInput();
        model.Meshes.Add(mesh);
        builder.Models.Add(model);
        FiveFury.Drawables.Drawable drawable = FiveFury.Ydr.Ydr.Read(
            new FiveFury.Ydr.Ydr(builder.Build(FiveFury.GameTarget.Legacy), FiveFury.GameTarget.Legacy).Write()).Drawable;
        return GtaWorldAssets.From(key, GtaScene.Build(drawable, []), [drawable]);
    }
}
