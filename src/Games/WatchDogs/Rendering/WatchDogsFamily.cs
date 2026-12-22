using HikariHopper.Gpu;
using HikariHopper.Rendering;
using Buffer = HikariHopper.Gpu.Buffer;

namespace HikariHopper.Games.WatchDogs;

internal sealed class WatchDogsFamily(ViewportRenderer renderer, string program, bool additive = false) : MaterialFamily<WatchDogsSurface>(renderer)
{
    private static readonly byte[] Plain = new byte[WatchDogsMaterial.UniformBytes];
    private readonly Dictionary<(string Type, CullMode Cull, bool Blend, bool Add), RenderPipeline> pipelines = [];
    private BindGroupLayout? layout;

    internal override string Name => "watchdogs-" + program + (additive ? "-add" : "");
    internal override bool WorldAdditive => additive;
    internal override bool Claims(WatchDogsSurface material) =>
        (material.Material?.Type ?? "plain") == program && (material.Material?.Additive == true) == additive;
    internal override BindGroupLayout Layout => layout ??= CreateLayout();
    internal override int UniformBytes => WatchDogsMaterial.UniformBytes;
    internal override ReadOnlySpan<byte> Uniforms(WatchDogsSurface material, int copy) => material.Material?.Uniforms ?? Plain;
    internal override WorldMeshStyle Style(WatchDogsSurface material, bool tree) =>
        new(material.AlphaMode, DoubleSided: material.Material?.DoubleSided == true || material.AlphaMode == AlphaMode.Mask,
            Decal: program == "DriverGeneric" && material.AlphaMode == AlphaMode.Blend);
    protected override string WorldModule => "watchdogs/" + program.ToLowerInvariant();
    internal override string WorldVertex => "vs_wd_world";
    internal override string WorldFragment => "fs_wd_world";
    protected override string PickModule => "world/pick";

    internal override RenderPipeline ViewerSolid(WatchDogsSurface material, AlphaMode mode, bool culled, bool reflected) =>
        Pipeline(material, mode == AlphaMode.Mask || material.Material?.DoubleSided == true, false);

    internal override RenderPipeline ViewerBlended(SceneMaterial material, bool modulates, bool culled, bool reflected) =>
        Pipeline((WatchDogsSurface)material, ((WatchDogsSurface)material).Material?.DoubleSided == true, true);

    private RenderPipeline Pipeline(WatchDogsSurface surface, bool both, bool blend)
    {
        string type = surface.Material?.Type ?? "plain";
        CullMode cull = both ? CullMode.None : CullMode.Back;
        var key = (type, cull, blend, additive);
        if (!pipelines.TryGetValue(key, out var pipeline))
        {
            string module = "watchdogs/" + type.ToLowerInvariant();
            pipelines[key] = pipeline = Renderer.ViewerSurfacePipeline("wd", Renderer.LazyModule(module), Layout,
                cull, blend, variant: module, additive: additive);
        }
        return pipeline;
    }

    private BindGroupLayout CreateLayout()
    {
        var entries = new List<BindGroupLayoutEntry>
        {
            new()
            {
                Binding = 0,
                Visibility = ShaderStage.Vertex | ShaderStage.Fragment,
                Buffer = new BufferBindingLayout { Type = BufferBindingType.Uniform, MinBindingSize = WatchDogsMaterial.UniformBytes },
            },
            new() { Binding = 1, Visibility = ShaderStage.Fragment, Sampler = new SamplerBindingLayout { Type = SamplerBindingType.Filtering } },
        };
        for (int slot = 0; slot < WatchDogsMaterial.Slots; slot++)
            entries.Add(new BindGroupLayoutEntry
            {
                Binding = (uint)(slot + 2),
                Visibility = ShaderStage.Fragment,
                Texture = new TextureBindingLayout { SampleType = TextureSampleType.Float, ViewDimension = TextureViewDimension.D2 },
            });
        entries.Add(new BindGroupLayoutEntry
        {
            Binding = WatchDogsMaterial.LightBinding,
            Visibility = ShaderStage.Vertex | ShaderStage.Fragment,
            Buffer = new BufferBindingLayout { Type = BufferBindingType.Uniform, MinBindingSize = WatchDogsLighting.Bytes },
        });
        return Renderer.Device.CreateBindGroupLayout(new BindGroupLayoutDescriptor { Entries = [.. entries] });
    }

    internal override BindGroup Group(WatchDogsSurface surface, Buffer uniforms, ulong offset)
    {
        var material = surface.Material;
        var entries = new List<BindGroupEntry>
        {
            new() { Binding = 0, Buffer = uniforms, Offset = offset, Size = WatchDogsMaterial.UniformBytes },
            new() { Binding = 1, Sampler = Renderer.MaterialSampler },
        };
        for (int slot = 0; slot < WatchDogsMaterial.Slots; slot++)
        {
            var texture = material is null ? slot == 0 ? surface.Diffuse : null : material.Textures[slot];
            var view = material is null || material.Srgb[slot] ? Renderer.SrgbView(texture) : Renderer.View(texture);
            view ??= slot == (material?.ColourSlot ?? 0) && surface.MissingTextures.Count > 0 ? Renderer.Missing : Renderer.White;
            entries.Add(new BindGroupEntry { Binding = (uint)(slot + 2), TextureView = view });
        }
        var light = Renderer.Lighting<WatchDogsLighting>().For(surface.Environment);
        entries.Add(new BindGroupEntry { Binding = WatchDogsMaterial.LightBinding, Buffer = light, Offset = 0, Size = WatchDogsLighting.Bytes });
        return Renderer.MaterialBindGroup(new BindGroupDescriptor { Layout = Layout, Entries = [.. entries] });
    }
}
