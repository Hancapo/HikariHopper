using System.Numerics;
using CommonFury.Vertices;
using FiveFury;
using FiveFury.Drawables;
using FiveFury.Ydr;
using HikariHopper.Rendering;
using HikariHopper.Tests.Textures;

namespace HikariHopper.Tests;

// GTA V's decals that write only part of the game's G-buffer: decal_normal_only, distance_map and decal_dirt.
public sealed class GtaDecalTests
{
    // A flat square, facing up, at a height: a shader's material with its textures and values, its vertices white.
    private static FiveFury.Drawables.Drawable Square(float size, float height, string shader, Action<DrawableMaterialInput>? setup = null,
        IEnumerable<FiveFury.Textures.Texture>? textures = null, Vector4? colour = null)
    {
        Vector3[] positions = [new(-size, -size, height), new(size, -size, height), new(size, size, height), new(-size, size, height)];
        var mesh = new DrawableMeshInput(positions, [0, 1, 2, 0, 2, 3], "surface");
        mesh.SetChannel(VertexSemantic.Normal, [.. Enumerable.Repeat(Vector4.UnitZ, 4)]);
        mesh.SetChannel(VertexSemantic.Tangent, [.. Enumerable.Repeat(new Vector4(1, 0, 0, 1), 4)]);
        mesh.SetChannel(VertexSemantic.Color0, [.. Enumerable.Repeat(colour ?? Vector4.One, 4)]);
        mesh.SetChannel(VertexSemantic.TexCoord0, [new(0, 1, 0, 0), new(1, 1, 0, 0), new(1, 0, 0, 0), new(0, 0, 0, 0)]);
        var builder = new DrawableBuilder { Name = "square" };
        foreach (FiveFury.Textures.Texture texture in textures ?? [])
            builder.AdditionalTextures.Add(texture);
        var material = new DrawableMaterialInput { Name = "surface", Shader = shader };
        setup?.Invoke(material);
        builder.Materials.Add(material);
        var model = new DrawableModelInput();
        model.Meshes.Add(mesh);
        builder.Models.Add(model);
        return Ydr.Read(new Ydr(builder.Build(GameTarget.Legacy), GameTarget.Legacy).Write()).Drawable;
    }

    // A distance field half in (its left columns whole), half out.
    private static FiveFury.Textures.Texture HalfField()
    {
        byte[] pixels = new byte[4 * 4 * 4];
        for (int y = 0; y < 4; y++)
            for (int x = 0; x < 4; x++)
            {
                byte value = x < 2 ? (byte)255 : (byte)0;
                pixels.AsSpan((y * 4 + x) * 4, 4).Fill(value);
            }
        return new FiveFury.Textures.Texture("field", 4, 4, CommonFury.Textures.TextureFormat.B8G8R8A8Unorm, 1, pixels);
    }

    private static FiveFury.Drawables.Drawable DistanceMap(float size = 2, float height = .01f) => Square(size, height, "distance_map", material =>
    {
        material.Textures["distanceMapSampler"] = new FiveFury.Textures.TextureReference("field");
        material.Parameters["fillColor"] = [0, 0, 1, 0];
    }, [HalfField()]);

    // A baked shadow, black by its vertices: its map's left half red (all there), its right half clear of red, all of it opaque.
    private static FiveFury.Drawables.Drawable Dirt(float size = 8, float height = .01f) => Square(size, height, "decal_dirt", material =>
    {
        material.Textures["DiffuseSampler"] = new FiveFury.Textures.TextureReference("mask");
        material.Parameters["dirtDecalMask"] = [1, 0, 0, 0];
    }, [new FiveFury.Textures.Texture("mask", 4, 4, CommonFury.Textures.TextureFormat.B8G8R8A8Unorm, 1,
        [.. Enumerable.Range(0, 16).SelectMany(i => i % 4 < 2 ? new byte[] { 0, 0, 255, 255 } : [0, 0, 0, 255])])], new Vector4(0, 0, 0, 1));

    // A normal map bending the normal well away from straight out along X, its alpha whole.
    private static FiveFury.Drawables.Drawable NormalOnly(float size = 2, float height = .01f) => Square(size, height, "decal_normal_only", material =>
    {
        material.Textures["BumpSampler"] = new FiveFury.Textures.TextureReference("bent");
        material.Textures["DiffuseSampler"] = new FiveFury.Textures.TextureReference("white");
    }, [TextureTestKit.Bgra("bent", 4, 4, [128, 128, 255, 255]), TextureTestKit.Bgra("white", 4, 4, [255, 255, 255, 255])]);

    [Fact]
    public void The_decals_that_write_part_of_the_game_s_G_buffer_are_told_apart()
    {
        SurfaceMaterial field = (SurfaceMaterial)Assert.Single(GtaScene.Build(DistanceMap(), []).Materials);
        Assert.True(field.Rebuilt);
        Assert.True(field.Decal);
        Assert.Equal(DecalKind.DistanceMap, field.DecalKind);
        Assert.False(field.Modulates);
        Assert.NotNull(field.Diffuse);
        Assert.Equal([2f, 0, 0, 1], field.Uniforms[120..124]);
        SurfaceMaterial bent = (SurfaceMaterial)Assert.Single(GtaScene.Build(NormalOnly(), []).Materials);
        Assert.True(bent.Decal);
        Assert.Equal(DecalKind.NormalOnly, bent.DecalKind);
        Assert.True(bent.Modulates);
        Assert.Equal(1, bent.Uniforms[120]);
        SurfaceMaterial dirt = (SurfaceMaterial)Assert.Single(GtaScene.Build(Dirt(), []).Materials);
        Assert.Equal(DecalKind.Dirt, dirt.DecalKind);
        Assert.True(dirt.Modulates);
        Assert.Equal([3f, 1, 0, 0], dirt.Uniforms[120..124]);
    }

    // Looking straight down from 10 m at noon at a 40 m square of ground (white, or a deep blue), with (or without) a
    // decal over its middle: the HDR red at the frame's pixels asked for.
    private static float[] Frame(FiveFury.Drawables.Drawable? decal, (int X, int Y)[] pixels, bool blue = false)
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            var renderer = new ViewportRenderer(gpu);
            HikariHopper.Gpu.Texture target = gpu.Device.CreateTexture(new HikariHopper.Gpu.TextureDescriptor
            {
                Usage = HikariHopper.Gpu.TextureUsage.RenderAttachment,
                Dimension = HikariHopper.Gpu.TextureDimension.D2,
                Size = new HikariHopper.Gpu.Extent3D(64, 32, 1),
                Format = renderer.PresentFormat,
                MipLevelCount = 1,
                SampleCount = 1,
            });
            gpu.Device.PushErrorScope(HikariHopper.Gpu.ErrorFilter.Validation);
            renderer.Resize(64, 32);
            renderer.WorldShown = true;
            renderer.SetTime(13);
            var eye = new Vector3(0, 0, 10);
            renderer.Camera.Frame(eye, 20);
            renderer.Camera.Free = true;
            renderer.Camera.Place(eye, -MathF.PI / 2, 1.5f);
            var nodes = new List<HikariHopper.Rendering.World.WorldLodNode>();
            var keys = new List<HikariHopper.Rendering.World.WorldAssetKey>();
            void Add(FiveFury.Drawables.Drawable drawable, uint hash)
            {
                var key = new HikariHopper.Rendering.World.WorldAssetKey(hash, 2);
                Assert.True(renderer.AddWorldAsset(GtaWorldAssets.From(key, GtaScene.Build(drawable, []), [drawable]),
                    new HashSet<HikariHopper.Rendering.World.WorldAssetKey>(), long.MaxValue));
                while (renderer.HasPendingWorldUpload)
                    renderer.ProcessWorldUploads();
                nodes.Add(new HikariHopper.Rendering.World.WorldLodNode(new HikariHopper.Rendering.World.WorldEntityId(1, (int)hash), null, key, Matrix4x4.Identity, Vector3.Zero, 30, 1000, 0, 0));
                keys.Add(key);
            }
            Add(blue ? Square(20, 0, "default", material => material.Textures["DiffuseSampler"] = new FiveFury.Textures.TextureReference("blue"),
                [TextureTestKit.Bgra("blue", 4, 4, [255, 40, 40, 255])]) : Square(20, 0, "default"), 1);
            if (decal is not null)
                Add(decal, 2);
            renderer.SetWorldSelection(new HikariHopper.Rendering.World.WorldSelection([.. nodes], [.. keys]));
            for (int i = 0; i < 3; i++)
                renderer.RenderTo(target.CreateView());
            float[] red = [.. pixels.Select(pixel => GtaCoronaTests.HdrRed(gpu, renderer, pixel.X, pixel.Y))];
            var (type, message) = gpu.Device.PopErrorScopeSync(5_000_000_000);
            Assert.True(type == HikariHopper.Gpu.ErrorType.NoError, message);
            renderer.Dispose();
            target.Destroy();
            return red;
        }
    }

    [Fact]
    public void A_distance_map_lays_its_fill_colour_where_its_field_is_over_half_and_leaves_the_rest()
    {
        // Blue over white ground, 16 m across, so its edge is sharp (the game softens it over ten times the UVs' change
        // to the next pixel): left of the middle the field is whole, so the red goes; right of it nought, so it stays.
        (int, int)[] pixels = [(20, 16), (44, 16)];
        float[] bare = Frame(null, pixels), laid = Frame(DistanceMap(size: 8), pixels);
        Assert.True(laid[0] < bare[0] * .1f, $"{laid[0]} with the fill, {bare[0]} without");
        Assert.Equal(bare[1], laid[1], 3);
    }

    [Fact]
    public void A_dirt_decal_darkens_what_it_lies_on_where_its_mask_is_and_leaves_the_rest()
    {
        // Its map says how much, not what colour: where it's red the ground goes black, and where it's black stays as it was.
        (int, int)[] pixels = [(20, 16), (44, 16)];
        float[] bare = Frame(null, pixels), laid = Frame(Dirt(), pixels);
        Assert.True(laid[0] < bare[0] * .05f, $"{laid[0]} under the dirt, {bare[0]} without");
        Assert.Equal(bare[1], laid[1], 3);
    }

    [Fact]
    public void A_normal_only_decal_darkens_or_lightens_what_it_lies_on_as_its_normal_turns_from_the_light()
    {
        // Over deep blue ground: what's beneath keeps its colour, only less lit (a decal painted over it would whiten it).
        (int, int)[] pixels = [(32, 16), (2, 2)];
        float[] bare = Frame(null, pixels, blue: true), bent = Frame(NormalOnly(), pixels, blue: true);
        // Its normal turned from straight up: the noon sun gives the ground under it less light, but not none.
        Assert.True(bent[0] < bare[0] * .95f && bent[0] > bare[0] * .05f, $"{bent[0]} under the decal, {bare[0]} without");
        // Past it, the ground as it was.
        Assert.Equal(bare[1], bent[1], 3);
    }
}
