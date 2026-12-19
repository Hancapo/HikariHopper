namespace HikariHopper.Games.WatchDogs;

/// <summary>
/// DriverHair's constants and textures for driverhair.wgsl (meta\mesh_driverhair.fx), whose header lists the
/// layout. Its variation from the descriptor's interface: a normal map when NormalTexture1 is set (NORMALMAP), a mask when
/// SpecularTexture1 is (SPECULARMAP), an alpha map when AlphaTexture1 is and the material is alpha tested (ALPHAMAP),
/// AlphaTestEnabled for ALPHA_TEST when there is a mask or an alpha map to test (the descriptor's warning; the program
/// has no other alpha-tested variation), UseColorMask for COLORMASK and DiffuseColor1BlendingType 1 ("Overlay") for
/// DIFFUSECOLOR_OVERLAY.
/// </summary>
internal static class DriverHair
{
    public static void Fill(WatchDogsMaterialReader r)
    {
        r.Put(0, r.UvTiling("DiffuseUVTiling1", "DiffuseTiling1", "DiffuseUV1"));
        r.Put(1, r.UvTiling("SpecularUVTiling1", "SpecularTiling1", "SpecularUV1"));
        r.Put(2, r.UvTiling("NormalUVTiling1", "NormalTiling1", "NormalUV1"));
        r.Put(3, r.UvTiling("AlphaUVTiling1", "AlphaTiling1", "AlphaUV1"));
        r.Put(4, r.Value("SpecularPower", 4, 16, 0, 16f / 8192, 0));
        r.Put(5, [.. r.Value("DiffuseColor1", 3, 1, 1, 1), r.Scalar("NormalIntensity", 1)]);
        r.Put(6, [.. r.Value("DiffuseColor2", 3, 1, 1, 1), r.Scalar("Reflectance", .04f)]);
        // AlphaTestValue is stored over 255 as the shader takes it; its descriptor default (128) is before that div.
        float alphaTestValue = r.File.Find("AlphaTestValue") is null ? 128f / 255 : r.Scalar("AlphaTestValue");
        r.Put(7, [.. r.Value("UseAnisoSpecular", 2, 0, 1), alphaTestValue]);

        bool diffuse = r.Texture(0, "DiffuseTexture1");
        bool mask = r.Texture(1, "SpecularTexture1");
        bool normalMap = r.Texture(2, "NormalTexture1");
        bool alpha = r.Texture(3, "AlphaTexture1");
        _ = diffuse;

        var m = r.Material;
        m.ColourSlot = 0;
        m.AlphaTest = r.Flag("AlphaTestEnabled") && (mask || alpha);
        m.DoubleSided = r.Flag("TwoSided");
        r.Put(8, r.Define(normalMap, "NORMALMAP"), r.Define(mask, "SPECULARMAP"), r.Define(alpha && m.AlphaTest, "ALPHAMAP"),
            r.Define(m.AlphaTest, "ALPHA_TEST"));
        r.Put(9, r.Define(r.Flag("UseColorMask"), "COLORMASK"), r.Define(r.Integer("DiffuseColor1BlendingType") == 1, "DIFFUSECOLOR_OVERLAY"));
    }
}
