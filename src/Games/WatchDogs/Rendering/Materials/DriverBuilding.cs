using DogsFury.Materials;

namespace HikariHopper.Games.WatchDogs;

/// <summary>
/// DriverBuilding's constants and textures for driverbuilding.wgsl (meta\mesh_driverbuilding.fx), whose header
/// lists the layout. Its variation from the descriptor's interface: a normal map when NormalTexture1 is set (NORMALMAP,
/// with NORMALINTENSITY, and RELIEF_MAPPING when UseReliefMapping), a mask when SpecularTexture1 is (SPECULARMAP),
/// ColorizeDiffuse1Mode 0 colorizing by the diffuse's alpha and 1 by the mask's green, ReflectionType 3 a matcap, the
/// Decal checkbox (BlendingType) a G-buffer decal. The meta.xml's exclusions: a matcap is neither colorized nor a decal,
/// the grunge needs the mask.
/// </summary>
internal static class DriverBuilding
{
    public static void Fill(WatchDogsMaterialReader r)
    {
        r.Put(0, r.UvTiling("DiffuseUVTiling1", "DiffuseTiling1", "DiffuseUV1"));
        r.Put(1, r.UvTiling("DiffuseUVTiling2", "DiffuseTiling2", "DiffuseUV2"));
        r.Put(2, r.UvTiling("NormalUVTiling1", "NormalTiling1", "NormalUV1"));
        r.Put(3, r.UvTiling("SpecularUVTiling1", "SpecularTiling1", "SpecularUV1"));
        r.Put(4, r.UvTiling("AlphaUVTiling1", "AlphaTiling1", "AlphaUV1"));
        r.Put(5, r.Value("SpecularPower", 4, 16, 0, 16f / 8192, 0));
        r.Put(6, r.Value("Reflectance", 3, .04f, 0, 1));
        r.Put(7, [.. r.Value("DiffuseColor1", 3, 1, 1, 1), r.Scalar("InvertMaskForColorize")]);
        r.Put(8, [.. r.Value("DiffuseColor2", 3, 1, 1, 1), r.Scalar("GrungeOpacity")]);
        // The alpha test's reference is the engine's RenderState AlphaValues.x, set in code: one half until it's known.
        r.Put(9, [.. r.Value("Diffuse2Color1", 3, 1, 1, 1), .5f]);
        r.Put(10, [.. r.Value("GrungeTiling", 2, .01f, .01f), .. r.Value("NormalIntensity", 2, 1, 0)]);

        bool diffuse = r.Texture(0, "DiffuseTexture1");
        bool diffuse2 = r.Texture(1, "DiffuseTexture2");
        bool normalMap = r.Texture(2, "NormalTexture1");
        bool mask = r.Texture(3, "SpecularTexture1");
        bool alpha = r.Texture(4, "AlphaTexture1");
        bool grunge = r.Texture(5, "GrungeTexture");
        _ = diffuse;

        var m = r.Material;
        m.ColourSlot = 0;
        m.AlphaTest = r.AlphaTest;
        m.Blended = r.Blending != MaterialBlending.Opaque;
        m.DoubleSided = r.TwoSided;
        bool matcap = r.Integer("ReflectionType") == 3 && diffuse2 && !m.Blended;
        int colorize = r.Flag("UseColorizeDiffuse1") ? r.Integer("ColorizeDiffuse1Mode", 1) : -1;
        if ((colorize == 1 && !mask) || matcap)
            colorize = -1;
        bool swap = r.Flag("SwapSpecularGlossAndOcclusion") && mask;
        bool relief = r.Flag("UseReliefMapping") && normalMap;
        int maskBlue = r.Integer("MaskBlueChannelMode");
        r.Put(11, r.Integer("MaskRedChannelMode", 1), maskBlue, colorize);
        r.Put(12, r.Define(normalMap, "NORMALMAP"), r.Define(mask, "SPECULARMAP"), r.Define(diffuse2 && (mask || matcap), "DIFFUSETEXTURE2"),
            r.Define(alpha && (m.AlphaTest || m.Blended), "ALPHAMAP"));
        r.Put(13, r.Define(m.AlphaTest, "ALPHA_TEST"), r.Define(swap, "SWAP_SPECULAR_GLOSS_AND_OCCLUSION"), r.Define(grunge && mask, "GRUNGETEXTURE"),
            r.Define(matcap, "MATCAP"));
        r.Put(14, r.Define(relief, "RELIEF_MAPPING"), r.Define(m.Blended, "GBUFFER_BLENDED"));
        r.Define(normalMap, "NORMALINTENSITY");
        r.Define(colorize == 0, "COLORIZE_WITH_ALPHA_FROM_DIFFUSETEXTURE1");
        r.Define(colorize == 1, "COLORIZE_WITH_MASK_GREEN_CHANNEL");
        r.Define(mask && maskBlue == 1, "USE_MASK_BLUE_CHANNEL_AS_REFLECTION_MASK");
    }
}
