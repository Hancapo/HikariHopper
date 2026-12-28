using HikariHopper.Gpu;
using HikariHopper.Rendering;
using HikariHopper.Games.Rdr2.Rendering;

namespace HikariHopper.Games.Rdr2.Rendering.Families;

// Red Dead Redemption 2's sub-sampled alpha (Rdr2/cutout.hlsl): its cut-outs drop half the pixels they partly cover and
// mark the others with their coverage; once the solid surfaces are drawn, before what's blended over them, the HDR pass
// ends while a copy of the target is blended back into it by its depth (Rdr2/subsample_alpha.hlsl), as the game's
// PS_SubSampleAlphaSinglePass does, and goes on. The copy goes to the water's copy of the scene, which is made after.
// Anti-aliased over time, they're dithered over the frames instead, and there is nothing to put together.
internal sealed partial class Rdr2SurfaceFamily
{
    private BindGroupLayout? subSampleAlphaLayout;
    private RenderPipeline? subSampleAlphaPipeline;
    private BindGroup? subSampleAlphaGroup;
    private TextureView? subSampleAlphaSource, subSampleAlphaDepth;

    private RenderPipeline SubSampleAlphaPipeline()
    {
        if (subSampleAlphaPipeline is not null)
            return subSampleAlphaPipeline;
        Device device = Renderer.Device;
        BindGroupLayout layout = subSampleAlphaLayout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor
        {
            Entries =
            [
                new BindGroupLayoutEntry
                {
                    Binding = 0,
                    Visibility = ShaderStage.Fragment,
                    Texture = new TextureBindingLayout { SampleType = TextureSampleType.UnfilterableFloat, ViewDimension = TextureViewDimension.D2 },
                },
                new BindGroupLayoutEntry
                {
                    Binding = 1,
                    Visibility = ShaderStage.Fragment,
                    Texture = new TextureBindingLayout { SampleType = TextureSampleType.Depth, ViewDimension = TextureViewDimension.D2 },
                },
            ],
        });
        return subSampleAlphaPipeline = Renderer.GpuDevice.Pipeline("rdr2-subsample-alpha", () =>
        {
            ShaderModule module = device.CreateShaderModule("rdr2/subsample-alpha");
            return device.CreateRenderPipelineSync(new RenderPipelineDescriptor
            {
                Layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = [layout] }),
                Vertex = new VertexState { Module = module, EntryPoint = "vs_sub_sample_alpha" },
                Fragment = new FragmentState
                {
                    Module = module,
                    EntryPoint = "fs_sub_sample_alpha",
                    Targets = [new ColorTargetState { Format = ViewportRenderer.HdrFormat, WriteMask = ColorWriteMask.All }],
                },
            });
        });
    }

    // Whether the world's assets in view, or the model's parts in view, hold an RDR2 cut-out drawn sub-sampled.
    internal override bool CombinesInPass(bool world) => world
        ? !Renderer.TemporalShown && Renderer.WorldSubSampled()
        : Renderer.ViewerCutOut(this, shownOnly: true, static material => material is Rdr2SurfaceMaterial { Material.SubSampled: true });

    internal override RenderPassEncoder CombineInPass(RenderPassEncoder pass, CommandEncoder encoder)
    {
        pass.End();
        RenderPipeline pipeline = SubSampleAlphaPipeline();
        TextureView source = Renderer.WaterBackgroundCopyView!, depth = Renderer.HdrDepthView!;
        if (!ReferenceEquals(subSampleAlphaSource, source) || !ReferenceEquals(subSampleAlphaDepth, depth))
        {
            subSampleAlphaGroup = Renderer.Device.CreateBindGroup(new BindGroupDescriptor
            {
                Layout = subSampleAlphaLayout!,
                Entries =
                [
                    new BindGroupEntry { Binding = 0, TextureView = source },
                    new BindGroupEntry { Binding = 1, TextureView = depth },
                ],
            });
            subSampleAlphaSource = source;
            subSampleAlphaDepth = depth;
        }
        encoder.CopyTextureToTexture(new TexelCopyTextureInfo { Texture = Renderer.Hdr! }, new TexelCopyTextureInfo { Texture = Renderer.WaterBackgroundCopy! },
            new Extent3D((uint)Renderer.HdrWidth, (uint)Renderer.HdrHeight, 1));
        RenderPassEncoder combine = encoder.BeginRenderPass(new RenderPassDescriptor
        {
            ColorAttachments = [new RenderPassColorAttachment { View = Renderer.HdrView!, LoadOp = LoadOp.Load, StoreOp = StoreOp.Store }],
        });
        combine.SetPipeline(pipeline);
        combine.SetBindGroup(0, subSampleAlphaGroup!);
        combine.Draw(3);
        combine.End();
        RenderPassEncoder resumed = encoder.BeginRenderPass(new RenderPassDescriptor
        {
            ColorAttachments = Renderer.HdrAttachments(clear: false),
            DepthStencilAttachment = new RenderPassDepthStencilAttachment
            {
                View = depth,
                DepthLoadOp = LoadOp.Load,
                DepthStoreOp = StoreOp.Store,
            },
        });
        resumed.SetBindGroup(0, Renderer.SceneGroup);
        resumed.SetBindGroup(2, Renderer.LightGroup!);
        return resumed;
    }
}
