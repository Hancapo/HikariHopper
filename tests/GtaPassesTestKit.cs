using HikariHopper.Rendering;

namespace HikariHopper.Tests;

internal static class GtaPassesTestKit
{
    /// <summary>GTA V's passes on the renderer, shown on it first where it has none, as its world's environment does.</summary>
    public static GtaWorldPasses Gta(this ViewportRenderer renderer)
    {
        if (renderer.WorldPasses is not GtaWorldPasses passes)
            renderer.ShowWorldPasses(passes = new GtaWorldPasses(renderer));
        return passes;
    }
}
