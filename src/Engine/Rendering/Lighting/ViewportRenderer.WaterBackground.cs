using System.Diagnostics;
using HikariHopper.Gpu;

namespace HikariHopper.Rendering;

// The scene behind the water (RedFury's WebGpuRenderer.Water, copied): its colour and depth, copied once the world's
// solid surfaces and decals are drawn, which either game's water then refracts and reflects (Rdr2/water.wgsl,
// Gta5/water.wgsl, through Scene/light.wgsl's bindings 7 and 8); GTA V's sub-sampled alpha combine reads the colour
// copy too. And the clock the frame's moving effects run on (the water's, the sky's, the lights').
internal sealed unsafe partial class ViewportRenderer
{
    private Texture? waterBackground, waterDepth, waterPlaceholder, waterDepthPlaceholder;
    private TextureView? waterBackgroundView, waterDepthView;
    private readonly Stopwatch sceneClock = Stopwatch.StartNew();

    // The water's time: seconds since the view began, within an hour, so it stays precise.
    private double waterTime => sceneClock.Elapsed.TotalSeconds % 3600;

    // The copies, the HDR target's size; and the light groups again, which bind them.
    private void CreateWaterTargets()
    {
        waterBackground?.Destroy();
        waterDepth?.Destroy();
        waterBackground = device.CreateTexture(new TextureDescriptor
        {
            // Read back by the sub-sampled alpha's tests, as the frame was before its combine.
            Usage = TextureUsage.TextureBinding | TextureUsage.CopyDst | TextureUsage.CopySrc,
            Dimension = TextureDimension.D2,
            Size = new Extent3D((uint)hdrWidth, (uint)hdrHeight, 1),
            Format = HdrFormat,
            MipLevelCount = 1,
            SampleCount = 1,
        });
        waterDepth = device.CreateTexture(new TextureDescriptor
        {
            Usage = TextureUsage.TextureBinding | TextureUsage.CopyDst,
            Dimension = TextureDimension.D2,
            Size = new Extent3D((uint)hdrWidth, (uint)hdrHeight, 1),
            Format = DepthFormat,
            MipLevelCount = 1,
            SampleCount = 1,
        });
        waterBackgroundView = waterBackground.CreateView();
        waterDepthView = waterDepth.CreateView();
        if (lightLayout is not null && shadowView is not null && sceneMap is not null && skyMap is not null)
            CreateLightGroups();
    }

    // What the light groups bind before the copies exist: a pixel of each.
    private TextureView WaterBackgroundView()
    {
        if (waterBackgroundView is { } view)
            return view;
        waterPlaceholder ??= device.CreateTexture(new TextureDescriptor
        {
            Usage = TextureUsage.TextureBinding,
            Dimension = TextureDimension.D2,
            Size = new Extent3D(1, 1, 1),
            Format = HdrFormat,
            MipLevelCount = 1,
            SampleCount = 1,
        });
        return waterPlaceholder.CreateView();
    }

    internal TextureView WaterDepthView()
    {
        if (waterDepthView is { } view)
            return view;
        waterDepthPlaceholder ??= device.CreateTexture(new TextureDescriptor
        {
            Usage = TextureUsage.TextureBinding,
            Dimension = TextureDimension.D2,
            Size = new Extent3D(1, 1, 1),
            Format = DepthFormat,
            MipLevelCount = 1,
            SampleCount = 1,
        });
        return waterDepthPlaceholder.CreateView();
    }

    // The scene as it is now, behind the water.
    private void CopyWaterBackground(CommandEncoder encoder)
    {
        var size = new Extent3D((uint)hdrWidth, (uint)hdrHeight, 1);
        encoder.CopyTextureToTexture(new TexelCopyTextureInfo { Texture = hdr! }, new TexelCopyTextureInfo { Texture = waterBackground! }, size);
        encoder.CopyTextureToTexture(new TexelCopyTextureInfo { Texture = hdrDepth!, Aspect = TextureAspect.DepthOnly },
            new TexelCopyTextureInfo { Texture = waterDepth!, Aspect = TextureAspect.DepthOnly }, size);
    }
}
