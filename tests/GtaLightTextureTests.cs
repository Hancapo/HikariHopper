using System.Numerics;
using System.Runtime.InteropServices;
using CommonFury.Numerics;
using CommonFury.Vertices;
using FiveFury;
using FiveFury.Drawables;
using FiveFury.Extensions;
using FiveFury.Textures;
using FiveFury.Ydr;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;
using HikariHopper.Textures;
using GameTexture = FiveFury.Textures.Texture;

namespace HikariHopper.Tests;

// GTA V's lights' projected textures: found by their key, carried to the frame and projected by the light shader.
public sealed class GtaLightTextureTests
{
    // A square texture, its left half white and its right half black, or all of one.
    private static GameTexture Texture(string name, bool? white = null)
    {
        const int Side = 16;
        var texels = new byte[Side * Side * 4];
        for (int y = 0; y < Side; y++)
            for (int x = 0; x < Side; x++)
            {
                byte value = (white ?? x < Side / 2) ? (byte)255 : (byte)0;
                texels.AsSpan((y * Side + x) * 4, 4).Fill(value);
            }
        return new GameTexture(name, Side, Side, CommonFury.Textures.TextureFormat.R8G8B8A8Unorm, 1, texels);
    }

    private static WorldLightDefinition Spot(uint flags = 0) => new(Vector3.Zero, -Vector3.UnitZ, Vector3.UnitY, Vector3.One, 4, 10, 2, 2, -1,
        GtaLightRules.AlwaysOn, flags, 30, 60, new Vector3(3, 0, 0), Vector3.Zero);

    [Fact]
    public void A_lights_texture_is_found_by_its_key_in_the_dictionaries_named_for_it()
    {
        var dictionary = new TextureDictionary();
        GameTexture projected = Texture("Prop_Light_Proj");
        dictionary.Textures.Add(projected);
        var lookup = new TextureLookup([Gta5Textures.Of(dictionary)], []);
        Assert.Same(Gta5Textures.Of(projected), lookup.FindHash(CommonFury.Hashing.Jenkins.Hash("prop_light_proj")));
        Assert.Null(lookup.FindHash(CommonFury.Hashing.Jenkins.Hash("another")));
        Assert.Null(lookup.FindHash(0));
        var attributes = new LightAttrDef { ProjectedTextureKey = CommonFury.Hashing.Jenkins.Hash("prop_light_proj") };
        Assert.Same(Gta5Textures.Of(projected), GtaLightValues.From(attributes, lookup).ProjectedTexture);
        Assert.Null(GtaLightValues.From(attributes).ProjectedTexture);
        Assert.Null(GtaLightValues.From(new LightAttrDef(), lookup).ProjectedTexture);
    }

    [Fact]
    public void A_point_or_spot_takes_its_texture_turned_by_its_placed_tangent_and_a_capsule_none()
    {
        DictionaryTexture texture = Gta5Textures.Of(Texture("proj"))!;
        var values = new GtaLightValues(Vector4.Zero, 0, 0, texture);
        Matrix4x4 turned = Matrix4x4.CreateRotationZ(MathF.PI / 2);
        LocalLight spot = WorldLightBinding.ToLocal(Spot(), turned, GtaDrawableLightRules.Of(values))!.Value;
        Assert.Same(texture, spot.ProjectedTexture);
        Assert.True(Vector3.Distance(-Vector3.UnitX, spot.Tangent) < 1e-5f);
        LocalLight point = WorldLightBinding.ToLocal(Spot() with { LightType = 1 }, Matrix4x4.Identity, GtaDrawableLightRules.Of(values))!.Value;
        Assert.Same(texture, point.ProjectedTexture);
        LocalLight capsule = WorldLightBinding.ToLocal(Spot() with { LightType = 4 }, Matrix4x4.Identity, GtaDrawableLightRules.Of(values))!.Value;
        Assert.Null(capsule.ProjectedTexture);
        Assert.Null(WorldLightBinding.ToLocal(Spot(), Matrix4x4.Identity, GtaDrawableLightRules.Of(new GtaLightValues(Vector4.Zero, 0, 0)))!.Value.ProjectedTexture);
    }

    [Fact]
    public void The_frame_writes_a_textured_lights_tangent_and_layer_and_none_without_one()
    {
        DictionaryTexture texture = Gta5Textures.Of(Texture("proj"))!;
        LocalLight light = WorldLightBinding.ToLocal(Spot(), Matrix4x4.CreateTranslation(0, 10, 0), GtaDrawableLightRules.Of(new GtaLightValues(Vector4.Zero, 0, 0, texture)))!.Value;
        var frame = new LocalLightFrame();
        frame.Update([light], Vector3.Zero, Vector3.UnitY, .1f, OrbitCamera.UsualTanHalf, 1, Vector3.Zero, 12, 0, t => ReferenceEquals(t, texture) ? 5 : -1);
        ReadOnlySpan<float> packed = MemoryMarshal.Cast<byte, float>(frame.LightData);
        Assert.Equal(new Vector4(0, 1, 0, 6), new Vector4(packed[24], packed[25], packed[26], packed[27]));
        // No layer for it, or no way to give one: lit plain.
        frame.Update([light], Vector3.Zero, Vector3.UnitY, .1f, OrbitCamera.UsualTanHalf, 1, Vector3.Zero, 12, 0, _ => -1);
        Assert.Equal(0, MemoryMarshal.Cast<byte, float>(frame.LightData)[27]);
        frame.Update([light], Vector3.Zero, Vector3.UnitY, .1f, OrbitCamera.UsualTanHalf, 1, Vector3.Zero, 12, 0);
        Assert.Equal(0, MemoryMarshal.Cast<byte, float>(frame.LightData)[27]);
    }

    [Fact]
    public void A_spot_projects_its_texture_on_the_ground_and_the_layers_keep_what_the_frame_wants()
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
            // A spot 4 m up shining straight down, its cone 60 degrees.
            LocalLight Lamp(DictionaryTexture? texture) => WorldLightBinding.ToLocal(Spot(), Matrix4x4.CreateTranslation(0, 0, 4),
                GtaDrawableLightRules.Of(new GtaLightValues(Vector4.Zero, 0, 0, texture)))!.Value;
            (int X, int Y)[] points = [(24, 16), (40, 16), (32, 10), (32, 22)];
            float[] Points(LocalLight light)
            {
                renderer.SetLocalLights([light]);
                renderer.RenderTo(target.CreateView());
                return [.. points.Select(p => GtaCoronaTests.HdrRed(gpu, renderer, p.X, p.Y))];
            }
            float[] plain = Points(Lamp(null));
            DictionaryTexture white = Gta5Textures.Of(Texture("white", true))!, black = Gta5Textures.Of(Texture("black", false))!,
                half = Gta5Textures.Of(Texture("half"))!;
            float[] whiteLit = Points(Lamp(white));
            float[] blackLit = Points(Lamp(black));
            float[] halfLit = Points(Lamp(half));
            renderer.SetLocalLights([]);
            renderer.RenderTo(target.CreateView());
            float dark = GtaCoronaTests.HdrRed(gpu, renderer, 32, 16);
            var (type, message) = gpu.Device.PopErrorScopeSync(5_000_000_000);
            Assert.True(type == HikariHopper.Gpu.ErrorType.NoError, message);
            Assert.All(plain, value => Assert.True(value > dark + .05f, $"{value} lit, {dark} without"));
            // White lets it all through, black none.
            for (int i = 0; i < points.Length; i++)
            {
                Assert.Equal(plain[i], whiteLit[i], 3);
                Assert.Equal(dark, blackLit[i], 3);
            }
            // Half and half: one side of the pool of light lit, the other not.
            Assert.True(halfLit.Max() > plain.Min() * .9f, string.Join(", ", halfLit));
            Assert.True(halfLit.Min() < dark + .2f * (plain.Max() - dark), string.Join(", ", halfLit));
            // The textures the frames wanted stay in their layers.
            Assert.Contains(white, renderer.GtaLighting().LightTexturesHeld);
            Assert.Contains(black, renderer.GtaLighting().LightTexturesHeld);
            Assert.Contains(half, renderer.GtaLighting().LightTexturesHeld);
            renderer.Dispose();
            target.Destroy();
        }
    }
}
