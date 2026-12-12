using HikariHopper.Core;

namespace HikariHopper.Rendering;

/// <summary>
/// GTA V's own light handed to the viewer's (Rendering/Lighting/Timecycle.cs, ToneMapVisuals.cs, NightEmissives.cs): its
/// timecycle's clear weather and URBAN region, and its visualsettings.dat's exposure curve, filmic tone map and night
/// emissive hours. Null goes back to the copy kept with the app, or the game's code defaults.
/// </summary>
internal static class GtaTimecycle
{
    /// <summary>The game's timecycle from now on: its clear weather, and its second region (the game blends two at most).</summary>
    internal static void Use(GameTimecycle? game) =>
        Timecycle.Use(game?.Weather, game is { Regions.Count: > 1 } ? game.Regions[1].Fields : null);

    /// <summary>The game's visualsettings.dat's exposure curve and filmic tone map from now on.</summary>
    internal static void UseVisuals(GameVisualSettings? file) => Timecycle.UseVisuals(Visuals(file));

    /// <summary>The exposure curve and filmic tone map of the game's visualsettings.dat.</summary>
    internal static ToneMapVisuals Visuals(GameVisualSettings? file) => ToneMapVisuals.From(file is null ? null : file.Get);

    /// <summary>When the game's night emissives are on, from its visualsettings.dat, from now on.</summary>
    internal static void UseNightEmissives(GameVisualSettings? file) => NightEmissives.Use(file is null ? null : file.Get);
}
