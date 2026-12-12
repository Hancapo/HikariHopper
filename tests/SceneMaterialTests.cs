using HikariHopper.Rendering;

namespace HikariHopper.Tests;

/// <summary>The material every view reads (SceneMaterial), over each game's own.</summary>
public sealed class SceneMaterialTests
{
    [Fact]
    public void A_world_asset_is_charged_for_the_largest_of_the_games_material_values() =>
        Assert.Equal(Math.Max(Rdr2Material.UniformBytes, SurfaceMaterial.UniformBytes), SceneMaterial.LargestUniformBytes);
}
