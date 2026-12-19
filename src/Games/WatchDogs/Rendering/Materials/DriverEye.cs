namespace HikariHopper.Games.WatchDogs;

/// <summary>
/// DriverEye's constants and textures for drivereye.wgsl (meta\mesh_drivereye.fx), whose header lists the
/// layout. Its variation from the descriptor's interface: a normal map when NormalTexture1 is set (NORMALMAP),
/// PerPixelGlossiness for PER_PIXEL_GLOSSINESS, ReflectionType 0 ("World Static") for REFLECTION_STATIC and 2 ("Matcap")
/// for MATCAP when ReflectionTexture is found (1, "World Dynamic", the paraboloid), ReflectionTextureHDR for
/// HDR_MATCAP_REFLECTION, a stretch amount on the dynamic reflection for VERTICAL_STRETCH and a fade start on either
/// side for UPPER_VERTICAL_FADE and LOWER_VERTICAL_FADE (each neutral at its default). It is always blended: its pass
/// adds the reflection and darkens what is under it.
/// </summary>
internal static class DriverEye
{
    public static void Fill(WatchDogsMaterialReader r)
    {
        r.Put(0, r.UvTiling("MaskUVTiling", "MaskTiling", "MaskUV"));
        r.Put(1, r.UvTiling("NormalUVTiling1", "NormalTiling1", "NormalUV1"));
        r.Put(2, r.Value("SpecularPower", 4, 16, 0, 16f / 8192, 0));
        r.Put(3, [.. r.Value("Reflectance", 3, .04f, 0, 1), r.Scalar("NormalIntensity", 1)]);
        float[] intensityAndStretch = r.Value("ReflectionIntensityAndStretch", 3, 1, 0, 0);
        r.Put(4, [.. intensityAndStretch, r.Scalar("ReflectionAtlasIndex")]);
        // The descriptor's default after its op_ (one less each start): (1, .001, 1, .001), no fade.
        float[] verticalFade = r.Value("ReflectionVerticalFade", 4, 1, .001f, 1, .001f);
        r.Put(5, verticalFade);
        r.Put(6, r.Value("AmbientOcclusionColor", 3));
        r.Put(7, r.Value("EmissiveColor", 3));

        bool mask = r.Texture(0, "MaskTexture");
        bool normalMap = r.Texture(1, "NormalTexture1");
        bool reflectionTexture = r.Texture(2, "ReflectionTexture");
        _ = mask;

        var m = r.Material;
        m.ColourSlot = 0;
        m.Blended = true;
        int reflectionType = r.Integer("ReflectionType", 1);
        bool matcap = reflectionType == 2 && reflectionTexture;
        bool reflectionStatic = reflectionType == 0;
        r.Put(8, r.Define(normalMap, "NORMALMAP"), r.Define(r.Flag("PerPixelGlossiness"), "PER_PIXEL_GLOSSINESS"),
            r.Define(reflectionStatic, "REFLECTION_STATIC"), r.Define(matcap, "MATCAP"));
        r.Put(9, r.Define(matcap && r.Flag("ReflectionTextureHDR"), "HDR_MATCAP_REFLECTION"),
            r.Define(!matcap && !reflectionStatic && intensityAndStretch[2] != 0, "VERTICAL_STRETCH"),
            r.Define(verticalFade[2] < 1 && verticalFade[3] > 0, "UPPER_VERTICAL_FADE"),
            r.Define(verticalFade[0] < 1 && verticalFade[1] > 0, "LOWER_VERTICAL_FADE"));
    }
}
