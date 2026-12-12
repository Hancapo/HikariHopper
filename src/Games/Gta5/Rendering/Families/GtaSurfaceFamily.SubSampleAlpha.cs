using HikariHopper.Gpu;
using HikariHopper.Rendering;

namespace HikariHopper.Games.Gta5.Rendering.Families;

// GTA V's sub-sampled alpha, its PC default without MSAA: its cut-outs are drawn on half of a checkerboard where their
// alpha isn't whole (Gta5/surface.wgsl's sub_sample), and leave that alpha beside the HDR target, as the game leaves it in
// its G-buffer's first target; once the frame's surfaces, coronas and lens flare are drawn, its combine
// (Gta5/subsample_alpha.wgsl) blends each such pixel with its neighbour by it, before the post-process, as the game's does.
// Every pipeline of the HDR passes has that second target (ViewportRenderer.HdrTargets.cs); only the solid surfaces'
// shaders write it.
internal sealed partial class GtaSurfaceFamily
{
    private BindGroupLayout? subSampledLayout;
    private RenderPipeline? subSampledCombine;
    private BindGroup? subSampledGroup;
    private TextureView? subSampledSource, subSampledAlpha;

    /// <summary>
    /// Whether the sub-sampled cut-outs are blended with their neighbours, as the game's combine does; without, they're
    /// left on their checkerboard. For tests and measurements.
    /// </summary>
    internal bool SubSampledCombine { get; set; } = true;

    private RenderPipeline SubSampledPipeline()
    {
        if (subSampledCombine is not null)
            return subSampledCombine;
        Device device = Renderer.Device;
        BindGroupLayout layout = subSampledLayout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor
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
                    Texture = new TextureBindingLayout { SampleType = TextureSampleType.Float, ViewDimension = TextureViewDimension.D2 },
                },
            ],
        });
        return subSampledCombine = Renderer.GpuDevice.Pipeline("subsample-alpha", () =>
        {
            ShaderModule shader = device.CreateShaderModuleWGSL(new ShaderModuleWGSLDescriptor { Label = "gta5/subsample-alpha", Code = ViewportRenderer.Module("gta5/subsample-alpha") });
            return device.CreateRenderPipelineSync(new RenderPipelineDescriptor
            {
                Layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = [layout] }),
                Vertex = new VertexState { Module = shader, EntryPoint = "vs_subsample_alpha" },
                Fragment = new FragmentState
                {
                    Module = shader,
                    EntryPoint = "fs_subsample_alpha",
                    Targets = new[] { new ColorTargetState { Format = ViewportRenderer.HdrFormat, WriteMask = ColorWriteMask.All } },
                },
            });
        });
    }

    // What the combine reads: the water's copy of the HDR target, which the frame is copied to again before the combine,
    // as the game's reads its copy of the back buffer, and the sub-sampled alpha; made again when the targets are.
    private BindGroup SubSampledGroup()
    {
        TextureView source = Renderer.WaterBackgroundCopyView!, alpha = Renderer.SubSampledView!;
        if (subSampledGroup is null || !ReferenceEquals(source, subSampledSource) || !ReferenceEquals(alpha, subSampledAlpha))
        {
            subSampledGroup = Renderer.Device.CreateBindGroup(new BindGroupDescriptor
            {
                Layout = subSampledLayout!,
                Entries =
                [
                    new BindGroupEntry { Binding = 0, TextureView = source },
                    new BindGroupEntry { Binding = 1, TextureView = alpha },
                ],
            });
            (subSampledSource, subSampledAlpha) = (source, alpha);
        }
        return subSampledGroup;
    }

    // Whether anything drawn may have left sub-sampled alpha: a drawable's cut-outs, or a GTA V world's.
    private bool MaySubSample(bool drawable) =>
        Renderer.WorldShown && Solid is not null || drawable && Renderer.ViewerCutOut(this, shownOnly: false);

    /// <summary>The game's sub-sampled alpha combine, over the HDR target, from a copy of it.</summary>
    internal override void CombineAfterOver(CommandEncoder encoder, bool drawable)
    {
        if (!SubSampledCombine || !MaySubSample(drawable))
            return;
        RenderPipeline pipeline = SubSampledPipeline();
        encoder.CopyTextureToTexture(new TexelCopyTextureInfo { Texture = Renderer.Hdr! }, new TexelCopyTextureInfo { Texture = Renderer.WaterBackgroundCopy! },
            new Extent3D((uint)Renderer.HdrWidth, (uint)Renderer.HdrHeight, 1));
        RenderPassEncoder pass = encoder.BeginRenderPass(new RenderPassDescriptor
        {
            ColorAttachments = [new RenderPassColorAttachment { View = Renderer.HdrView!, LoadOp = LoadOp.Load, StoreOp = StoreOp.Store }],
        });
        pass.SetPipeline(pipeline);
        pass.SetBindGroup(0, SubSampledGroup());
        pass.Draw(3);
        pass.End();
    }
}
