using System.Numerics;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;
using HikariHopper.Textures;

namespace HikariHopper.Games.Witness;

/// <summary>
/// What The Witness draws around its island: its sky, and the light baked onto its entities, read in the background and
/// put on the GPU a layer at a time.
/// </summary>
internal sealed class WitnessWorldEnvironment : WorldEnvironment
{
    private readonly WitnessFiles files;
    private readonly IReadOnlyList<WitnessPlacement> placements;
    private readonly IReadOnlyList<WitnessProbe> probes;
    private readonly IReadOnlyList<LocalLight> lights;
    private readonly Task<(WitnessSettings Settings, WitnessLightmaps Lightmaps, DictionaryTexture? Colours)> read;
    private ViewportRenderer? shown;
    private (ViewportRenderer Viewport, WitnessLightmaps Lightmaps)? rising;

    internal WitnessWorldEnvironment(WitnessFiles files, IReadOnlyList<WitnessPlacement> placements, IReadOnlyList<WitnessProbe> probes,
        IReadOnlyList<LocalLight> lights)
    {
        this.files = files;
        this.placements = placements;
        this.probes = probes;
        this.lights = lights;
        read = Task.Run(() => (WitnessSettings.Read(files), WitnessLightmaps.Read(files, placements), files.Texture("color_map")));
    }

    public override bool Reading => !read.IsCompleted || rising is not null;

    public override Task Read => read;

    public override IReadOnlyList<LocalLight> LightsNear(Vector3 eye) => lights;

    public override bool Update(ViewportRenderer viewport, float hours)
    {
        if (viewport == shown || !read.IsCompletedSuccessfully)
            return false;
        // The atlas goes up with the first view; one made again reads its lightmaps again.
        if (rising is null || rising.Value.Viewport != viewport)
        {
            rising?.Lightmaps.Destroy();
            rising = (viewport, shown is null && rising is null ? read.Result.Lightmaps : WitnessLightmaps.Read(files, placements));
        }
        if (!rising.Value.Lightmaps.Upload(viewport))
            return false;
        viewport.ShowWorldPasses(new WitnessWorldPasses(viewport, read.Result.Settings, rising.Value.Lightmaps, read.Result.Colours, files, probes));
        (shown, rising) = (viewport, null);
        return true;
    }
}
