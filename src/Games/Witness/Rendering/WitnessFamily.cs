using HikariHopper.Gpu;
using HikariHopper.Rendering;
using Buffer = HikariHopper.Gpu.Buffer;
using GameFormat = CommonFury.Textures.TextureFormats;

namespace HikariHopper.Games.Witness;

/// <summary>The surfaces of one of The Witness' material programs.</summary>
internal sealed class WitnessFamily(ViewportRenderer renderer, string program) : MaterialFamily<WitnessSurface>(renderer)
{
    private readonly Dictionary<(CullMode Cull, bool Blend), RenderPipeline> pipelines = [];
    private BindGroupLayout? layout;

    // Drawn from both sides: their quads are seen from behind too.
    private bool BothSides => program is "foliage" or "vegetation" or "distant_foliage" or "cloud" or "water" or "pool" or "underwater";

    internal override string Name => "witness-" + program;

    internal override bool Water => program is "water" or "pool" or "waterfall" or "underwater";

    internal override bool Claims(WitnessSurface material) => material.Material.Program == program;

    internal override BindGroupLayout Layout => layout ??= Renderer.Device.CreateBindGroupLayout(new BindGroupLayoutDescriptor
    {
        Entries =
        [
            new()
            {
                Binding = 0,
                Visibility = ShaderStage.Vertex | ShaderStage.Fragment,
                Buffer = new BufferBindingLayout { Type = BufferBindingType.Uniform, MinBindingSize = WitnessMaterial.UniformBytes },
            },
            new() { Binding = 1, Visibility = ShaderStage.Vertex | ShaderStage.Fragment, Sampler = new SamplerBindingLayout { Type = SamplerBindingType.Filtering } },
            .. Enumerable.Range(2, WitnessMaterial.Slots).Select(binding => new BindGroupLayoutEntry
            {
                Binding = (uint)binding,
                // The sea's waves move its vertices.
                Visibility = ShaderStage.Vertex | ShaderStage.Fragment,
                Texture = new TextureBindingLayout { SampleType = TextureSampleType.Float, ViewDimension = TextureViewDimension.D2 },
            }),
        ],
    });

    internal override int UniformBytes => WitnessMaterial.UniformBytes;

    internal override ReadOnlySpan<byte> Uniforms(WitnessSurface material, int copy) => material.Material.Uniforms;

    internal override WorldMeshStyle Style(WitnessSurface material, bool tree) =>
        new(material.AlphaMode, DoubleSided: BothSides, Decal: material.Decal, CullsBack: !BothSides);

    protected override string WorldModule => "witness/" + program;

    internal override string WorldVertex => "vs_witness_world";

    internal override string WorldFragment => "fs_witness_world";

    protected override string PickModule => "world/pick";

    protected override (string Module, string Vertex, int[] Attributes)? MaskedCaster =>
        program switch
        {
            "foliage" or "vegetation" => ("witness/shadow-masked", "vs_world_shadow_masked", [0, 3, 5]),
            "hedge" => ("witness/shadow-hedge", "vs_world_shadow_masked", [0, 3, 5]),
            _ => null,
        };

    internal override RenderPipeline ViewerSolid(WitnessSurface material, AlphaMode mode, bool culled, bool reflected) =>
        Pipeline(BothSides ? CullMode.None : CullMode.Back, false);

    internal override RenderPipeline ViewerBlended(SceneMaterial material, bool modulates, bool culled, bool reflected) =>
        Pipeline(CullMode.None, true);

    private RenderPipeline Pipeline(CullMode cull, bool blend)
    {
        if (!pipelines.TryGetValue((cull, blend), out RenderPipeline? pipeline))
            pipelines[(cull, blend)] = pipeline = Renderer.ViewerSurfacePipeline("witness", Renderer.LazyModule(WorldModule), Layout, cull, blend, variant: WorldModule);
        return pipeline;
    }

    internal override BindGroup Group(WitnessSurface surface, Buffer uniforms, ulong offset)
    {
        var entries = new List<BindGroupEntry>
        {
            new() { Binding = 0, Buffer = uniforms, Offset = offset, Size = WitnessMaterial.UniformBytes },
            new() { Binding = 1, Sampler = Renderer.MaterialSampler },
        };
        for (int slot = 0; slot < WitnessMaterial.Slots; slot++)
        {
            var texture = surface.Material.Textures[slot];
            var view = texture is not null && GameFormat.IsSrgb(texture.Format) ? Renderer.SrgbView(texture) : Renderer.View(texture);
            entries.Add(new BindGroupEntry
            {
                Binding = (uint)(slot + 2),
                TextureView = view ?? (slot == 0 && surface.Material.ColourMissing ? Renderer.Missing : slot % 3 == 1 ? Renderer.Flat : Renderer.White),
            });
        }
        return Renderer.MaterialBindGroup(new BindGroupDescriptor { Layout = Layout, Entries = [.. entries] });
    }
}
