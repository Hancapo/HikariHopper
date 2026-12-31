using HikariHopper.Gpu;
using HikariHopper.Textures;
using Buffer = HikariHopper.Gpu.Buffer;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;
using HikariHopper.Games.Rdr2.Rendering;

namespace HikariHopper.Games.Rdr2.Rendering.Families;

/// <summary>
/// A kind of surface Red Dead Redemption 2's models and world are drawn with: RedFury's material (Rdr2Material,
/// Rdr2/surface.hlsl's values and slots), drawn from both sides where it says, blended as a decal, its cut-outs perhaps
/// leaving their sub-sampled alpha. Its families share its surfaces' layout and group (Rdr2SurfaceFamily).
/// </summary>
internal abstract class Rdr2Family(ViewportRenderer renderer) : MaterialFamily<Rdr2SurfaceMaterial>(renderer)
{
    /// <summary>
    /// The textures RDR2's material reads in its fragment stage: its 24 slots, and Scene/light.hlsl's shadow and reflection
    /// maps. A GPU that can't bind as many draws its models' materials with GTA V's plain surface instead.
    /// </summary>
    internal const uint TextureSlots = Rdr2Material.Slots + 2;

    // Its surfaces' family, whose layout and group its others share.
    private protected Rdr2SurfaceFamily Surface => Renderer.Family<Rdr2SurfaceFamily>();

    internal override BindGroupLayout Layout => Surface.MaterialLayout;

    internal override int UniformBytes => Rdr2Material.UniformBytes;

    internal override ReadOnlySpan<byte> Uniforms(Rdr2SurfaceMaterial material, int copy) => material.Material.Uniforms;

    internal override BindGroup Group(Rdr2SurfaceMaterial material, Buffer uniforms, ulong offset) => Surface.MaterialGroup(material.Material, uniforms, offset);

    internal override IEnumerable<DictionaryTexture?> Textures(Rdr2SurfaceMaterial material) => material.Material.Textures;

    internal override WorldMeshStyle Style(Rdr2SurfaceMaterial material, bool tree) =>
        new(Water ? AlphaMode.Blend : material.Decal ? AlphaMode.Blend : material.AlphaMode, DoubleSided: material.Material.DoubleSided,
            Decal: material.Decal && !Water, Modulates: material.Modulates, SubSampled: material.Material.SubSampled);

    internal override bool Supported => Surface.DeviceBindsSlots;
}

/// <summary>
/// RDR2's surfaces (Rdr2/surface.hlsl over Rdr2/material.hlsl in the model viewer, Rdr2/world.hlsl in its world): what
/// isn't its water. Its viewer pipelines are made the first time one of its materials is shown, so GTA V's drawables
/// don't wait for its shader.
/// </summary>
internal sealed partial class Rdr2SurfaceFamily(ViewportRenderer renderer) : Rdr2Family(renderer)
{
    private bool? bindsSlots;
    private BindGroupLayout? layout;
    private Sampler? clampSampler;
    private TextureView? black;

    internal override string Name => "rdr2-world";

    internal override bool Claims(Rdr2SurfaceMaterial material) => true;

    protected override string WorldModule => "world/rdr2";

    internal override string WorldVertex => "vs_rdr2_world";

    internal override string WorldFragment => "fs_rdr2_world";

    internal override bool Occludable => true;

    // Nothing, over what grass behind it left there.
    internal override bool LeavesSubSampled => true;

    protected override (string Module, string Vertex, int[] Attributes)? MaskedCaster => ("world/rdr2-shadow-masked", "vs_world_shadow_masked", [0, 3, 5]);

    protected override string PickModule => "world/rdr2-pick";

    protected override bool PicksThroughMaterial => true;

    /// <summary>Whether the device binds as many textures as RDR2's material reads.</summary>
    internal bool DeviceBindsSlots
    {
        get
        {
            if (bindsSlots is { } known)
                return known;
            Renderer.Device.GetLimits(out Limits limits);
            bindsSlots = limits.MaxSampledTexturesPerShaderStage >= TextureSlots;
            return bindsSlots.Value;
        }
    }

    /// <summary>RDR2's material group's layout, made with its viewer pipelines when first asked for.</summary>
    internal BindGroupLayout MaterialLayout
    {
        get
        {
            CreateViewer();
            return layout!;
        }
    }

    // In the model viewer, one of RDR2's materials on a device that can bind its slots: its water among them, drawn as
    // its other surfaces.
    internal override bool ClaimsInViewer(Rdr2SurfaceMaterial material) => Supported;

    // Culled only when solid and not drawn from both sides, as RedFury's CullBackFaces.
    internal override RenderPipeline ViewerSolid(Rdr2SurfaceMaterial material, AlphaMode mode, bool culled, bool reflected) =>
        reflected ? ViewReflected! : mode == AlphaMode.Mask || material.Material.DoubleSided ? ViewDoubleSided! : ViewSolid!;

    internal override RenderPipeline ViewerBlended(SceneMaterial material, bool modulates, bool culled, bool reflected) => reflected ? ViewBlendedReflected! : modulates ? ViewModulated! : ViewBlended!;

    // Its layout, its viewer pipelines, and its cut-outs' shadow: their depth where RedFury's simple alpha test keeps
    // them (Rdr2/shadow.hlsl).
    protected override void AssignViewer()
    {
        var entries = new List<BindGroupLayoutEntry>
        {
            new()
            {
                Binding = 0,
                Visibility = ShaderStage.Vertex | ShaderStage.Fragment,
                Buffer = new BufferBindingLayout { Type = BufferBindingType.Uniform, MinBindingSize = Rdr2Material.UniformBytes },
            },
            new() { Binding = 1, Visibility = ShaderStage.Fragment, Sampler = new SamplerBindingLayout { Type = SamplerBindingType.Filtering } },
        };
        for (int slot = 0; slot < Rdr2Material.Slots; slot++)
            entries.Add(new BindGroupLayoutEntry
            {
                Binding = (uint)(slot + 2),
                // The tint palette is read per vertex.
                Visibility = slot == 12 ? ShaderStage.Vertex | ShaderStage.Fragment : ShaderStage.Fragment,
                Texture = new TextureBindingLayout { SampleType = TextureSampleType.Float, ViewDimension = TextureViewDimension.D2 },
            });
        entries.Add(new BindGroupLayoutEntry { Binding = 26, Visibility = ShaderStage.Fragment, Sampler = new SamplerBindingLayout { Type = SamplerBindingType.Filtering } });
        BindGroupLayout material = layout = Renderer.Device.CreateBindGroupLayout(new BindGroupLayoutDescriptor { Entries = [.. entries] });
        Lazy<ShaderModule> shader = Renderer.LazyModule("rdr2/surface");
        RenderPipeline Make(CullMode cull, bool blend, bool reflected, bool modulate = false) =>
            Renderer.ViewerSurfacePipeline("rdr2", shader, material, cull, blend, reflected, modulate);
        ViewSolid = Make(CullMode.Back, blend: false, reflected: false);
        ViewDoubleSided = Make(CullMode.None, blend: false, reflected: false);
        ViewBlended = ViewBlendedCulled = Make(CullMode.None, blend: true, reflected: false);
        ViewModulated = Make(CullMode.None, blend: true, reflected: false, modulate: true);
        ViewReflected = ViewDoubleSidedReflected = Make(CullMode.None, blend: false, reflected: true);
        ViewBlendedReflected = Make(CullMode.None, blend: true, reflected: true);
        ViewMaskedShadow = Renderer.ViewerMaskedShadowPipeline("rdr2-shadow-masked", "rdr2/shadow", "vs_rdr2_shadow", "fs_rdr2_shadow", material, [0, 3, 5]);
        // RedFury's clamped sampler, for the terrain's macro colour and lookup maps.
        clampSampler = Renderer.Device.CreateSampler(new SamplerDescriptor
        {
            AddressModeU = AddressMode.ClampToEdge,
            AddressModeV = AddressMode.ClampToEdge,
            AddressModeW = AddressMode.ClampToEdge,
            MagFilter = FilterMode.Linear,
            MinFilter = FilterMode.Linear,
            MipmapFilter = MipmapFilterMode.Linear,
            LodMinClamp = 0,
            LodMaxClamp = 32,
            MaxAnisotropy = 1,
        });
        black = Renderer.Solid(0, 0, 0, 255);
    }

    /// <summary>
    /// An RDR2 material's group, its values read from <paramref name="uniforms"/>: its slots as RedFury binds them, a
    /// colour slot through its sRGB view; a missing slot as RedFury fills it: a flat normal for a normal map, black for
    /// the emissive map, a checkerboard for a colour map it names that wasn't found, white otherwise.
    /// </summary>
    internal BindGroup MaterialGroup(Rdr2Material material, Buffer uniforms, ulong offset)
    {
        BindGroupLayout materialLayout = MaterialLayout;
        var entries = new List<BindGroupEntry>
        {
            new() { Binding = 0, Buffer = uniforms, Offset = offset, Size = Rdr2Material.UniformBytes },
            new() { Binding = 1, Sampler = Renderer.MaterialSampler },
        };
        for (int slot = 0; slot < Rdr2Material.Slots; slot++)
        {
            DictionaryTexture? texture = material.Textures[slot];
            TextureView? view = material.Srgb(slot) ? Renderer.SrgbView(texture) : Renderer.View(texture);
            view ??= Rdr2Material.NormalSlots.Contains(slot) ? Renderer.Flat : slot == 3 ? black! : material.RequiredTextures[slot] ? Renderer.Missing : Renderer.White;
            entries.Add(new BindGroupEntry { Binding = (uint)(slot + 2), TextureView = view });
        }
        entries.Add(new BindGroupEntry { Binding = 26, Sampler = clampSampler! });
        return Renderer.MaterialBindGroup(new BindGroupDescriptor { Layout = materialLayout, Entries = [.. entries] });
    }
}

/// <summary>
/// RDR2's grass (Rdr2/world_grass.hlsl): the plants of its batches, bending in the wind, cut out by their own alpha and seen
/// from both sides. They cast as the other cut-outs do, standing still.
/// </summary>
internal sealed class Rdr2GrassFamily(ViewportRenderer renderer) : Rdr2Family(renderer)
{
    internal override string Name => "rdr2-grass-world";

    internal override bool Claims(Rdr2SurfaceMaterial material) => material.Material.Grass;

    internal override bool ClaimsInViewer(Rdr2SurfaceMaterial material) => Supported && Claims(material);

    protected override string WorldModule => "world/rdr2-grass";

    internal override string WorldVertex => "vs_rdr2_grass_world";

    internal override string WorldFragment => "fs_rdr2_grass_world";

    internal override bool Occludable => true;

    // That it sways, which the temporal anti-aliasing goes by.
    internal override bool LeavesSubSampled => true;

    protected override (string Module, string Vertex, int[] Attributes)? MaskedCaster => ("world/rdr2-shadow-masked", "vs_world_shadow_masked", [0, 3, 5]);

    protected override string PickModule => "world/rdr2-pick";

    protected override bool PicksThroughMaterial => true;

    protected override void AssignWorld(WorldPipelineMaker pipeline) =>
        Solid = Unculled = Blended = BlendedCulled = Decal = Modulated = pipeline(CullMode.None, blend: false);

    internal override RenderPipeline ViewerSolid(Rdr2SurfaceMaterial material, AlphaMode mode, bool culled, bool reflected) => reflected ? ViewReflected! : ViewSolid!;

    protected override void AssignViewer()
    {
        BindGroupLayout layout = Layout;
        Lazy<ShaderModule> shader = Renderer.LazyModule("rdr2/grass");
        RenderPipeline Make(bool reflected) => Renderer.ViewerSurfacePipeline("rdr2_grass", shader, layout, CullMode.None, blend: false, reflected);
        ViewSolid = ViewDoubleSided = ViewBlended = ViewBlendedCulled = ViewModulated = Make(reflected: false);
        ViewReflected = ViewDoubleSidedReflected = ViewBlendedReflected = Make(reflected: true);
        ViewMaskedShadow = Surface.ViewMaskedShadow;
    }
}

/// <summary>RDR2's water (Rdr2/water.hlsl): only ever blended, over the copy of the scene behind it, and never picked.</summary>
internal sealed class Rdr2WaterFamily(ViewportRenderer renderer) : Rdr2Family(renderer)
{
    internal override string Name => "rdr2-water-world";

    internal override bool Claims(Rdr2SurfaceMaterial material) => material.Material.Water;

    internal override bool Water => true;

    internal override bool MarksMoving => true;

    // The model viewer draws its water as RDR2's other surfaces.
    internal override bool ClaimsInViewer(Rdr2SurfaceMaterial material) => false;

    protected override string WorldModule => "world/rdr2-water";

    internal override string WorldVertex => "vs_rdr2_world";

    internal override string WorldFragment => "fs_rdr2_world_water";

    protected override void AssignWorld(WorldPipelineMaker pipeline) => AssignBlendedOnly(pipeline);
}
