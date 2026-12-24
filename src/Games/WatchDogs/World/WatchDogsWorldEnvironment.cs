using System.Numerics;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;

namespace HikariHopper.Games.WatchDogs;

internal sealed class WatchDogsWorldEnvironment(WatchDogsShaderFiles shaders, WatchDogsWorldLights lights) : WorldEnvironment
{
    private (int X, int Y)? lightCell;
    private IReadOnlyList<LocalLight> nearby = [];

    public override IReadOnlyList<LocalLight> LightsNear(Vector3 eye)
    {
        var cell = WatchDogsWorldLights.Cell(eye);
        if (cell != lightCell)
        {
            nearby = lights.Near(cell);
            lightCell = cell;
        }
        return nearby;
    }

    private readonly Task<WatchDogsSkyTextures> textures = Task.Run(() => WatchDogsSkyTextures.Read(shaders));
    public override bool Reading => !textures.IsCompleted;
    public override Task Read => textures;

    public override bool Update(ViewportRenderer viewport, float hours)
    {
        if (!Reading && viewport.WorldPasses is not WatchDogsSky)
            viewport.ShowWorldPasses(new WatchDogsSky(viewport, shaders.Environment, shaders.Files, textures.GetAwaiter().GetResult(), lights.Halos));
        return false;
    }
}
