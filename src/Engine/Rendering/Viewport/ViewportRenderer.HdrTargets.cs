using HikariHopper.Gpu;

namespace HikariHopper.Rendering;

// The targets every HDR pass draws into: the HDR target itself; the sub-sampled alpha, which a game's cut-outs leave
// beside it where their alpha isn't whole, for that game's combine to blend (Gta5's ViewportRenderer.SubSampleAlpha.cs,
// Rdr2's ViewportRenderer.Rdr2SubSampleAlpha.cs); and what the world's ambient occlusion takes out
// (ViewportRenderer.AmbientOcclusion.cs). Every pipeline of the HDR passes has all four; each writes only its own.
internal sealed unsafe partial class ViewportRenderer
{
    internal const TextureFormat SubSampledFormat = TextureFormat.R8Unorm;
    private Texture? subSampled;
    private TextureView? subSampledView;
    /// <summary>The HDR passes' targets: the HDR one, and the sub-sampled alpha, written only where it says.</summary>
    internal static ColorTargetState[] HdrTargets(ColorTargetState colour, bool subSampled = false, bool occludable = false) =>
    [
        colour,
        new ColorTargetState { Format = SubSampledFormat, WriteMask = subSampled ? ColorWriteMask.All : ColorWriteMask.None },
        // What a world's solid surfaces leave for its ambient occlusion (ViewportRenderer.AmbientOcclusion.cs).
        new ColorTargetState { Format = OccludableFormat, WriteMask = occludable ? ColorWriteMask.All : ColorWriteMask.None },
        new ColorTargetState { Format = OccludableFormat, WriteMask = occludable ? ColorWriteMask.All : ColorWriteMask.None },
    ];

    /// <summary>A drawable's targets: the HDR passes' into the view, the HDR target alone into the reflection map.</summary>
    private static ColorTargetState[] ViewTargets(ColorTargetState colour, bool reflected, bool subSampled = false) =>
        reflected ? [colour] : HdrTargets(colour, subSampled);

    /// <summary>
    /// The HDR passes' attachments: the HDR target, the sub-sampled alpha, and what the world's ambient occlusion takes
    /// out (its ambient with nothing baked into it, its normals with no albedo), cleared as it begins.
    /// </summary>
    internal RenderPassColorAttachment[] HdrAttachments(bool clear) =>
    [
        new RenderPassColorAttachment
        {
            View = hdrView!,
            LoadOp = clear ? LoadOp.Clear : LoadOp.Load,
            StoreOp = StoreOp.Store,
            ClearValue = new Color(0, 0, 0, 0),
        },
        new RenderPassColorAttachment
        {
            View = subSampledView!,
            LoadOp = clear ? LoadOp.Clear : LoadOp.Load,
            StoreOp = StoreOp.Store,
            ClearValue = new Color(0, 0, 0, 0),
        },
        new RenderPassColorAttachment
        {
            View = occludableAmbientView!,
            LoadOp = clear ? LoadOp.Clear : LoadOp.Load,
            StoreOp = StoreOp.Store,
            ClearValue = new Color(0, 0, 0, 1),
        },
        new RenderPassColorAttachment
        {
            View = occludableNormalView!,
            LoadOp = clear ? LoadOp.Clear : LoadOp.Load,
            StoreOp = StoreOp.Store,
            ClearValue = new Color(0, 0, 0, 0),
        },
    ];

    // The sub-sampled alpha, the HDR target's size.
    private void CreateSubSampledTargets()
    {
        subSampled?.Destroy();
        subSampled = device.CreateTexture(new TextureDescriptor
        {
            // Read back by its tests.
            Usage = TextureUsage.RenderAttachment | TextureUsage.TextureBinding | TextureUsage.CopySrc,
            Dimension = TextureDimension.D2,
            Size = new Extent3D((uint)hdrWidth, (uint)hdrHeight, 1),
            Format = SubSampledFormat,
            MipLevelCount = 1,
            SampleCount = 1,
        });
        subSampledView = subSampled.CreateView();
    }
}
