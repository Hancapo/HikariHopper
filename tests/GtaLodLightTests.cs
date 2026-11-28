using System.Numerics;
using CommonFury.Numerics;
using CommonFury.Vertices;
using FiveFury;
using FiveFury.Drawables;
using FiveFury.Ydr;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;

namespace HikariHopper.Tests;

public sealed class GtaLodLightTests
{
    // On from 20:00 to 05:59, as most of the game's are.
    private const uint NightHours = 0xF0003F;

    [Theory]
    [InlineData(12, 0)]
    [InlineData(19.5f, 0)]
    [InlineData(19 + 59.5f / 60, .5f)]
    [InlineData(20, 1)]
    [InlineData(3, 1)]
    [InlineData(5.5f, 1)]
    [InlineData(5 + 59.25f / 60, .75f)]
    [InlineData(6, 0)]
    public void A_lod_light_comes_on_and_goes_off_over_the_last_minute_before_its_hour(float hours, float expected) =>
        Assert.Equal(expected, GtaLodLightSelection.TimeFade(NightHours, hours), 3);

    // A LOD light as the game stores it: a point light (type 1) of the given category, on at night, full intensity.
    private static GtaLodLights.Light Light(Vector3 at, byte category, uint flags = 0, int map = -1) =>
        new(at, 0xFFFFFFFF, -Vector3.UnitZ, NightHours | 1u << 26 | flags, 0, 0, category, 5, 1, 0, map);

    private static readonly GtaCoronaVisuals Visuals = new()
    {
        LodLightRange = new(250, 750, 2500),
        LodLightFade = new(50, 100, 50),
        LodLightCoronaRange = new(150, 180, 1250),
    };

    private static List<LocalLight> Select(GtaLodLights lights, float hours = 23, IReadOnlyList<Vector3>? scene = null)
    {
        var into = new List<LocalLight>();
        GtaLodLightSelection.Select(into, lights, Visuals, Vector3.Zero, hours, 0, scene ?? []);
        return into;
    }

    [Fact]
    public void The_lights_within_their_categorys_reach_are_chosen_faded_at_its_end_and_none_by_day()
    {
        var lights = new GtaLodLights(
        [
            Light(new Vector3(10, 0, 0), 0),
            // Past the small ones' reach.
            Light(new Vector3(300, 0, 0), 0),
            // Fading over the last 50 m of it: three quarters of the way in, half its light.
            Light(new Vector3(0, 237.5f, 0), 0),
            // Corona-only.
            Light(new Vector3(0, 20, 0), 0, 1u << 25),
            // Large: nearer than the medium coronas' reach, left to the HD lights; fading in from 650 m to 750 m.
            Light(new Vector3(100, 100, 0), 2),
            Light(new Vector3(0, -700, 0), 2),
        ]);
        List<LocalLight> chosen = Select(lights);
        Assert.Equal(3, chosen.Count);
        Assert.Equal(new Vector3(10, 0, 0), chosen.Single(light => light.Position.X == 10).Position);
        Assert.Equal(48 * (1 - MathF.Sqrt(.75f)), chosen.Single(light => light.Position.Y == 237.5f).Intensity, 2);
        // Half way into the large ones' fade-in, squared.
        Assert.Equal(48 * .25f, chosen.Single(light => light.Position.Y == -700).Intensity, 2);
        Assert.Empty(Select(lights, hours: 12));
    }

    [Fact]
    public void A_light_whose_map_light_is_in_the_scene_or_whose_map_isnt_streamed_in_is_left_out()
    {
        var everywhere = new Aabb3(new Vector3(-10000), new Vector3(10000));
        var elsewhere = new Aabb3(new Vector3(5000), new Vector3(6000));
        var lights = new GtaLodLights([Light(new Vector3(10, 0, 0), 0, map: 0), Light(new Vector3(20, 0, 0), 0, map: 1)], [everywhere, elsewhere]);
        Assert.Single(Select(lights));
        Assert.Empty(Select(lights, scene: [new Vector3(10.02f, 0, 0)]));
    }

    [Fact]
    public void A_lod_light_lights_the_ground_under_it_in_a_world_at_night()
    {
        GpuDevice gpu = TestGpu.Device();
        // A 40 m square of ground, facing up.
        Vector3[] positions = [new(-20, -20, 0), new(20, -20, 0), new(20, 20, 0), new(-20, 20, 0)];
        var mesh = new DrawableMeshInput(positions, [0, 1, 2, 0, 2, 3], "surface");
        mesh.SetChannel(VertexSemantic.Normal, [.. Enumerable.Repeat(Vector4.UnitZ, 4)]);
        mesh.SetChannel(VertexSemantic.Color0, [.. Enumerable.Repeat(Vector4.One, 4)]);
        var builder = new DrawableBuilder { Name = "ground" };
        builder.Materials.Add(new DrawableMaterialInput { Name = "surface", Shader = "default" });
        var model = new DrawableModelInput();
        model.Meshes.Add(mesh);
        builder.Models.Add(model);
        Drawable drawable = Ydr.Read(new Ydr(builder.Build(GameTarget.Legacy), GameTarget.Legacy).Write()).Drawable;
        var key = new RedFury.World.WorldAssetKey(1, 2);
        var asset = Rendering.World.WorldAsset.FromGta(key, DrawableScene.Build(drawable, []), [drawable]);
        lock (gpu.Gate)
        {
            var renderer = new ViewportRenderer(gpu);
            WebGpuSharp.Texture target = gpu.Device.CreateTexture(new WebGpuSharp.TextureDescriptor
            {
                Usage = WebGpuSharp.TextureUsage.RenderAttachment | WebGpuSharp.TextureUsage.CopySrc,
                Dimension = WebGpuSharp.TextureDimension.D2,
                Size = new WebGpuSharp.Extent3D(64, 32, 1),
                Format = renderer.PresentFormat,
                MipLevelCount = 1,
                SampleCount = 1,
            });
            gpu.Device.PushErrorScope(WebGpuSharp.ErrorFilter.Validation);
            renderer.Resize(64, 32);
            renderer.WorldShown = true;
            renderer.SetTime(23);
            // Looking straight down at the ground from 10 m.
            var eye = new Vector3(0, 0, 10);
            renderer.Camera.Frame(eye, 20);
            renderer.Camera.Free = true;
            renderer.Camera.Place(eye, -MathF.PI / 2, 1.5f);
            Assert.True(renderer.AddWorldAsset(asset, new HashSet<RedFury.World.WorldAssetKey>(), long.MaxValue));
            while (renderer.HasPendingWorldUpload)
                renderer.ProcessWorldUploads();
            var node = new RedFury.World.WorldLodNode(new RedFury.World.WorldEntityId(1, 0), null, key, Matrix4x4.Identity, Vector3.Zero, 30, 1000, 0, 0);
            renderer.SetWorldSelection(new RedFury.World.WorldSelection([node], [key]));
            float Middle()
            {
                renderer.RenderTo(target.CreateView());
                return GtaCoronaTests.HdrRed(gpu, renderer, 32, 16);
            }
            float dark = Middle();
            renderer.SetLodLights([new LocalLight(LocalLightType.Point, new Vector3(0, 0, 2), Vector3.One, 10, 10, falloffExponent: 1)]);
            float lit = Middle();
            Assert.Equal(1, renderer.LodLightCount);
            var (type, message) = gpu.Device.PopErrorScopeSync(5_000_000_000);
            Assert.True(type == WebGpuSharp.ErrorType.NoError, message);
            Assert.True(lit > dark + .05f, $"{lit} lit, {dark} without");
            renderer.Dispose();
            target.Destroy();
        }
    }
}
