using DogsFury.Materials;

namespace HikariHopper.Games.WatchDogs;

/// <summary>
/// RealTreeDriverLeaf's constants and textures for realtreedriverleaf.wgsl (meta\realtree_driverleaf.fx), whose
/// header lists the layout. Its variation from the descriptor's interface: a mask when MaskTexture is set (MASK_TEXTURE),
/// the per-leaf diversity when HasPerLeafDiversity is (PER_LEAF_DIVERSITY); the program always alpha-tests (it defines
/// ALPHA_TEST itself) and its technique draws it from both sides. RandomLeafAlbedo (RANDOM_LEAF_ALBEDO) changes nothing on
/// PC, which always takes the random albedo.
/// </summary>
internal static class RealTreeDriverLeaf
{
    public static void Fill(WatchDogsMaterialReader r)
    {
        for (int i = 0; i < 11; i++)
        {
            r.Put(i, Element(r, "DiffuseColors", i));
            r.Put(11 + i, Element(r, "DiffuseColors2", i));
        }
        r.Put(22, r.Value("SpecularPower", 4, 16, 0, 16f / 8192, 0));
        r.Put(23, [r.Scalar("Reflectance", .04f), r.Scalar("UseTwoColorSets"), .. r.Value("OcclusionIntensity", 2, 1, .25f)]);

        bool diffuse = r.Texture(0, "DiffuseTexture1");
        bool mask = r.Texture(1, "MaskTexture");
        _ = diffuse;

        var m = r.Material;
        m.AlphaTest = true;
        m.DoubleSided = true;
        m.ColourSlot = 0;
        // The alpha test's reference is the engine's RenderState AlphaValues.x, set in code from the technique's
        // AlphaRef = 95 (of 255).
        r.Put(24, r.Define(mask, "MASK_TEXTURE"), r.Define(r.Flag("HasPerLeafDiversity"), "PER_LEAF_DIVERSITY"), 95f / 255);
        r.Define(true, "ALPHA_TEST");
        r.Define(r.Flag("RandomLeafAlbedo", true), "RANDOM_LEAF_ALBEDO");
    }

    // An element of an array parameter (DiffuseColors[11], DiffuseColors2[11]) as stored, else the descriptor's default:
    // white.
    private static float[] Element(WatchDogsMaterialReader r, string name, int index) =>
        r.File.Find(name, (byte)index) is { Kind: >= MaterialValueKind.Float and <= MaterialValueKind.Float4 } stored ? stored.Floats : [1, 1, 1, 1];
}
