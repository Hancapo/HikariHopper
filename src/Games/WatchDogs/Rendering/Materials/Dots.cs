namespace HikariHopper.Games.WatchDogs;

/// <summary>
/// Dots' constants for dots.wgsl (meta\mesh_dots.fx), whose header lists the layout. The material has no
/// parameters and one variation for the viewer (the others are instancing, alpha to coverage and the shadow pass); it is
/// added over the scene. Its inputs are the engine's: they stand in as the dot shading on everywhere.
/// </summary>
internal static class Dots
{
    public static void Fill(WatchDogsMaterialReader r)
    {
        // MinimapModifier.fx, set in code: TransitionParameters (centre; dot shading outside and inside the radius) all
        // dot shading, TransitionRadius, DotParams.z (the fog of war's dimming); and the full threshold in place of the
        // vertices' positionExtraData / 255.
        r.Put(0, 0, 0, 1, 1);
        r.Put(1, 0, 0, 1);

        var m = r.Material;
        m.Blended = true;
        m.Additive = true;
    }
}
