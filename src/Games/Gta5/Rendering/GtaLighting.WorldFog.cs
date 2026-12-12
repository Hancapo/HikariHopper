using System.Numerics;
using HikariHopper.Gpu;
using Buffer = HikariHopper.Gpu.Buffer;
using HikariHopper.Rendering;

namespace HikariHopper.Games.Gta5.Rendering;

// GTA V's fog over its world (Gta5/world_fog_pass.wgsl), as the game fogs it: once the world's solid surfaces and decals
// are drawn, its fog rays at half the frame's size (with the sun's shadow), blurred across and down, then a pass over
// the frame blends the fog along each pixel's ray over it; then the water and the blended surfaces are drawn, each
// fogging itself. The fog's constants are the sky's (GtaSky.Fog) and the timecycle's fog rays (GtaSky.FogRays), given
// to the world's shaders through the light groups (bindings 9 and 10, Gta5/world_fog.wgsl); with no world's sky, none.
internal sealed partial class GtaLighting
{
    /// <summary>The world's fog's constants: Gta5/world_fog.wgsl's WorldFog.</summary>
    private const int WorldFogBytes = GtaSky.FogBytes + 16;

    // The fog rays' map: how much of each ray the sun reaches, and its depth.
    private const TextureFormat FogRayFormat = TextureFormat.RG16Float;

    private Buffer? worldFogBuffer;
    private BindGroupLayout? worldFogLayout, fogRayBlurLayout;
    private BindGroup? worldFogGroup, fogRayAcrossGroup, fogRayDownGroup;
    private TextureView? worldFogDepth;
    private RenderPipeline? worldFogPipeline, fogRayPipeline, fogRayAcross, fogRayDown;
    // The rays as marched, blurred across, then down: the last is what the light groups bind.
    private Texture? fogRayMarched, fogRayAcrossMap, fogRayMap, fogRayPlaceholder;
    private TextureView? fogRayMarchedView, fogRayAcrossView, fogRayMapView;
    private readonly Vector4[] worldFogValues = new Vector4[WorldFogBytes / 16];

    /// <summary>Whether the world's fog has been drawn, and whether the last fog drew its rays; for tests.</summary>
    internal bool WorldFogged { get; private set; }

    internal bool WorldFogRays { get; private set; }

    // The fog's constants the light groups bind: none until a world's sky is shown.
    private void CreateWorldFogBuffer()
    {
        worldFogBuffer ??= device.CreateBuffer(new BufferDescriptor { Size = WorldFogBytes, Usage = BufferUsage.Uniform | BufferUsage.CopyDst });
        ClearWorldFog();
    }

    internal void ClearWorldFog()
    {
        if (worldFogBuffer is null)
            return;
        GtaSky.NoFog(worldFogValues);
        worldFogValues[GtaSky.FogVectors] = Vector4.Zero;
        queue.WriteBuffer(worldFogBuffer, 0, (ReadOnlySpan<Vector4>)worldFogValues);
    }

    // The frame's fog: the sky's fog constants, just written, and the fog rays' at this hour.
    internal void WriteWorldFog(ReadOnlySpan<Vector4> skyValues)
    {
        skyValues.Slice(GtaSky.FogStart, GtaSky.FogVectors).CopyTo(worldFogValues);
        worldFogValues[GtaSky.FogVectors] = GtaSky.FogRays(renderer.Hours, renderer.TimecycleSample);
        queue.WriteBuffer(worldFogBuffer!, 0, (ReadOnlySpan<Vector4>)worldFogValues);
    }

    // The fog rays' maps, at half the HDR target's size; and the light groups' stand-in before they exist.
    private void CreateFogRayTargets()
    {
        fogRayMarched?.Destroy();
        fogRayAcrossMap?.Destroy();
        fogRayMap?.Destroy();
        var size = new Extent3D((uint)(renderer.HdrWidth + 1) / 2, (uint)(renderer.HdrHeight + 1) / 2, 1);
        Texture Target() => device.CreateTexture(new TextureDescriptor
        {
            Usage = TextureUsage.RenderAttachment | TextureUsage.TextureBinding,
            Dimension = TextureDimension.D2,
            Size = size,
            Format = FogRayFormat,
            MipLevelCount = 1,
            SampleCount = 1,
        });
        fogRayMarched = Target();
        fogRayAcrossMap = Target();
        fogRayMap = Target();
        fogRayMarchedView = fogRayMarched.CreateView();
        fogRayAcrossView = fogRayAcrossMap.CreateView();
        fogRayMapView = fogRayMap.CreateView();
        fogRayAcrossGroup = fogRayDownGroup = null;
    }

    private TextureView FogRayView()
    {
        if (fogRayMapView is { } view)
            return view;
        fogRayPlaceholder ??= device.CreateTexture(new TextureDescriptor
        {
            Usage = TextureUsage.TextureBinding,
            Dimension = TextureDimension.D2,
            Size = new Extent3D(1, 1, 1),
            Format = FogRayFormat,
            MipLevelCount = 1,
            SampleCount = 1,
        });
        return fogRayPlaceholder.CreateView();
    }

    /// <summary>
    /// The fog's pipelines: the fog rays, their blurs, and the pass over the frame, blended by the fog's amount into
    /// colour only, reading the depth it's attached to. With <paramref name="prepare"/>, they only start compiling in
    /// the background.
    /// </summary>
    internal void CreateWorldFogPipeline(bool prepare = false)
    {
        if (worldFogPipeline is not null)
            return;
        worldFogLayout ??= device.CreateBindGroupLayout(new BindGroupLayoutDescriptor
        {
            Entries =
            [
                new BindGroupLayoutEntry
                {
                    Binding = 0,
                    Visibility = ShaderStage.Fragment,
                    Texture = new TextureBindingLayout { SampleType = TextureSampleType.Depth, ViewDimension = TextureViewDimension.D2 },
                },
            ],
        });
        fogRayBlurLayout ??= device.CreateBindGroupLayout(new BindGroupLayoutDescriptor
        {
            Entries =
            [
                new BindGroupLayoutEntry
                {
                    Binding = 0,
                    Visibility = ShaderStage.Fragment,
                    Texture = new TextureBindingLayout { SampleType = TextureSampleType.Float, ViewDimension = TextureViewDimension.D2 },
                },
                new BindGroupLayoutEntry { Binding = 1, Visibility = ShaderStage.Fragment, Sampler = new SamplerBindingLayout { Type = SamplerBindingType.Filtering } },
            ],
        });
        Lazy<ShaderModule> module = new(() => device.CreateShaderModuleWGSL(new ShaderModuleWGSLDescriptor
        {
            Label = "gta5/world-fog", Code = ViewportRenderer.Module("gta5/world-fog"),
        }));
        PipelineLayout lit = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = [renderer.SceneLayout, worldFogLayout, renderer.LightLayout!] });
        PipelineLayout blur = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = [renderer.SceneLayout, fogRayBlurLayout] });
        RenderPipelineDescriptor Describe(PipelineLayout layout, string fragment, TextureFormat format, BlendState? blend, ColorWriteMask mask,
            DepthStencilState? depth) => new()
        {
            Layout = layout,
            Vertex = new VertexState { Module = module.Value, EntryPoint = "vs_gta_world_fog" },
            Primitive = new PrimitiveState { Topology = PrimitiveTopology.TriangleList, CullMode = CullMode.None },
            Fragment = new FragmentState
            {
                Module = module.Value,
                EntryPoint = fragment,
                // The fog is drawn in the world's HDR pass, its rays into their own target.
                Targets = format == ViewportRenderer.HdrFormat ? ViewportRenderer.HdrTargets(new ColorTargetState { Format = format, Blend = blend, WriteMask = mask })
                    : [new ColorTargetState { Format = format, Blend = blend, WriteMask = mask }],
            },
            DepthStencil = depth,
        };
        // As the game's depthFXBlendState: by the fog's amount, colour alone.
        var byAmount = new BlendState
        {
            Color = new BlendComponent { Operation = BlendOperation.Add, SrcFactor = BlendFactor.SrcAlpha, DstFactor = BlendFactor.OneMinusSrcAlpha },
            Alpha = new BlendComponent { Operation = BlendOperation.Add, SrcFactor = BlendFactor.Zero, DstFactor = BlendFactor.One },
        };
        RenderPipeline fog = renderer.Compile("gta-world-fog", () => Describe(lit, "fs_gta_world_fog", ViewportRenderer.HdrFormat, byAmount,
            ColorWriteMask.Red | ColorWriteMask.Green | ColorWriteMask.Blue,
            new DepthStencilState { Format = ViewportRenderer.DepthFormat, DepthWriteEnabled = OptionalBool.False, DepthCompare = CompareFunction.Always }), prepare);
        RenderPipeline rays = renderer.Compile("gta-fog-rays", () => Describe(lit, "fs_gta_fog_rays", FogRayFormat, null, ColorWriteMask.All, null), prepare);
        RenderPipeline across = renderer.Compile("gta-fog-rays-across", () => Describe(blur, "fs_gta_fog_rays_across", FogRayFormat, null, ColorWriteMask.All, null),
            prepare);
        RenderPipeline down = renderer.Compile("gta-fog-rays-down", () => Describe(blur, "fs_gta_fog_rays_down", FogRayFormat, null, ColorWriteMask.All, null),
            prepare);
        if (prepare)
            return;
        (worldFogPipeline, fogRayPipeline, fogRayAcross, fogRayDown) = (fog, rays, across, down);
    }

    // The fog's depth group, made again only when the depth is (a resize).
    private BindGroup WorldFogGroup()
    {
        if (!ReferenceEquals(worldFogDepth, renderer.HdrDepthView))
        {
            worldFogDepth = renderer.HdrDepthView;
            worldFogGroup = device.CreateBindGroup(new BindGroupDescriptor
            {
                Layout = worldFogLayout!,
                Entries = [new BindGroupEntry { Binding = 0, TextureView = renderer.HdrDepthView! }],
            });
        }
        return worldFogGroup!;
    }

    /// <summary>
    /// The fog rays, before the fog over the world, where the sun casts its shadow (as Render's), and the timecycle has
    /// them.
    /// </summary>
    internal void DrawFogRays(CommandEncoder encoder)
    {
        WorldFogged = true;
        WorldFogRays = renderer.Shadows && renderer.Key.Direction.Z > 0 && worldFogValues[GtaSky.FogVectors].X > 0;
        if (!WorldFogRays)
            return;
        CreateWorldFogPipeline();
        BindGroup Blur(TextureView source) => device.CreateBindGroup(new BindGroupDescriptor
        {
            Layout = fogRayBlurLayout!,
            Entries = [new BindGroupEntry { Binding = 0, TextureView = source }, new BindGroupEntry { Binding = 1, Sampler = renderer.ReflectionSampler! }],
        });
        fogRayAcrossGroup ??= Blur(fogRayMarchedView!);
        fogRayDownGroup ??= Blur(fogRayAcrossView!);
        void Pass(TextureView target, RenderPipeline pipeline, BindGroup group, bool lit)
        {
            RenderPassEncoder pass = encoder.BeginRenderPass(new RenderPassDescriptor
            {
                ColorAttachments = [new RenderPassColorAttachment { View = target, LoadOp = LoadOp.Clear, StoreOp = StoreOp.Store, ClearValue = new Color(1, 0, 0, 0) }],
            });
            pass.SetPipeline(pipeline);
            pass.SetBindGroup(0, renderer.SceneGroup);
            pass.SetBindGroup(1, group);
            if (lit)
                pass.SetBindGroup(2, renderer.LightGroup!);
            pass.Draw(3);
            pass.End();
        }
        Pass(fogRayMarchedView!, fogRayPipeline!, WorldFogGroup(), lit: true);
        Pass(fogRayAcrossView!, fogRayAcross!, fogRayAcrossGroup, lit: false);
        Pass(fogRayMapView!, fogRayDown!, fogRayDownGroup, lit: false);
    }

    /// <summary>The fog over the world drawn so far, first in the pass that reads the world's depth.</summary>
    internal void DrawWorldFog(RenderPassEncoder pass)
    {
        CreateWorldFogPipeline();
        pass.SetPipeline(worldFogPipeline!);
        pass.SetBindGroup(0, renderer.SceneGroup);
        pass.SetBindGroup(1, WorldFogGroup());
        pass.SetBindGroup(2, renderer.LightGroup!);
        pass.Draw(3);
    }
}
