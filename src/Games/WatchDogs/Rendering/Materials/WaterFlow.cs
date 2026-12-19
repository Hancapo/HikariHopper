using DogsFury.Materials;

namespace HikariHopper.Games.WatchDogs;

/// <summary>
/// WaterFlow's constants and textures for waterflow.wgsl (meta\mesh_waterflow.fx), whose header lists the
/// layout. Its variation from the descriptor's interface: an overlay when OverlayTexture is set (OVERLAY), masked when
/// MaskTexture is too (MASK); ReflectionTextureSource 0 ("World static") or a reflection texture override a static
/// reflection (REFLECTION_STATIC), 1 ("World dynamic") a dynamic one. It always blends by its alpha.
/// </summary>
internal static class WaterFlow
{
    public static void Fill(WatchDogsMaterialReader r)
    {
        r.Put(0, r.UvTiling("NormalUVTiling1", "NormalTiling1", "NormalUV1"));
        r.Put(1, r.UvTiling("OverlayUVTiling", "OverlayTiling", "OverlayUV"));
        r.Put(2, r.UvTiling("MaskUVTiling", "MaskTiling", "MaskUV"));
        r.Put(3, r.UvTiling("FlowUVTiling", "FlowTiling", "FlowUV"));
        r.Put(4, r.Value("FlowParams", 4, .05f, .15f, .075f, 1 / .075f));
        r.Put(5, r.Value("OverlayParams", 4, 0, .15f, .075f, 1 / .075f));
        r.Put(6, r.Value("WaterColor", 4, .125f, .125f, .11f, .9f));
        r.Put(7, r.Value("ExtraParams", 4, 1, 0, .2f, 1));
        r.Put(8, r.Value("SpecularPower", 4, 16, 0, 16f / 8192, 0));
        r.Put(9, [.. r.Value("Reflectance", 3, .04f, 0, 1), r.Scalar("ReflectionIntensity", 1)]);
        r.Put(10, r.Value("NormalIntensity", 2, 1, 1));

        bool flow = r.Texture(0, "FlowTexture");
        bool normalMap = r.Texture(1, "NormalTexture1");
        bool overlay = r.Texture(2, "OverlayTexture");
        bool mask = r.Texture(3, "MaskTexture");
        _ = flow;

        bool customReflection = r.File.Find("ReflectionTexture") is { Kind: MaterialValueKind.Texture } named && named.Text.Length > 0;
        bool reflectionStatic = customReflection || r.Integer("ReflectionTextureSource") == 0;
        r.Put(11, r.Define(overlay, "OVERLAY"), r.Define(overlay && mask, "MASK"), r.Define(reflectionStatic, "REFLECTION_STATIC"), normalMap ? 1 : 0);

        var m = r.Material;
        m.Blended = true;
        m.ColourSlot = 2;
        r.Define(true, "AMBIENT");
        r.Define(true, "SUN");
        r.Define(true, "SAMPLE_SHADOW");
    }
}
