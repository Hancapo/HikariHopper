using HikariHopper.Gpu;
using HikariHopper.Rendering.World;
using HikariHopper.Rendering;

namespace HikariHopper.Games.Gta5.Rendering;

/// <summary>
/// GTA V's own passes in its world's frame: its sky and its cloud noise (GtaWorldPasses.Sky.cs), the water's
/// reflection, ripples and waves stepped on before the HDR pass, its cloud hats after the water (.CloudHats.cs), and its
/// distant lights, coronas (.DistantLights.cs, .Coronas.cs) and lens flare (.LensFlare.cs) over the frame. Each is shown
/// as the world's environment reads it.
/// </summary>
internal sealed partial class GtaWorldPasses : WorldPasses
{
    private readonly ViewportRenderer renderer;
    private readonly GpuDevice gpu;
    private readonly Device device;
    private readonly Queue queue;
    private bool disposed;

    // GTA V's part of the renderer's lighting: its fog, and its water's reflection, ripples and waves.
    private GtaLighting Lighting => renderer.Lighting<GtaLighting>();

    /// <summary>GTA V's passes on this renderer, each shown as it's read.</summary>
    internal GtaWorldPasses(ViewportRenderer renderer)
    {
        this.renderer = renderer;
        gpu = renderer.GpuDevice;
        device = renderer.Device;
        queue = renderer.Queue;
    }

    /// <summary>
    /// Starts compiling the passes' pipelines in the background, for when a world's shown, so its first frames don't wait
    /// for them.
    /// </summary>
    internal static void PrepareFor(ViewportRenderer renderer)
    {
        var passes = new GtaWorldPasses(renderer);
        passes.CreateSkyPipelines(prepare: true);
        passes.CreateCloudHatPipeline(prepare: true);
        passes.CreateCoronaPipeline(prepare: true);
        passes.CreateDistantLightsPipeline(prepare: true);
        passes.Lighting.CreateWorldFogPipeline(prepare: true);
    }

    internal override bool HasSky => worldSky is not null;

    // The sky's constants and its cloud noise; then the water's reflection, of the sky and clouds, and its ripples and
    // waves, stepped on for the frame.
    internal override bool Prepare(CommandEncoder encoder)
    {
        cloudHatsPrepared = false;
        if (!DrawWorldSkyNoise(encoder))
            return false;
        GtaLighting lighting = Lighting;
        lighting.DrawWaterReflection(encoder);
        lighting.DrawWaterRipples(encoder);
        lighting.DrawWaterWaves(encoder);
        return true;
    }

    internal override void DrawSky(RenderPassEncoder pass) => DrawWorldSky(pass);

    // The fog over the world's surfaces, once the sky's shown, after its rays (GtaLighting.WorldFog.cs).
    internal override bool Fogs => worldSky is not null;

    internal override void DrawBeforeFog(CommandEncoder encoder) => Lighting.DrawFogRays(encoder);

    internal override void DrawFog(RenderPassEncoder pass) => Lighting.DrawWorldFog(pass);

    // The open water near the camera, as the waves raise it (GtaLighting.WaterWaves.cs).
    internal override void DrawWater(RenderPassEncoder pass) => Lighting.DrawWaterGrid(pass);

    internal override RenderPassEncoder DrawBeforeBlended(RenderPassEncoder pass, CommandEncoder encoder, bool depthCopied) =>
        DrawCloudHats(pass, encoder, depthCopied);

    // Its distant LOD lights and the coronas on its lights, then its lens flare over everything.
    internal override void DrawOver(CommandEncoder encoder)
    {
        DrawWorldDistantLights(encoder);
        DrawWorldCoronas(encoder);
        DrawWorldLensFlare(encoder);
    }

    internal override void Submitted() => MapLensFlareCount();

    internal override float SunVisibility => WorldSunVisibility;

    public override void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        ClearWorldSky();
        ClearWorldLensFlare();
        ClearWorldCloudHats();
        ClearWorldCoronas();
        perlinMap?.Destroy();
    }
}
