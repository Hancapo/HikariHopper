using System.Text.RegularExpressions;
using HikariHopper.Rendering;

namespace HikariHopper.Tests;

/// <summary>
/// GTA V's shore foam (water_terrainfoam, Gta5/water.wgsl) reads the waves' foam, as the game gives the shore its foam
/// render target as its wet texture: where the waves crest and the foam fades after them, not wherever the water has
/// waves. Its foam texture is one band, clamped along the shore as the game's sampler clamps it.
/// </summary>
public sealed partial class GtaShoreFoamTests
{
    [GeneratedRegex(@"fn water_terrain_foam\(.*?\n}\n", RegexOptions.Singleline)]
    private static partial Regex TerrainFoam();

    [GeneratedRegex(@"textureSample\w*\((\w+), (\w+),")]
    private static partial Regex Sampled();

    private static string Water() => ViewportRenderer.Read("Gta5/water.wgsl").ReplaceLineEndings("\n");

    [Fact]
    public void The_shore_foam_is_gated_by_the_foam_the_water_reads()
    {
        string foam = TerrainFoam().Match(Water()).Value;
        Assert.NotEmpty(foam);
        // Its wet sample, the first texture it reads, then the foam texture and the ripples.
        Assert.Equal(["water_wave_foam", "foam_map", "water_ripple_map"], Sampled().Matches(foam).Select(m => m.Groups[1].Value));
    }

    [Fact]
    public void The_shore_foam_texture_is_one_band_clamped_along_the_shore()
    {
        string water = Water();
        string foam = TerrainFoam().Match(water).Value;
        // As the game's FoamSampler (AddressU WRAP, AddressV CLAMP): the band not repeated up the beach.
        Assert.Equal("shore_foam_sampler", Sampled().Matches(foam).Single(m => m.Groups[1].Value == "foam_map").Groups[2].Value);
        Assert.Contains("@group(1) @binding(8) var shore_foam_sampler: sampler;", water);
    }

    [Theory]
    [InlineData("water_terrainfoam", true, false)]
    [InlineData("water_riverfoam", false, true)]
    [InlineData("water_river", false, false)]
    public void The_shore_foam_is_drawn_on_the_ground_and_the_river_foam_over_the_water(string shader, bool onGround, bool overWater)
    {
        // The game's water_terrainfoam is a decal on the terrain: the water over the shore covers it, as it covers the sand.
        var water = new GtaWater { Kind = GtaWater.KindOf(shader) };
        Assert.Equal(onGround, water.OnGround);
        Assert.Equal(overWater, water.OverWater);
    }

    [Fact]
    public void The_waves_give_the_scene_their_heights_and_their_foam_and_nothing_else()
    {
        string light = ViewportRenderer.Read("Gta5/lighting.wgsl");
        Assert.Equal(["water_wave_heights", "water_wave_foam"], Regex.Matches(light, @"var (water_wave_\w+):").Select(m => m.Groups[1].Value));
    }
}
