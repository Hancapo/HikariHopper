using System.Text.RegularExpressions;
using HikariHopper.Rendering;

namespace HikariHopper.Tests;

/// <summary>
/// Red Dead Redemption 2's cut-outs drawn with the game's sub-sampled alpha (Rdr2/cutout.hlsl), put together by its
/// single-pass blend (Rdr2/subsample_alpha.hlsl).
/// </summary>
public sealed partial class Rdr2CutoutTests
{
    // A tree from the installed game: its leaves are cut out with the trees' programs.
    private static (string Name, byte[] Data) Tree() =>
        Rdr2ModelTests.Find(".ydr", (name, data) => name.StartsWith("p_tree_", StringComparison.OrdinalIgnoreCase)
            && RedFury.Ydr.Ydr.Read(data).Drawable.Materials.Any(m => m.ShaderName.StartsWith("trees", StringComparison.OrdinalIgnoreCase) && m.RenderBucket == 3),
            20_000_000, ["hd_0.rpf"])
        ?? throw new InvalidOperationException("hd_0.rpf holds no tree with cut-out leaves");

    [GeneratedRegex(@"const uint (RDR2_\w+) = (\d+)u;")]
    private static partial Regex Flag();

    [Fact]
    public void The_shaders_read_the_flags_the_material_sets()
    {
        Dictionary<string, uint> flags = Flag().Matches(TestShaders.Read("Rdr2/cutout.hlsl") + TestShaders.Read("Rdr2/material.hlsl"))
            .ToDictionary(m => m.Groups[1].Value, m => uint.Parse(m.Groups[2].Value));
        Assert.Equal(Rdr2Material.SubSampledFlag, flags["RDR2_SUB_SAMPLED"]);
        Assert.Equal(Rdr2Material.TreeCutoutFlag, flags["RDR2_TREE_CUTOUT"]);
        Assert.Equal(Rdr2Material.TreeFlag, flags["RDR2_TREE"]);
        Assert.Equal(Rdr2Material.FarTreeFlag, flags["RDR2_FAR_TREE"]);
        Assert.Equal(Rdr2Material.VertexCutoutFlag, flags["RDR2_VERTEX_CUTOUT"]);
        Assert.Equal(Rdr2Material.TwoLayersFlag, flags["RDR2_TWO_LAYERS"]);
        Assert.Equal(Rdr2Material.ParallaxFlag, flags["RDR2_PARALLAX"]);
        // Clear of the flags the material already packs into the same word (bits 0 to 7).
        Assert.Equal(0u, (Rdr2Material.SubSampledFlag | Rdr2Material.TreeCutoutFlag | Rdr2Material.TreeFlag | Rdr2Material.FarTreeFlag | Rdr2Material.VertexCutoutFlag
            | Rdr2Material.TwoLayersFlag | Rdr2Material.ParallaxFlag) & 0xFF);
    }

    [Theory]
    [InlineData("standard_decal")]
    [InlineData("standard_decal_blend")]
    [InlineData("standard_decal_blend_ground")]
    [InlineData("standard_decal_ground")]
    [InlineData("standard_decal_tnt")]
    [InlineData("standard_pxm_decal")]
    [InlineData("standard_pxm_decal_ground")]
    [InlineData("standard_vehicle_decal")]
    [InlineData("trunk_nodpm_decal_blend")]
    public void A_decal_fades_by_its_vertices_as_its_program_does(string shader)
    {
        Assert.Equal("DECAL", Rdr2Material.Trait(shader, "render_pass"));
        Assert.Equal("BLEND", Rdr2Material.Trait(shader, "alpha_mode"));
        Assert.Equal("ALPHA", Rdr2Material.Trait(shader, "vertex_colour_mode"));
    }

    [Theory]
    [InlineData("terrain_decal", "HEIGHT_VERTEX")]
    [InlineData("standard_decal_hbb", "HEIGHT_VERTEX")]
    [InlineData("standard_cutout_hbb", "VERTEX_CUTOUT")]
    [InlineData("standard_pxm_decal_ground", null)]
    public void What_blends_by_its_heights_or_is_cut_out_by_its_vertices_is_told_so(string shader, string? coverage) =>
        Assert.Equal(coverage, Rdr2Material.Trait(shader, "coverage"));

    [Fact]
    public void A_trees_cut_out_leaves_are_sub_sampled_with_the_trees_ramp_and_its_solid_bark_is_not()
    {
        (string name, byte[] data) = Tree();
        DrawableScene scene = ModelContent.Read(name, data).Surfaces!;
        uint Flags(SceneMaterial material) =>
            System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(material.Rdr2().Uniforms.AsSpan())[19];
        var leaves = scene.Materials.Where(m => m is Rdr2SurfaceMaterial { Material.AlphaMode: 1 } && m.Shader.StartsWith("trees", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.NotEmpty(leaves);
        Assert.All(leaves, leaf =>
        {
            Assert.True(leaf.Rdr2().SubSampled);
            Assert.Equal(Rdr2Material.SubSampledFlag | Rdr2Material.TreeCutoutFlag,
                Flags(leaf) & (Rdr2Material.SubSampledFlag | Rdr2Material.TreeCutoutFlag));
            // Light comes through them, but not through a far tree's.
            Assert.Equal(leaf.Shader.StartsWith("trees_lod", StringComparison.OrdinalIgnoreCase) ? Rdr2Material.FarTreeFlag : Rdr2Material.TreeFlag,
                Flags(leaf) & (Rdr2Material.TreeFlag | Rdr2Material.FarTreeFlag));
        });
        Assert.All(scene.Materials.Where(m => m is Rdr2SurfaceMaterial { Material.AlphaMode: not 1 }), solid => Assert.False(solid.Rdr2().SubSampled));
    }

    [Fact]
    public void A_tree_is_put_together_in_the_viewer_without_a_GPU_error()
    {
        (string name, byte[] data) = Tree();
        DrawableScene scene = ModelContent.Read(name, data).Surfaces!;
        GpuDevice gpu = TestGpu.Device();
        const int Size = 96;
        lock (gpu.Gate)
        {
            var renderer = new ViewportRenderer(gpu);
            renderer.Resize(Size, Size);
            if (!renderer.Family<Rdr2SurfaceFamily>().Supported)
            {
                renderer.Dispose();
                Assert.Skip("This GPU binds fewer textures than RDR2's material reads");
            }
            renderer.Show(scene);
            renderer.Frame(scene.Box);
            renderer.SetTime(13);
            HikariHopper.Gpu.Texture target = gpu.Device.CreateTexture(new HikariHopper.Gpu.TextureDescriptor
            {
                Usage = HikariHopper.Gpu.TextureUsage.RenderAttachment | HikariHopper.Gpu.TextureUsage.CopySrc,
                Dimension = HikariHopper.Gpu.TextureDimension.D2,
                Size = new HikariHopper.Gpu.Extent3D(Size, Size, 1),
                Format = renderer.PresentFormat,
                MipLevelCount = 1,
                SampleCount = 1,
            });
            gpu.Device.PushErrorScope(HikariHopper.Gpu.ErrorFilter.Validation);
            HikariHopper.Gpu.TextureView view = target.CreateView();
            for (int i = 0; i < 3; i++)
                renderer.RenderTo(view);
            var (type, message) = gpu.Device.PopErrorScopeSync(5_000_000_000);
            Assert.True(type == HikariHopper.Gpu.ErrorType.NoError, message);
            target.Destroy();
            renderer.Dispose();
        }
    }
}
