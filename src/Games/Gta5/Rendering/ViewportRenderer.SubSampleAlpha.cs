using HikariHopper.Gpu;

namespace HikariHopper.Rendering;

// GTA V's sub-sampled alpha, its PC default without MSAA: its cut-outs are drawn on half of a checkerboard where their
// alpha isn't whole (Gta5/surface.wgsl's sub_sample), and leave that alpha beside the HDR target, as the game leaves it in
// its G-buffer's first target; once the frame's surfaces, coronas and lens flare are drawn, its combine
// (Gta5/subsample_alpha.wgsl) blends each such pixel with its neighbour by it, before the post-process, as the game's does.
// Every pipeline of the HDR passes has that second target (ViewportRenderer.HdrTargets.cs); only the solid surfaces'
// shaders write it.
internal sealed unsafe partial class ViewportRenderer
{
    private BindGroupLayout? subSampledLayout;
    private BindGroup? subSampledGroup;
    private RenderPipeline? subSampledCombine;

    /// <summary>
    /// Whether the sub-sampled cut-outs are blended with their neighbours, as the game's combine does; without, they're
    /// left on their checkerboard. For tests and measurements.
    /// </summary>
    internal bool SubSampledCombine { get; set; } = true;

    private void CreateSubSampledPipeline()
    {
        subSampledLayout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor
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
        BindGroupLayout layout = subSampledLayout;
        subSampledCombine = gpu.Pipeline("subsample-alpha", () =>
        {
            ShaderModule shader = device.CreateShaderModuleWGSL(new ShaderModuleWGSLDescriptor { Label = "gta5/subsample-alpha", Code = Module("gta5/subsample-alpha") });
            return device.CreateRenderPipelineSync(new RenderPipelineDescriptor
            {
                Layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = [layout] }),
                Vertex = new VertexState { Module = shader, EntryPoint = "vs_subsample_alpha" },
                Fragment = new FragmentState
                {
                    Module = shader,
                    EntryPoint = "fs_subsample_alpha",
                    Targets = new[] { new ColorTargetState { Format = HdrFormat, WriteMask = ColorWriteMask.All } },
                },
            });
        });
    }

    // What the combine reads: the water's copy of the HDR target, which the frame is copied to again before the combine,
    // as the game's reads its copy of the back buffer, and the sub-sampled alpha (ViewportRenderer.HdrTargets.cs).
    private void CreateSubSampledGroup() => subSampledGroup = device.CreateBindGroup(new BindGroupDescriptor
    {
        Layout = subSampledLayout!,
        Entries =
        [
            new BindGroupEntry { Binding = 0, TextureView = waterBackgroundView! },
            new BindGroupEntry { Binding = 1, TextureView = subSampledView! },
        ],
    });

    // Whether anything drawn may have left sub-sampled alpha: a drawable's cut-outs, or a GTA V world's.
    private bool MaySubSample(bool drawable)
    {
        if (worldShown && Family<GtaSurfaceFamily>().Solid is not null)
            return true;
        if (!drawable)
            return false;
        foreach (var part in surfaceParts)
            if (part.Mode == AlphaMode.Mask && part.Family is GtaSurfaceFamily)
                return true;
        return false;
    }

    /// <summary>The game's sub-sampled alpha combine, over the HDR target, from a copy of it.</summary>
    private void CombineSubSampledAlpha(CommandEncoder encoder, bool drawable)
    {
        if (!SubSampledCombine || subSampledCombine is null || !MaySubSample(drawable))
            return;
        encoder.CopyTextureToTexture(new TexelCopyTextureInfo { Texture = hdr! }, new TexelCopyTextureInfo { Texture = waterBackground! },
            new Extent3D((uint)hdrWidth, (uint)hdrHeight, 1));
        RenderPassEncoder pass = encoder.BeginRenderPass(new RenderPassDescriptor
        {
            ColorAttachments = [new RenderPassColorAttachment { View = hdrView!, LoadOp = LoadOp.Load, StoreOp = StoreOp.Store }],
        });
        pass.SetPipeline(subSampledCombine);
        pass.SetBindGroup(0, subSampledGroup!);
        pass.Draw(3);
        pass.End();
    }
}
