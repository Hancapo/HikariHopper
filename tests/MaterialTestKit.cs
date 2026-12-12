using HikariHopper.Rendering;

namespace HikariHopper.Tests;

/// <summary>The games' own materials, read from a scene's shared ones.</summary>
internal static class MaterialTestKit
{
    /// <summary>A GTA V material.</summary>
    public static SurfaceMaterial Gta(this SceneMaterial material) => (SurfaceMaterial)material;

    /// <summary>A Red Dead Redemption 2 material's values and textures.</summary>
    public static Rdr2Material Rdr2(this SceneMaterial material) => ((Rdr2SurfaceMaterial)material).Material;
}
