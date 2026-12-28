using System.Numerics;
using CommonFury.Vertices;
using FiveFury;
using FiveFury.Drawables;
using FiveFury.Extensions;
using FiveFury.Ydr;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;

namespace HikariHopper.Tests;

// The local lights' shadows: which lights cast them, by their flags; the maps' views, and which lights get them; and
// what they leave dark.
public sealed class LocalLightShadowTests
{
    private const uint Static = GtaLightRules.CastStaticShadows, Dynamic = GtaLightRules.CastDynamicShadows;
    private const float Tangent = 1;

    private static LocalLight Light(byte type, uint flags, float outer = 40, GtaLightValues values = default, Matrix4x4? transform = null) =>
        WorldLightBinding.ToLocal(new(Vector3.Zero, -Vector3.UnitZ, Vector3.UnitY, Vector3.One, 5, 10, 2, type, -1, GtaLightRules.AlwaysOn, flags,
            20, outer, new Vector3(4, 0, 0), Vector3.Zero), transform ?? Matrix4x4.Identity, GtaDrawableLightRules.Of(values))!.Value;

    private static LocalLight At(Vector3 position, float outer = 40, uint flags = Static | Dynamic) =>
        Light(2, flags, outer, transform: Matrix4x4.CreateTranslation(position));

    [Fact]
    public void A_light_casts_only_what_its_flags_say_and_a_capsule_nothing()
    {
        Assert.Equal(LocalShadowCasters.None, Light(1, 0).Shadow.Casters);
        // The game's own "casts shadows" says nothing without either of the two.
        Assert.Equal(LocalShadowCasters.None, Light(1, 1u << 6).Shadow.Casters);
        Assert.Equal(LocalShadowCasters.Static, Light(1, Static).Shadow.Casters);
        Assert.Equal(LocalShadowCasters.Dynamic, Light(2, Dynamic).Shadow.Casters);
        Assert.Equal(LocalShadowCasters.Static | LocalShadowCasters.Dynamic, Light(2, Static | Dynamic).Shadow.Casters);
        Assert.Equal(LocalShadowCasters.None, Light(4, Static | Dynamic).Shadow.Casters);
    }

    [Fact]
    public void A_lights_blur_fade_and_near_clip_come_from_its_values()
    {
        GtaLightValues values = GtaLightValues.From(new LightAttrDef { ShadowBlur = 51, ShadowFadeDistance = 30, ShadowNearClip = .2f });
        LocalLightShadow shadow = Light(2, Static | GtaLightRules.HighShadows, values: values).Shadow;
        Assert.Equal((2f, 30f, .2f, true, false), (shadow.Blur, shadow.FadeDistance, shadow.NearClip, shadow.Preferred, shadow.LowOnly));
        LocalLight light = Light(2, Static, values: values);
        Assert.True(LocalShadowMaps.Casts(light, new Vector3(0, 0, 29)));
        Assert.False(LocalShadowMaps.Casts(light, new Vector3(0, 0, 31)));
    }

    [Theory]
    [InlineData(1, 40, 6)]
    [InlineData(2, 40, 1)]
    [InlineData(2, 60, 1)]
    [InlineData(2, 62, 5)]
    [InlineData(2, 89, 5)]
    public void Everything_a_light_reaches_is_in_one_of_its_maps(byte type, float outer, int faces)
    {
        LocalLight light = Light(type, Static, outer, transform: Matrix4x4.CreateRotationX(.7f) * Matrix4x4.CreateTranslation(100, -200, 30));
        LocalShadowView view = LocalShadowView.Of(light);
        Assert.Equal(faces, view.Faces);
        var random = new Random(3);
        for (int i = 0; i < 400; i++)
        {
            Vector3 way = Vector3.Normalize(new Vector3(random.NextSingle() - .5f, random.NextSingle() - .5f, random.NextSingle() - .5f));
            if (type == 2 && Vector3.Dot(way, light.Direction) < light.OuterCos)
                continue;
            Vector3 point = light.Position + way * (.5f + 9 * random.NextSingle());
            Assert.True(view.Reaches(point, 0));
            Assert.Contains(Enumerable.Range(0, faces), face =>
            {
                Vector4 clip = Vector4.Transform(new Vector4(point, 1), view.FaceMatrix(face, LocalShadowMaps.LowSize));
                bool inside = clip.W > 0 && MathF.Abs(clip.X) <= clip.W * 1.001f && MathF.Abs(clip.Y) <= clip.W * 1.001f && clip.Z >= 0 && clip.Z <= clip.W;
                // What's in a map is never culled from it.
                Assert.True(!inside || view.Reaches(face, LocalShadowMaps.LowSize, point, .01f));
                return inside;
            });
        }
    }

    [Fact]
    public void The_largest_lights_in_view_get_the_maps_and_the_nearest_of_those_the_high_ones()
    {
        var maps = new LocalShadowMaps(highLayers: 1, lowLayers: 2);
        // 10 m lights: past 20 m they're less than half the view, so take low maps.
        LocalLight[] lights = [At(new(0, 0, 60)), At(new(0, 0, 5)), At(new(0, 0, 30)), At(new(0, 0, 90)), At(new(0, 0, 8), flags: 0)];
        Draw(maps, lights);
        Assert.Equal([5f, 30f, 60f], maps.Wanted.Select(m => m.View.Position.Z));
        Assert.Equal([true, false, false], maps.Wanted.Select(m => m.High));
        Assert.NotNull(maps.Of(lights[1], Vector3.Zero));
        Assert.Null(maps.Of(lights[3], Vector3.Zero));
        Assert.Null(maps.Of(lights[4], Vector3.Zero));
        // A light no longer drawn keeps its map until another needs the layer: then the one seen longest ago goes.
        Draw(maps, [lights[1], lights[2]]);
        Assert.Equal(3, maps.Count);
        Draw(maps, [lights[1], lights[2], lights[3]]);
        Assert.Equal(3, maps.Count);
        Assert.NotNull(maps.Of(lights[3], Vector3.Zero));
        Assert.Null(maps.Of(lights[0], Vector3.Zero));
        maps.Clear();
        Assert.Equal(0, maps.Count);
        Draw(maps, lights);
        Assert.Equal(3, maps.Wanted.Count(m => m.Drawn));
    }

    [Fact]
    public void A_light_new_to_the_view_has_its_shadow_at_once_and_one_seen_without_it_fades_it_in()
    {
        var maps = new LocalShadowMaps(highLayers: 0, lowLayers: 1);
        LocalLight near = At(new(0, 0, 5)), far = At(new(0, 0, 30));
        Draw(maps, [near, far], .1f);
        Assert.Equal(1, maps.Of(near, Vector3.Zero)!.Strength);
        Assert.Null(maps.Of(far, Vector3.Zero));
        // Alone, it takes the layer, but it was in view without a shadow.
        Draw(maps, [far], .1f);
        Assert.InRange(maps.Of(far, Vector3.Zero)!.Strength, .3f, .35f);
        for (int i = 0; i < 3; i++)
            Draw(maps, [far], .1f);
        Assert.Equal(1, maps.Of(far, Vector3.Zero)!.Strength);
    }

    [Fact]
    public void Two_lights_the_same_share_a_map()
    {
        var maps = new LocalShadowMaps(highLayers: 0, lowLayers: 5);
        LocalLight light = At(new(0, 0, 5), outer: 80);
        Draw(maps, [light, light]);
        Assert.Single(maps.Wanted);
        Assert.Equal(5, maps.Of(light, Vector3.Zero)!.Layers.Distinct().Count());
    }

    // A frame's maps picked and drawn.
    private static void Draw(LocalShadowMaps maps, LocalLight[] lights, float seconds = 0)
    {
        maps.Pick(lights, Vector3.Zero, Tangent);
        foreach (LocalShadowMaps.Map map in maps.Wanted)
            maps.Take(map);
        maps.Finish(seconds);
    }

    [Fact]
    public void What_a_light_casts_a_shadow_of_leaves_the_ground_past_it_dark()
    {
        GpuDevice gpu = TestGpu.Device();
        // A 40 m square, facing up: the ground, and made small, what stands over it.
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
        var key = new WorldAssetKey(1, 2);
        var asset = GtaWorldAssets.From(key, GtaScene.Build(drawable, []), [drawable]);
        lock (gpu.Gate)
        {
            var renderer = new ViewportRenderer(gpu);
            HikariHopper.Gpu.Texture target = gpu.Device.CreateTexture(new HikariHopper.Gpu.TextureDescriptor
            {
                Usage = HikariHopper.Gpu.TextureUsage.RenderAttachment | HikariHopper.Gpu.TextureUsage.CopySrc,
                Dimension = HikariHopper.Gpu.TextureDimension.D2,
                Size = new HikariHopper.Gpu.Extent3D(64, 32, 1),
                Format = renderer.PresentFormat,
                MipLevelCount = 1,
                SampleCount = 1,
            });
            gpu.Device.PushErrorScope(HikariHopper.Gpu.ErrorFilter.Validation);
            renderer.Resize(64, 32);
            renderer.WorldShown = true;
            renderer.SetTime(23);
            // Looking down at the ground from 10 m.
            var eye = new Vector3(0, 0, 10);
            renderer.Camera.Frame(eye, 20);
            renderer.Camera.Free = true;
            renderer.Camera.Place(eye, -MathF.PI / 2, 1.5f);
            Assert.True(renderer.AddWorldAsset(asset, new HashSet<WorldAssetKey>(), long.MaxValue));
            while (renderer.HasPendingWorldUpload)
                renderer.ProcessWorldUploads();
            var ground = new WorldLodNode(new WorldEntityId(1, 0), null, key, Matrix4x4.Identity, Vector3.Zero, 30, 1000, 0, 0);
            // 2 m across, 2 m up, 2 m to a side of the lamp 4 m up: its shadow's from 2 to 6 m to that side.
            Matrix4x4 Over(float x, bool turned = false) =>
                Matrix4x4.CreateScale(.05f) * Matrix4x4.CreateRotationX(turned ? MathF.PI : 0) * Matrix4x4.CreateTranslation(x, 0, 2);
            WorldLodNode board = ground with { Id = new WorldEntityId(1, 1), Transform = Over(2), Center = new Vector3(2, 0, 2), Radius = 1.5f };
            renderer.SetWorldSelection(new WorldSelection([ground, board], [key]));
            var lamp = new LocalLight(LocalLightType.Point, new Vector3(0, 0, 4), Vector3.One, 10, 12, falloffExponent: 1);

            (float Left, float Right) Sides(LocalShadowCasters casters, float blur = 0)
            {
                renderer.SetLocalLights([lamp with { Shadow = new LocalLightShadow(casters, blur) }]);
                renderer.RenderTo(target.CreateView());
                return (Red(new Vector3(-4.6f, 0, 0)), Red(new Vector3(4.6f, 0, 0)));
            }

            float Red(Vector3 at)
            {
                Vector3 way = at - renderer.Camera.Eye;
                float along = Vector3.Dot(way, renderer.Camera.Forward) * OrbitCamera.UsualTanHalf;
                return GtaCoronaTests.HdrRed(gpu, renderer, (int)((Vector3.Dot(way, renderer.Camera.Right) / along * .25f + .5f) * 64),
                    (int)((.5f - Vector3.Dot(way, renderer.Camera.Up) / along * .5f) * 32));
            }

            const LocalShadowCasters Both = LocalShadowCasters.Static | LocalShadowCasters.Dynamic;
            var plain = Sides(LocalShadowCasters.None);
            Assert.Equal(0, renderer.LocalShadowCount);
            Assert.Equal(plain.Left, plain.Right, 2);
            var shadowed = Sides(Both);
            Assert.Equal(1, renderer.LocalShadowCount);
            Assert.Equal(6, renderer.LocalShadowsCast);
            Assert.Equal(plain.Left, shadowed.Left, 3);
            Assert.True(shadowed.Right < plain.Right * .2f, $"{shadowed.Right} in the shadow, {plain.Right} without");
            Assert.True(Sides(Both, blur: 4).Right < plain.Right * .2f);
            // Nothing changed: the maps are kept.
            Assert.Equal(6, renderer.LocalShadowsCast);
            // Moved to the other side: the shadow's there in the same frame.
            renderer.MoveWorldPlacement(board, -1, Over(-2));
            var moved = Sides(Both);
            Assert.True(moved.Left < plain.Left * .2f, $"{moved.Left} in the shadow, {plain.Left} without");
            Assert.Equal(plain.Right, moved.Right, 3);
            // Seen from behind it's no caster, so a lamp's housing doesn't put out the light inside it.
            renderer.MoveWorldPlacement(board, -1, Over(2, turned: true));
            Assert.Equal(plain.Right, Sides(Both).Right, 3);
            renderer.MoveWorldPlacement(board, -1, null);
            // Only what moves casts, or only what doesn't.
            renderer.WorldMovable = node => node.Id == board.Id;
            Assert.Equal(plain.Right, Sides(LocalShadowCasters.Static).Right, 3);
            Assert.True(Sides(LocalShadowCasters.Dynamic).Right < plain.Right * .2f);
            // Off with the sun's.
            renderer.Shadows = false;
            Assert.Equal(plain.Right, Sides(Both).Right, 3);
            var (type, message) = gpu.Device.PopErrorScopeSync(5_000_000_000);
            Assert.True(type == HikariHopper.Gpu.ErrorType.NoError, message);
            renderer.Dispose();
            target.Destroy();
        }
    }
}
