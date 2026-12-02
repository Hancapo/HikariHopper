using System.Text.RegularExpressions;
using HikariHopper.Rendering;

namespace HikariHopper.Tests;

/// <summary>
/// GTA V's shore foam (water_terrainfoam, Gta5/water.wgsl) reads the waves' foam, as the game gives the shore its foam
/// render target as its wet texture: where the waves crest and the foam fades after them, not wherever the water has
/// waves.
/// </summary>
public sealed partial class GtaShoreFoamTests
{
    [GeneratedRegex(@"fn water_terrain_foam\(.*?\n}\n", RegexOptions.Singleline)]
    private static partial Regex TerrainFoam();

    [GeneratedRegex(@"textureSample\w*\((\w+),")]
    private static partial Regex Sampled();

    [Fact]
    public void The_shore_foam_is_gated_by_the_foam_the_water_reads()
    {
        string water = ViewportRenderer.Read("Gta5/water.wgsl").ReplaceLineEndings("\n");
        string foam = TerrainFoam().Match(water).Value;
        Assert.NotEmpty(foam);
        // Its wet sample, the first texture it reads, then the foam texture and the ripples.
        Assert.Equal(["water_wave_foam", "foam_map", "water_ripple_map"], Sampled().Matches(foam).Select(m => m.Groups[1].Value));
    }

    [Fact]
    public void The_waves_give_the_scene_their_heights_and_their_foam_and_nothing_else()
    {
        string light = ViewportRenderer.Read("Scene/light.wgsl");
        Assert.Equal(["water_wave_heights", "water_wave_foam"], Regex.Matches(light, @"var (water_wave_\w+):").Select(m => m.Groups[1].Value));
    }
}
