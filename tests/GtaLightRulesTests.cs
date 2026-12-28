using System.Numerics;
using System.Runtime.InteropServices;
using CommonFury.Numerics;
using CommonFury.Vertices;
using FiveFury;
using FiveFury.Drawables;
using FiveFury.Ydr;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;

namespace HikariHopper.Tests;

// GTA V's rules for a drawable's lights (GtaLightRules): where they light, their hours, fades, cones and culling planes.
public sealed class GtaLightRulesTests
{
    // On from 20:00 to 05:59, as most of the game's are.
    private const uint NightHours = 0xF0003F;

    private static WorldLightDefinition Light(byte type = 1, uint flags = 0, uint hours = GtaLightRules.AlwaysOn) =>
        new(Vector3.UnitX, -Vector3.UnitZ, Vector3.UnitY, Vector3.One, 5, 10, 2, type, -1, hours, flags, 20, 40, new Vector3(4, 0, 0), Vector3.Zero);

    private static readonly GtaLightValues NoValues = new(Vector4.Zero, 0, 0);

    private static LocalLight Apply(WorldLightDefinition definition, bool inside = false, GtaLightValues? values = null, Matrix4x4? transform = null) =>
        WorldLightBinding.ToLocal(definition, transform ?? Matrix4x4.Identity, GtaDrawableLightRules.Of(values ?? NoValues), 0, inside)!.Value;

    [Theory]
    [InlineData(12, 0)]
    [InlineData(19 + 59.5f / 60, .5f)]
    [InlineData(20, 1)]
    [InlineData(23.99f, 1)]
    [InlineData(24, 1)]
    [InlineData(5 + 59.25f / 60, .75f)]
    [InlineData(6, 0)]
    public void A_light_comes_on_and_goes_off_over_the_last_minute_before_its_hour(float hours, float expected) =>
        Assert.Equal(expected, LocalLight.TimeFade(NightHours, hours), 3);

    [Fact]
    public void A_light_is_kept_through_the_hour_before_one_it_comes_on_at()
    {
        Assert.True(GtaLightRules.OnDuring(NightHours, 19));
        Assert.True(GtaLightRules.OnDuring(NightHours, 5));
        Assert.True(GtaLightRules.OnDuring(NightHours, 23));
        Assert.False(GtaLightRules.OnDuring(NightHours, 6));
        Assert.False(GtaLightRules.OnDuring(NightHours, 18));
    }

    [Fact]
    public void A_light_fades_out_over_the_last_10_m_before_its_fade_distance_and_never_without_one()
    {
        Assert.Equal(1, LocalLight.DistanceFade(0, 5000));
        Assert.Equal(1, LocalLight.DistanceFade(50, 40));
        Assert.Equal(.5f, LocalLight.DistanceFade(50, 45), 5);
        Assert.Equal(0, LocalLight.DistanceFade(50, 50));
    }

    [Fact]
    public void A_spots_cone_is_clamped_as_the_game_clamps_it()
    {
        Assert.Equal((20f, 40f), GtaLightRules.Cone(20, 40));
        Assert.Equal((1f, 89f), GtaLightRules.Cone(0, 120));
        Assert.Equal((29f, 30f), GtaLightRules.Cone(45, 30));
        Assert.Equal((1f, 1f), GtaLightRules.Cone(0, 0));
        Assert.Equal((1f, 89f), GtaLightRules.Cone(float.NaN, float.NaN));
        // Where RedFury's rule would leave a spot out, the game draws it clamped.
        LocalLight spot = Apply(Light(type: 2) with { ConeInnerAngle = 50, ConeOuterAngle = 200 });
        Assert.Equal(MathF.Cos(50 * MathF.PI / 180), spot.InnerCos, 5);
        Assert.Equal(MathF.Cos(89 * MathF.PI / 180), spot.OuterCos, 5);
    }

    [Fact]
    public void A_light_lights_the_side_of_an_interior_its_placement_is_on_unless_it_lights_both()
    {
        Assert.Equal(LocalLightFlags.InteriorOnly, Apply(Light(flags: GtaLightRules.ExteriorOnly), inside: true).Flags);
        Assert.Equal(LocalLightFlags.ExteriorOnly, Apply(Light(flags: GtaLightRules.InteriorOnly), inside: false).Flags);
        foreach (uint both in new[] { GtaLightRules.Fx, GtaLightRules.Vehicle, GtaLightRules.Cutscene, GtaLightRules.BothInteriorAndExterior })
        {
            Assert.Equal(0u, Apply(Light(flags: both), inside: true).Flags);
            Assert.Equal(0u, Apply(Light(flags: both), inside: false).Flags);
        }
    }

    [Fact]
    public void Its_shader_flags_hours_and_fades_come_from_its_own()
    {
        LocalLight light = Apply(Light(flags: GtaLightRules.NoSpecular | GtaLightRules.DontLightAlpha | GtaLightRules.CalcFromSun | GtaLightRules.Fx,
            hours: NightHours | 1u << 26), values: new GtaLightValues(Vector4.Zero, 60, 30));
        Assert.Equal(LocalLightFlags.NoSpecular | LocalLightFlags.NoAlpha | LocalLightFlags.FromSun, light.Flags);
        Assert.Equal(NightHours, light.TimeFlags);
        Assert.Equal(60, light.FadeDistance);
        Assert.Equal(30, light.SpecularFadeDistance);
        // Another game's light has none of it.
        LocalLight other = WorldLightBinding.ToLocal(Light(flags: GtaLightRules.NoSpecular, hours: NightHours), Matrix4x4.Identity)!.Value;
        Assert.Equal(0u, other.Flags);
        Assert.Equal(GtaLightRules.AlwaysOn, other.TimeFlags);
    }

    [Fact]
    public void A_culling_plane_is_placed_with_its_light_its_offset_back_along_its_normal()
    {
        // The plane's normal along the light's x, 2 m behind it; turned a quarter round z and moved.
        var values = new GtaLightValues(new Vector4(3, 0, 0, 2), 0, 0);
        Matrix4x4 transform = Matrix4x4.CreateRotationZ(MathF.PI / 2) * Matrix4x4.CreateTranslation(10, 20, 30);
        LocalLight light = Apply(Light(flags: GtaLightRules.UseCullPlane), values: values, transform: transform);
        Assert.True(Vector3.Distance(new Vector3(10, 21, 30), light.Position) < 1e-4f);
        Vector4 plane = light.CullPlane;
        Assert.True(Vector3.Distance(Vector3.UnitY, new Vector3(plane.X, plane.Y, plane.Z)) < 1e-5f);
        Assert.Equal(-19, plane.W, 4);
        // In front of it, lit; behind it, not.
        Assert.True(Vector4.Dot(plane, new Vector4(10, 20, 30, 1)) > 0);
        Assert.True(Vector4.Dot(plane, new Vector4(10, 18, 30, 1)) < 0);
        // Not without its flag, nor on a capsule.
        Assert.Equal(Vector4.Zero, Apply(Light(), values: values, transform: transform).CullPlane);
        Assert.Equal(Vector4.Zero, Apply(Light(type: 4, flags: GtaLightRules.UseCullPlane), values: values, transform: transform).CullPlane);
    }

    [Fact]
    public void Corona_only_and_far_lod_lights_light_nothing_but_keep_their_coronas()
    {
        var node = new WorldLodNode(new(1, 0), null, new(2, 2), Matrix4x4.CreateTranslation(10, 20, 30), Vector3.Zero, 10, 100, 0, 0);
        var selection = new WorldSelection([], [node.Asset]) { Coverage = [node] };
        WorldLightDefinition[] lights = [Light(), Light(flags: GtaLightRules.CoronaOnly), Light(flags: GtaLightRules.FarLodLight)];
        var corona = new DrawableLightCorona(1, 1, 0);
        WorldLightBones bones = WorldLightBones.Carrying(lights, [corona, corona, corona], new GtaDrawableLightRules([NoValues, NoValues, NoValues]));
        WorldLightBinding outside = WorldLightBinding.Resolve(selection, _ => bones, hour: 12, interior: _ => false, coronas: true);
        Assert.Equal(LocalLightFlags.ExteriorOnly, Assert.Single(outside.Lights).Flags);
        Assert.Equal(3, outside.Coronas.Count);
        WorldLightBinding inside = WorldLightBinding.Resolve(selection, _ => bones, hour: 12, interior: _ => true);
        Assert.Equal(LocalLightFlags.InteriorOnly, Assert.Single(inside.Lights).Flags);
        Assert.Empty(inside.Coronas);
        // Another game's lights have no such flags: all three light.
        Assert.Equal(3, WorldLightBinding.Resolve(selection, _ => WorldLightBones.Carrying(lights), hour: 12).Lights.Count);
    }

    [Fact]
    public void A_gta_light_and_its_corona_are_bound_the_hour_before_it_comes_on_and_another_games_arent()
    {
        var node = new WorldLodNode(new(1, 0), null, new(2, 2), Matrix4x4.Identity, Vector3.Zero, 10, 100, 0, 0);
        var selection = new WorldSelection([], [node.Asset]) { Coverage = [node] };
        WorldLightDefinition[] night = [Light(hours: NightHours)];
        Assert.Single(WorldLightBinding.Resolve(selection, _ => WorldLightBones.Carrying(night, null, GtaDrawableLightRules.Of(NoValues)), hour: 19).Lights);
        Assert.Empty(WorldLightBinding.Resolve(selection, _ => WorldLightBones.Carrying(night), hour: 19).Lights);
        Assert.Empty(WorldLightBinding.Resolve(selection, _ => WorldLightBones.Carrying(night, null, GtaDrawableLightRules.Of(NoValues)), hour: 18).Lights);
        // Its corona fades in with it, but where it is hides no LOD light's corona until its hour.
        var corona = new DrawableLightCorona(1, 1, 0);
        WorldLightBinding before = WorldLightBinding.Resolve(selection, _ => WorldLightBones.Carrying(night, [corona], GtaDrawableLightRules.Of(NoValues)), hour: 19,
            interior: _ => false, coronas: true);
        Assert.Single(before.Lights);
        Assert.Single(before.Coronas);
        Assert.Empty(before.Positions);
        Assert.Single(WorldLightBinding.Resolve(selection, _ => WorldLightBones.Carrying(night, [corona], GtaDrawableLightRules.Of(NoValues)), hour: 20,
            interior: _ => false, coronas: true).Coronas);
    }

    [Fact]
    public void A_frame_fades_each_light_by_its_hours_and_distance_and_writes_its_plane_flags_and_specular()
    {
        Vector3 eye = new(100, 200, 300);
        var light = new LocalLight(LocalLightType.Point, eye + new Vector3(0, 10, 0), Vector3.One, 8, 4)
        {
            Flags = LocalLightFlags.ExteriorOnly | LocalLightFlags.NoAlpha,
            TimeFlags = NightHours,
            FadeDistance = 15,
            SpecularFadeDistance = 12,
            CullPlane = new Vector4(0, 0, 1, -5),
        };
        var frame = new LocalLightFrame();
        frame.Update([light], eye, Vector3.UnitY, .1f, OrbitCamera.UsualTanHalf, 1, eye, 19 + 59.5f / 60);
        Assert.Equal(1, frame.Count);
        ReadOnlySpan<float> packed = MemoryMarshal.Cast<byte, float>(frame.LightData);
        // Half on by its hours, half by its distance.
        Assert.Equal(8 * .5f * .5f, packed[4], 4);
        Assert.Equal(new Vector4(0, 0, 1, 295), new Vector4(packed[16], packed[17], packed[18], packed[19]));
        Assert.Equal(LocalLightFlags.ExteriorOnly | LocalLightFlags.NoAlpha, packed[20]);
        Assert.Equal(.2f, packed[21], 4);
        // Off at its hours, or past its fade distance, it isn't drawn.
        frame.Update([light], eye, Vector3.UnitY, .1f, OrbitCamera.UsualTanHalf, 1, eye, 12);
        Assert.Equal(0, frame.Count);
        frame.Update([light with { FadeDistance = 9 }], eye, Vector3.UnitY, .1f, OrbitCamera.UsualTanHalf, 1, eye, 23);
        Assert.Equal(0, frame.Count);
        // A light without the game's values: whole, no plane, full specular.
        frame.Update([new LocalLight(LocalLightType.Point, eye + new Vector3(0, 10, 0), Vector3.One, 8, 4)], eye, Vector3.UnitY, .1f, OrbitCamera.UsualTanHalf, 1, eye, 12);
        packed = MemoryMarshal.Cast<byte, float>(frame.LightData);
        Assert.Equal(8, packed[4]);
        Assert.Equal(0, packed[19]);
        Assert.Equal(0, packed[20]);
        Assert.Equal(1, packed[21]);
    }

    [Fact]
    public void The_shader_lights_only_the_side_and_the_front_of_its_plane_a_light_is_for()
    {
        GpuDevice gpu = TestGpu.Device();
        // A 40 m square of ground outside, facing up.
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
            // Looking straight down at the ground from 10 m.
            var eye = new Vector3(0, 0, 10);
            renderer.Camera.Frame(eye, 20);
            renderer.Camera.Free = true;
            renderer.Camera.Place(eye, -MathF.PI / 2, 1.5f);
            Assert.True(renderer.AddWorldAsset(asset, new HashSet<WorldAssetKey>(), long.MaxValue));
            while (renderer.HasPendingWorldUpload)
                renderer.ProcessWorldUploads();
            var node = new WorldLodNode(new WorldEntityId(1, 0), null, key, Matrix4x4.Identity, Vector3.Zero, 30, 1000, 0, 0);
            renderer.SetWorldSelection(new WorldSelection([node], [key]));
            var lamp = new LocalLight(LocalLightType.Point, new Vector3(0, 0, 2), Vector3.One, 10, 10, falloffExponent: 1);
            float Middle(LocalLight? light)
            {
                renderer.SetLocalLights(light is { } l ? [l] : []);
                renderer.RenderTo(target.CreateView());
                Assert.Equal(light is null ? 0 : 1, renderer.LocalLightCount);
                return GtaCoronaTests.HdrRed(gpu, renderer, 32, 16);
            }
            float dark = Middle(null);
            float lit = Middle(lamp);
            float outside = Middle(lamp with { Flags = LocalLightFlags.ExteriorOnly });
            float inside = Middle(lamp with { Flags = LocalLightFlags.InteriorOnly });
            // A plane 1 m up, facing up: the ground is behind it; 1 m down, in front.
            float behind = Middle(lamp with { CullPlane = new Vector4(0, 0, 1, -1) });
            float front = Middle(lamp with { CullPlane = new Vector4(0, 0, 1, 1) });
            var (type, message) = gpu.Device.PopErrorScopeSync(5_000_000_000);
            Assert.True(type == HikariHopper.Gpu.ErrorType.NoError, message);
            Assert.True(lit > dark + .05f, $"{lit} lit, {dark} without");
            Assert.Equal(lit, outside, 3);
            Assert.Equal(lit, front, 3);
            Assert.Equal(dark, inside, 3);
            Assert.Equal(dark, behind, 3);
            renderer.Dispose();
            target.Destroy();
        }
    }
}
