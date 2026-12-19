using DogsFury.Materials;

namespace HikariHopper.Games.WatchDogs;

/// <summary>
/// DriverVegetation's constants and textures for drivervegetation.wgsl (meta\mesh_drivervegetation.fx), whose
/// header lists the layout. Its variation from the descriptor's interface: a diffuse map when DiffuseTexture1 is set
/// (DIFFUSE_MAP_BASE), a normal map when NormalTexture1 is (NORMALMAP). The program clips by the diffuse's alpha whatever
/// AlphaTestEnabled says, and its technique draws it from both sides.
/// </summary>
internal static class DriverVegetation
{
    public static void Fill(WatchDogsMaterialReader r)
    {
        for (int i = 0; i < 8; i++)
            r.Put(i, Element(r, "DiffuseColors", i));
        r.Put(8, r.UvTiling("DiffuseUVTiling1", "DiffuseTiling1", "DiffuseUV1"));
        r.Put(9, r.UvTiling("NormalUVTiling1", "NormalTiling1", "NormalUV1"));
        r.Put(10, [.. r.Value("DiffuseColor1", 3, 1, 1, 1), r.Scalar("NormalIntensity", 1)]);

        bool diffuse = r.Texture(0, "DiffuseTexture1");
        bool normalMap = r.Texture(1, "NormalTexture1");

        var m = r.Material;
        m.AlphaTest = diffuse;
        m.DoubleSided = true;
        m.ColourSlot = 0;
        r.Put(11, r.Define(diffuse, "DIFFUSE_MAP_BASE"), r.Define(normalMap, "NORMALMAP"));
        r.Define(r.Flag("AlphaTestEnabled", true), "ALPHA_TEST");
    }

    // An element of an array parameter (DiffuseColors[8]) as stored, else the descriptor's default: white.
    private static float[] Element(WatchDogsMaterialReader r, string name, int index) =>
        r.File.Find(name, (byte)index) is { Kind: >= MaterialValueKind.Float and <= MaterialValueKind.Float4 } stored ? stored.Floats : [1, 1, 1, 1];
}
