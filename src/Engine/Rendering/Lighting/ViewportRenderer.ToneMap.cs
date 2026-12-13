using HikariHopper.Gpu;

namespace HikariHopper.Rendering;

// The tone map (Post/tonemap.wgsl), blended premultiplied over the backdrop; it reads the HDR target filtered at a render
// scale other than one. The engine's grades nothing (Post/grade_none.wgsl); a game that grades its own way has its own
// module (GameLighting.ToneMapModule), with its own entries in its own group, drawn while its world is shown.
internal sealed partial class ViewportRenderer
{
    // A tone map's group layout (the engine's entries, then its game's), its pipeline, and its group, made again with
    // the HDR targets.
    private sealed class ToneMapPass(GameLighting? owner, BindGroupLayout layout, RenderPipeline pipeline)
    {
        internal GameLighting? Owner { get; } = owner;
        internal BindGroupLayout Layout { get; } = layout;
        internal RenderPipeline Pipeline { get; } = pipeline;
        internal BindGroup? Group { get; set; }
    }

    // The engine's first, then each game's.
    private ToneMapPass[] toneMapPasses = [];

    // The shown world's game's, or the engine's.
    private ToneMapPass ShownToneMap => toneMapPasses.FirstOrDefault(pass => pass.Owner?.PostShown == true) ?? toneMapPasses[0];

    private ToneMapPass CreateToneMap(GameLighting? owner, string module)
    {
        BindGroupLayout layout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor
        {
            Entries =
            [
                new BindGroupLayoutEntry
                {
                    Binding = 0,
                    Visibility = ShaderStage.Fragment,
                    Texture = new TextureBindingLayout { SampleType = TextureSampleType.Float, ViewDimension = TextureViewDimension.D2 },
                },
                new BindGroupLayoutEntry
                {
                    Binding = 1,
                    Visibility = ShaderStage.Fragment,
                    Buffer = new BufferBindingLayout { Type = BufferBindingType.ReadOnlyStorage, MinBindingSize = MeasuredBytes },
                },
                new BindGroupLayoutEntry
                {
                    Binding = 2,
                    Visibility = ShaderStage.Fragment,
                    Texture = new TextureBindingLayout { SampleType = TextureSampleType.Float, ViewDimension = TextureViewDimension.D2 },
                },
                new BindGroupLayoutEntry { Binding = 3, Visibility = ShaderStage.Fragment, Sampler = new SamplerBindingLayout { Type = SamplerBindingType.Filtering } },
                // Its game's own (GameLighting).
                .. owner?.ToneMapLayoutEntries ?? [],
            ],
        });
        Lazy<ShaderModule> shader = new(() => device.CreateShaderModuleWGSL(new ShaderModuleWGSLDescriptor { Label = module, Code = Module(module) }));
        RenderPipeline pipeline = gpu.Pipeline(owner is null ? $"tonemap/{viewFormat}" : $"{module}/{viewFormat}", () => device.CreateRenderPipelineSync(new RenderPipelineDescriptor
        {
            Layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = [sceneLayout, layout, lightLayout] }),
            Vertex = new VertexState { Module = shader.Value, EntryPoint = "vs_tonemap" },
            Fragment = new FragmentState
            {
                Module = shader.Value,
                EntryPoint = "fs_tonemap",
                Targets = new[]
                {
                    new ColorTargetState
                    {
                        Format = viewFormat,
                        Blend = new BlendState
                        {
                            Color = new BlendComponent { Operation = BlendOperation.Add, SrcFactor = BlendFactor.One, DstFactor = BlendFactor.OneMinusSrcAlpha },
                            Alpha = new BlendComponent { Operation = BlendOperation.Add, SrcFactor = BlendFactor.One, DstFactor = BlendFactor.OneMinusSrcAlpha },
                        },
                        WriteMask = ColorWriteMask.All,
                    },
                },
            },
        }));
        return new ToneMapPass(owner, layout, pipeline);
    }
}
