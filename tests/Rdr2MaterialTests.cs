using System.Numerics;
using System.Runtime.InteropServices;
using HikariHopper.Rendering;

namespace HikariHopper.Tests;

/// <summary>Red Dead Redemption 2's drawables drawn with RedFury's material (Rdr2/surface.hlsl), from the installed game.</summary>
public sealed class Rdr2MaterialTests
{
    // A prop carrying every texture it names: a pile of logs, standard shader, with a colour, bump and material A map.
    private static (string Name, byte[] Data) Prop() =>
        Rdr2ModelTests.Find(".ydr", (_, data) => RedFury.Ydr.Ydr.Read(data).Drawable is { EmbeddedTextures.Textures.Count: > 2 } drawable
            && !drawable.UnresolvedTextures().Any() && drawable.Materials.All(m => m.ShaderName == "standard"))
        ?? throw new InvalidOperationException("None of the archives searched holds a standard prop with its own textures");

    [Fact]
    public void Its_materials_are_RedFurys_with_their_maps_in_their_slots()
    {
        (string name, byte[] data) = Prop();
        DrawableScene scene = ModelContent.Read(name, data).Surfaces!;
        Assert.All(scene.Materials, material =>
        {
            Rdr2Material rdr2 = Assert.IsType<Rdr2SurfaceMaterial>(material).Material;
            // GTA V's plain surface over its colour and bumps, where a GPU can't bind its slots.
            SurfaceMaterial plain = SurfaceMaterial.PlainOf(material);
            Assert.True(plain.Rebuilt);
            Assert.Empty(material.MissingTextures);
            // The colour map in slot 0, as the fallback's diffuse too.
            Assert.NotNull(rdr2.Textures[0]);
            Assert.Same(rdr2.Textures[0], plain.Diffuse);
            float[] f = MemoryMarshal.Cast<byte, float>(rdr2.Uniforms.AsSpan()).ToArray();
            uint[] u = MemoryMarshal.Cast<byte, uint>(rdr2.Uniforms.AsSpan()).ToArray();
            // One layer, opaque, cut out at half, white base colour.
            Assert.Equal([1f, 1f, 1f, 1f], f[0..4]);
            Assert.Equal((.5f, 1f, 0f), (f[9], f[10], f[11]));
            // A bump map flags layer 0's normal; a material A map (SpecularTex) flags layer 0's material.
            Assert.Equal(rdr2.Textures[1] is not null ? 1u : 0u, u[16] & 1);
            Assert.Equal(rdr2.Textures[13] is not null ? 2u : 0u, u[17] & 2);
        });
    }

    [Theory]
    [InlineData("standard_2lyr", "TWO")]
    [InlineData("standard_2lyr_pxm_ground", "TWO")]
    [InlineData("standard_2lyr_procedural", "TWO")]
    [InlineData("prop_2lyr_procedural_batch", "TWO")]
    [InlineData("standard_vehicle_2lyr", "TWO")]
    [InlineData("terrain_lod_2lyr", null)]
    [InlineData("terrain_uber_2lyr_pxm_hbb", null)]
    [InlineData("standard", null)]
    public void Two_layers_are_the_2lyr_shaders_and_not_the_terrains(string shader, string? layers) =>
        Assert.Equal(layers, Rdr2Material.Trait(shader, "layers"));

    [Fact]
    public void Two_layers_blend_by_their_vertices_second_colour_and_the_control_map()
    {
        (string name, byte[] data) = Rdr2ModelTests.Find(".ydr", (_, data) => RedFury.Ydr.Ydr.Read(data).Drawable is { } drawable
            && drawable.Lods.Values.SelectMany(models => models).SelectMany(model => model.Geometries).Any(geometry =>
                drawable.Materials[geometry.MaterialIndex] is { ShaderName: "standard_2lyr" } layered && layered.Parameter("controlTextureTex")?.Texture is not null
                && geometry.Vertices.Decode(RedFury.Drawables.VertexSemantic.Colour1) is { } painted && painted.Any(colour => colour.X > .5f)))
            ?? throw new InvalidOperationException("None of the archives searched holds a two-layer model painted with its second");
        var drawable = RedFury.Ydr.Ydr.Read(data).Drawable;
        // Any texture will do: what's read is where the material keeps its constants.
        var some = new HikariHopper.Textures.DictionaryTexture("some", new CommonFury.Textures.TextureSurface(4, 4, CommonFury.Textures.TextureFormat.BC1Unorm, 1, new byte[8]));
        RedFury.Drawables.Material source = drawable.Materials.First(m => m.ShaderName == "standard_2lyr" && m.Parameter("controlTextureTex")?.Texture is not null);
        Rdr2Material material = Rdr2Material.From(source, _ => some);
        Assert.True(material.TwoLayers);
        float[] f = MemoryMarshal.Cast<byte, float>(material.Uniforms.AsSpan()).ToArray();
        Assert.Equal(source.Parameter("controlFilter")!.FloatValues()![..4], f[144..148]);
        Assert.Equal(source.Parameter("blendSoftness")!.FloatValues()![0], f[148]);
        Assert.Equal(source.Parameter("lyr1UVScale")!.FloatValues()![..2], f[62..64]);
        // One without its control map blends by the paint alone.
        Rdr2Material painted = Rdr2Material.From(source, reference => reference == source.Parameter("controlTextureTex")!.Texture ? null : some);
        Assert.True(painted.TwoLayers);
        Assert.Equal([0f, 0f, 0f, 0f], MemoryMarshal.Cast<byte, float>(painted.Uniforms.AsSpan())[144..148].ToArray());
    }

    [Theory]
    [InlineData("standard_pxm", true)]
    [InlineData("standard_dirt_pxm_ground", true)]
    [InlineData("standard_2lyr_pxm", true)]
    [InlineData("standard_pxm_decal_ground", true)]
    [InlineData("normal_spec_pxm_tnt", true)]
    [InlineData("terrain_decal", true)]
    [InlineData("terrain_uber_4lyr_pxm_hbb", true)]
    [InlineData("terrain_uber_4lyr_spx_dm_hbb_1121", true)]
    [InlineData("terrain_uber_4lyr_mud_dm_hbb", true)]
    [InlineData("terrain_uber_4lyr_snow_dm_hbb", false)]
    [InlineData("terrain_uber_4lyr", false)]
    [InlineData("standard_dpm", false)]
    [InlineData("standard", false)]
    public void Parallax_is_the_shaders_whose_programs_march_heights(string shader, bool parallax) =>
        Assert.Equal(parallax, Rdr2Material.Trait(shader, "parallax") is not null);

    [Theory]
    [InlineData("standard_pxm", null, null)]
    [InlineData("standard_tnt_pxm", "GREEN", null)]
    [InlineData("normal_pxm", "RED", null)]
    [InlineData("terrain_uber_4lyr_pxm", null, "ALL")]
    [InlineData("terrain_uber_4lyr_mud_dm_hbb", null, "ALL")]
    [InlineData("terrain_uber_4lyr_pxm_hbb", null, null)]
    public void Heights_come_from_where_each_program_reads_them(string shader, string? channel, string? layers)
    {
        Assert.Equal(channel, Rdr2Material.Trait(shader, "parallax_channel"));
        Assert.Equal(layers, Rdr2Material.Trait(shader, "parallax_layers"));
    }

    [Fact]
    public void A_model_with_heights_marches_them_as_far_as_its_vertices_say()
    {
        static bool Heights(RedFury.Drawables.Material m) => m.ShaderName is "standard_pxm" or "standard_dirt_pxm" && m.Parameter("SpecularTex2")?.Texture is not null
            && m.Parameter("heightScale")?.FloatValues() is [> 0, ..];
        (string name, byte[] data) = Rdr2ModelTests.Find(".ydr", (_, data) => RedFury.Ydr.Ydr.Read(data).Drawable is { } drawable
            && drawable.Materials.Count == 1 && Heights(drawable.Materials[0])
            && drawable.Lods.Values.SelectMany(models => models).SelectMany(model => model.Geometries).All(geometry => geometry.Vertices.Decode(RedFury.Drawables.VertexSemantic.TexCoord2) is not null))
            ?? throw new InvalidOperationException("None of the archives searched holds a model of a material with heights alone");
        RedFury.Drawables.Material source = RedFury.Ydr.Ydr.Read(data).Drawable.Materials[0];
        var some = new HikariHopper.Textures.DictionaryTexture("some", new CommonFury.Textures.TextureSurface(4, 4, CommonFury.Textures.TextureFormat.BC1Unorm, 1, new byte[8]));
        Rdr2Material material = Rdr2Material.From(source, _ => some);
        Assert.True(material.Parallax);
        float[] f = MemoryMarshal.Cast<byte, float>(material.Uniforms.AsSpan()).ToArray();
        Assert.Equal((source.Parameter("heightScale")!.FloatValues()![0], source.Parameter("heightBias")!.FloatValues()![0]), (f[156], f[157]));
        Assert.Equal([0f, 0f, 1f], f[164..167]);
        // Without the map its heights are in, there's nothing to march.
        Assert.False(Rdr2Material.From(source, reference => reference == source.Parameter("SpecularTex2")!.Texture ? null : some).Parallax);
    }

    [Fact]
    public void Its_vertices_carry_the_colour_and_tint_coordinate_RedFurys_program_reads()
    {
        (string name, byte[] data) = Prop();
        DrawableScene scene = ModelContent.Read(name, data).Surfaces!;
        // The tint palette's coordinate is the first colour's blue, in the second colour's red.
        Assert.All(scene.Vertices, vertex => Assert.Equal((vertex.Colour0 >> 16) & 0xFF, vertex.Colour1 & 0xFF));
    }

    [Fact]
    public void It_is_drawn_with_RedFurys_material_without_a_GPU_error()
    {
        (string name, byte[] data) = Prop();
        DrawableScene scene = ModelContent.Read(name, data).Surfaces!;
        GpuDevice gpu = TestGpu.Device();
        var errors = new List<string>();
        Action<string> listen = message =>
        {
            lock (errors)
                errors.Add(message);
        };
        gpu.Listen(listen);
        const int Size = 64;
        byte[] Draw(DrawableScene? drawn, out bool rdr2)
        {
            lock (gpu.Gate)
            {
                var renderer = new ViewportRenderer(gpu);
                renderer.Resize(Size, Size);
                if (drawn is not null)
                    renderer.Show(drawn);
                else
                    renderer.Show(new ViewportMesh(Vector3.Zero));
                renderer.Frame(scene.Box);
                renderer.SetTime(13);
                rdr2 = renderer.Family<Rdr2SurfaceFamily>().Supported;
                HikariHopper.Gpu.Texture target = gpu.Device.CreateTexture(new HikariHopper.Gpu.TextureDescriptor
                {
                    Usage = HikariHopper.Gpu.TextureUsage.RenderAttachment | HikariHopper.Gpu.TextureUsage.CopySrc,
                    Dimension = HikariHopper.Gpu.TextureDimension.D2,
                    Size = new HikariHopper.Gpu.Extent3D(Size, Size, 1),
                    Format = renderer.PresentFormat,
                    MipLevelCount = 1,
                    SampleCount = 1,
                });
                HikariHopper.Gpu.TextureView view = target.CreateView();
                for (int i = 0; i < 4; i++)
                    renderer.RenderTo(view);
                HikariHopper.Gpu.Buffer readback = gpu.Device.CreateBuffer(new HikariHopper.Gpu.BufferDescriptor
                {
                    Size = Size * Size * 4,
                    Usage = HikariHopper.Gpu.BufferUsage.CopyDst | HikariHopper.Gpu.BufferUsage.MapRead,
                });
                HikariHopper.Gpu.CommandEncoder encoder = gpu.Device.CreateCommandEncoder();
                encoder.CopyTextureToBuffer(new HikariHopper.Gpu.TexelCopyTextureInfo { Texture = target },
                    new HikariHopper.Gpu.TexelCopyBufferInfo { Buffer = readback, Layout = new HikariHopper.Gpu.TexelCopyBufferLayout { BytesPerRow = Size * 4, RowsPerImage = Size } },
                    new HikariHopper.Gpu.Extent3D(Size, Size, 1));
                gpu.Queue.Submit(encoder.Finish());
                readback.MapSync(HikariHopper.Gpu.MapMode.Read);
                byte[] pixels = readback.GetConstMappedRange<byte[], byte>(0, Size * Size * 4, span => span.ToArray());
                readback.Unmap();
                readback.Destroy();
                target.Destroy();
                renderer.Dispose();
                return pixels;
            }
        }
        byte[] empty = Draw(null, out _);
        byte[] drawn = Draw(scene, out bool supported);
        GC.KeepAlive(listen);
        if (!supported)
            Assert.Skip("This GPU binds fewer textures than RDR2's material reads");
        lock (errors)
            Assert.Empty(errors);
        // The prop covers the middle of the view.
        int at = (Size / 2 * Size + Size / 2) * 4;
        Assert.NotEqual(empty[at..(at + 3)], drawn[at..(at + 3)]);
    }
}
