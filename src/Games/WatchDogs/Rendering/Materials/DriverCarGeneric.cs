using DogsFury.Materials;

namespace HikariHopper.Games.WatchDogs;

/// <summary>
/// DriverCarGeneric's constants and textures for drivercargeneric.wgsl (meta\mesh_drivercargeneric.fx), whose
/// header lists the layout. Its variation from the descriptor's interface: a normal map when NormalTexture1 is set
/// (NORMALMAP with NORMALINTENSITY, as the meta.xml pairs them), a mask when SpecularTexture1 is (SPECULARMAP),
/// DiffuseTexture2 blended by the mask (the UI: it needs one) or, with ReflectionType 3, a matcap (MATCAP), an alpha
/// texture only for a decal or an alpha test (ALPHAMAP), and BlendingType's "Decal" checkbox a blended decal
/// (GBUFFER_BLENDED), which the meta.xml keeps from the alpha test and the matcap.
/// </summary>
internal static class DriverCarGeneric
{
    public static void Fill(WatchDogsMaterialReader r)
    {
        r.Put(0, r.UvTiling("DiffuseUVTiling1", "DiffuseTiling1", "DiffuseUV1"));
        r.Put(1, r.UvTiling("DiffuseUVTiling2", "DiffuseTiling2", "DiffuseUV2"));
        r.Put(2, r.UvTiling("NormalUVTiling1", "NormalTiling1", "NormalUV1"));
        r.Put(3, r.UvTiling("SpecularUVTiling1", "SpecularTiling1", "SpecularUV1"));
        r.Put(4, r.UvTiling("AlphaUVTiling1", "AlphaTiling1", "AlphaUV1"));
        r.Put(5, r.Value("SpecularPower", 4, 16, 0, 16f / 8192, 0));
        r.Put(6, [.. r.Value("DiffuseColor1", 3, 1, 1, 1), r.Scalar("Reflectance", .04f)]);
        // The alpha test's reference is the engine's RenderState AlphaValues.x, set in code: one half until it's known.
        r.Put(7, [.. r.Value("Diffuse2Color1", 3, 1, 1, 1), .5f]);
        r.Put(8, r.Value("Dust", 4, .5f, .5f, .5f, 0));
        r.Put(9, r.Value("NormalIntensity", 2, 1, 0));

        bool diffuse = r.Texture(0, "DiffuseTexture1");
        bool diffuse2 = r.Texture(1, "DiffuseTexture2");
        bool normalMap = r.Texture(2, "NormalTexture1");
        bool mask = r.Texture(3, "SpecularTexture1");
        bool alpha = r.Texture(4, "AlphaTexture1");
        _ = diffuse;

        var m = r.Material;
        m.ColourSlot = 0;
        m.DoubleSided = r.TwoSided;
        m.Blended = r.Blending != MaterialBlending.Opaque;
        m.AlphaTest = r.AlphaTest && !m.Blended;
        bool matcap = r.Integer("ReflectionType") == 3 && diffuse2 && !m.Blended && !m.AlphaTest;
        r.Put(10, r.Define(normalMap, "NORMALMAP"), r.Define(mask, "SPECULARMAP"), r.Define(diffuse2 && (mask || matcap), "DIFFUSETEXTURE2"),
            r.Define(alpha && (m.AlphaTest || m.Blended), "ALPHAMAP"));
        r.Put(11, r.Define(m.AlphaTest, "ALPHA_TEST"), r.Define(matcap, "MATCAP"), r.Define(m.Blended, "GBUFFER_BLENDED"));
        r.Define(normalMap, "NORMALINTENSITY");
    }
}
