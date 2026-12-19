namespace HikariHopper.Games.WatchDogs;

/// <summary>
/// DriverCloth's constants and textures for drivercloth.wgsl (meta\mesh_drivercloth.fx), whose header lists
/// the layout. Its variation from the descriptor's interface: a normal map when NormalTexture1 is set (NORMALMAP), its
/// detail map when NormalTexture2 also is (NORMALMAP2), a second diffuse when DiffuseTexture2 is (DIFFUSE2), blended by
/// DiffuseTexture2BlendingType (0 overlay, 1 multiply: MULTIPLY_DIFFUSETEXTURES), HasNeutralMiddleColor for
/// NEUTRAL_MIDDLE_COLOR and AlphaTestEnabled for ALPHA_TEST.
/// </summary>
internal static class DriverCloth
{
    public static void Fill(WatchDogsMaterialReader r)
    {
        r.Put(0, r.UvTiling("DiffuseUVTiling1", "DiffuseTiling1", "DiffuseUV1"));
        // The descriptor puts the second diffuse and the second normal map on the first's UV set.
        r.Put(1, r.UvTiling("DiffuseUVTiling2", "DiffuseTiling2", "DiffuseUV1"));
        r.Put(2, r.UvTiling("NormalUVTiling1", "NormalTiling1", "NormalUV1"));
        r.Put(3, r.UvTiling("NormalUVTiling2", "NormalTiling2", "NormalUV1"));
        r.Put(4, r.UvTiling("SpecularUVTiling1", "SpecularTiling1", "SpecularUV1"));
        r.Put(5, r.Value("SpecularPower", 4, 16, 0, 16f / 8192, 0));
        r.Put(6, [.. r.Value("DiffuseColor1", 3, 1, 1, 1), r.Scalar("NormalIntensity", 1)]);
        r.Put(7, [.. r.Value("DiffuseColor2", 3, 1, 1, 1), r.Scalar("NormalIntensity2", 1)]);
        r.Put(8, [.. r.Value("RimlightColor", 3), r.Scalar("Reflectance", .04f)]);
        // The alpha test's reference is the engine's RenderState AlphaValues.x, set in code: one half until it's known.
        r.Put(9, [.. r.Value("DiffuseOffset2", 2), r.Scalar("RimlightPower", 3), .5f]);

        bool diffuse = r.Texture(0, "DiffuseTexture1");
        bool diffuse2 = r.Texture(1, "DiffuseTexture2");
        bool normalMap = r.Texture(2, "NormalTexture1");
        bool normalMap2 = r.Texture(3, "NormalTexture2");
        bool mask = r.Texture(4, "SpecularTexture1");
        _ = diffuse;
        _ = mask;

        var m = r.Material;
        m.ColourSlot = 0;
        m.AlphaTest = r.Flag("AlphaTestEnabled");
        m.DoubleSided = r.Flag("TwoSided");
        int maskGreenChannelMode = r.Integer("MaskGreenChannelMode");
        r.Put(10, [.. r.Value("NormalOffset2", 2), maskGreenChannelMode]);
        r.Put(11, r.Define(normalMap, "NORMALMAP"), r.Define(normalMap && normalMap2, "NORMALMAP2"), r.Define(diffuse2, "DIFFUSE2"),
            r.Define(diffuse2 && r.Integer("DiffuseTexture2BlendingType") == 1, "MULTIPLY_DIFFUSETEXTURES"));
        r.Put(12, r.Define(r.Flag("HasNeutralMiddleColor"), "NEUTRAL_MIDDLE_COLOR"), r.Define(m.AlphaTest, "ALPHA_TEST"),
            r.Flag("InvertDiffuseTexture2MaskIntensity") ? 1 : 0, r.Flag("SwapDiffuse2UVs") ? 1 : 0);
    }
}
