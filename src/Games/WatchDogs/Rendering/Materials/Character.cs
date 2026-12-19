namespace HikariHopper.Games.WatchDogs;

/// <summary>
/// Character's (the skin's) constants and textures for character.wgsl (meta\mesh_character.fx), whose header
/// lists the layout. Its variation from the descriptor's interface: a normal map when NormalTexture1 is set (NORMALMAP,
/// always with NORMALINTENSITY), its detail map when NormalTexture2 also is (NORMALMAP2), a mask when SpecularTexture1 is
/// (SPECULARMAP), a second diffuse when DiffuseTexture2 is (DIFFUSE2), blended by DiffuseTexture2BlendingType (0 overlay,
/// 1 multiply: MULTIPLY_DIFFUSETEXTURES), MaskGreenChannelMode 0 ("Selective Colorization") with a mask colorizing by its
/// green (DUALCOLORIZE), and AlphaTestEnabled for ALPHA_TEST.
/// </summary>
internal static class Character
{
    public static void Fill(WatchDogsMaterialReader r)
    {
        r.Put(0, r.UvTiling("DiffuseUVTiling1", "DiffuseTiling1", "DiffuseUV1"));
        r.Put(1, r.UvTiling("DiffuseUVTiling2", "DiffuseTiling2", "DiffuseUV2"));
        r.Put(2, r.UvTiling("NormalUVTiling1", "NormalTiling1", "NormalUV1"));
        r.Put(3, r.UvTiling("NormalUVTiling2", "NormalTiling2", "NormalUV2"));
        r.Put(4, r.UvTiling("SpecularUVTiling1", "SpecularTiling1", "SpecularUV1"));
        r.Put(5, r.Value("SpecularPower", 4, 16, 0, 16f / 8192, 0));
        r.Put(6, [.. r.Value("DiffuseColor1", 3, 1, 1, 1), r.Scalar("NormalIntensity", 1)]);
        r.Put(7, [.. r.Value("DiffuseColor2", 3, 1, 1, 1), r.Scalar("NormalIntensity2", 1)]);
        r.Put(8, [.. r.Value("RimlightColor", 3), r.Scalar("Reflectance", .04f)]);
        r.Put(9, [.. r.Value("SSSColor", 3, 1, 1, 1), r.Scalar("RimlightPower", 3)]);

        bool diffuse = r.Texture(0, "DiffuseTexture1");
        bool diffuse2 = r.Texture(1, "DiffuseTexture2");
        bool normalMap = r.Texture(2, "NormalTexture1");
        bool normalMap2 = r.Texture(3, "NormalTexture2");
        bool mask = r.Texture(4, "SpecularTexture1");
        _ = diffuse;

        var m = r.Material;
        m.ColourSlot = 0;
        m.AlphaTest = r.Flag("AlphaTestEnabled");
        m.DoubleSided = r.Flag("TwoSided");
        int maskGreenChannelMode = r.Integer("MaskGreenChannelMode");
        // The alpha test's reference is the engine's RenderState AlphaValues.x, set in code: one half until it's known.
        r.Put(10, maskGreenChannelMode, .5f);
        if (normalMap)
            r.Define(true, "NORMALINTENSITY");
        r.Put(11, r.Define(normalMap, "NORMALMAP"), r.Define(normalMap && normalMap2, "NORMALMAP2"), r.Define(mask, "SPECULARMAP"),
            r.Define(diffuse2, "DIFFUSE2"));
        r.Put(12, r.Define(diffuse2 && r.Integer("DiffuseTexture2BlendingType", 1) == 1, "MULTIPLY_DIFFUSETEXTURES"),
            r.Define(mask && maskGreenChannelMode == 0, "DUALCOLORIZE"), r.Define(m.AlphaTest, "ALPHA_TEST"));
    }
}
