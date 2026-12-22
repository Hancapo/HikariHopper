namespace HikariHopper.Games.WatchDogs;

/// <summary>
/// AloneBarrier's constants and textures for alonebarrier.wgsl (meta\mesh_alonebarrier.fx), whose header lists
/// the layout. Its variation from the descriptor's interface: a normal attenuation power other than nought dims it at
/// grazing angles (ATTENUATION). Its provider-only FadeDist and ZCol are stored; without them they are made from nearFade
/// and farFade, ZMin and ZMax as the shader reads them (the near and far ends and one over their difference). It always
/// blends by its alpha.
/// </summary>
internal static class AloneBarrier
{
    public static void Fill(WatchDogsMaterialReader r)
    {
        r.Put(0, r.UvTiling("NormalUVTiling1", "NormalTiling1", "NormalUV1"));
        r.Put(1, r.UvTiling("OverlayUVTiling", "OverlayTiling", "OverlayUV"));
        r.Put(2, r.UvTiling("FlowUVTiling", "FlowTiling", "FlowUV"));
        r.Put(3, r.Value("FlowParams", 4, .05f, .15f, .075f, 1 / .075f));
        r.Put(4, r.Value("OverlayParams", 4, 0, .15f, .075f, 1 / .075f));
        r.Put(5, r.Value("WaterColor", 4, .125f, .125f, .11f, .9f));
        r.Put(6, r.Value("SpecularPower", 4, 16, 0, 16f / 8192, 0));
        r.Put(7, [.. r.Value("Reflectance", 3, .04f, 0, 1), r.Scalar("ReflectionIntensity", 1)]);
        r.Put(8, [.. r.Value("NormalIntensity", 2, 1, 1), .. r.Value("DiffuseTiling1", 2, 1, 1)]);
        r.Put(9, [.. r.Value("DiffuseColor1", 3, 1, 1, 1), r.Scalar("HDRMul", 1)]);

        float nearFade = r.Scalar("nearFade", 50), farFade = r.Scalar("farFade", 100);
        float zMin = r.Scalar("ZMin", .5f), zMax = r.Scalar("ZMax", 1.5f);
        float power = r.Scalar("NormalAttenuationPower");
        r.Put(10, [.. r.Value("FadeDist", 3, nearFade, farFade, farFade > nearFade ? 1 / (farFade - nearFade) : 0), power]);
        r.Put(11, [.. r.Value("ZCol", 3, zMin, zMax, zMax > zMin ? 1 / (zMax - zMin) : 0), r.Scalar("InverseNormalAttenuation")]);
        r.Put(12, [.. r.Value("ColorZC", 3, 0, 0, 1), r.Scalar("AlphaZC", .5f)]);

        bool flow = r.Texture(0, "FlowTexture");
        bool normalMap = r.Texture(1, "NormalTexture1");
        bool overlay = r.Texture(2, "OverlayTexture");
        _ = flow;
        _ = overlay;
        r.Put(13, r.Define(power != 0, "ATTENUATION"), normalMap ? 1 : 0);
        r.Put(14, r.Value("UVAnimControlParams", 2));

        var m = r.Material;
        m.Blended = true;
        m.ColourSlot = 2;
        r.Define(true, "AMBIENT");
        r.Define(true, "SUN");
    }
}
