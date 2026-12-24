using DogsFury.Materials;

namespace HikariHopper.Games.WatchDogs;

/// <summary>
/// Unlit's constants and textures for unlit.wgsl (meta\mesh_unlit.fx), whose header lists the layout. Its
/// variation from the descriptor's interface: DIFFUSE_MAP_BASE, or VIDEO_MAP_BASE when VideoTexture1 is set; VERTEX_COLOR
/// from UseVertexColor; ATTENUATION when NormalAttenuationPower is above nought; ALPHA_TEST from AlphaTestEnabled;
/// AFFECTED_BY_EXPOSURE from AffectedByExposure; the lights' defines from NeedsElectricPower and IsAffectedByTimeOfDay (both
/// powered, with time-of-day switches driven by the selected light curve). Blending follows BlendingType (<see cref="Blending"/>).
/// </summary>
internal static class Unlit
{
    public static void Fill(WatchDogsMaterialReader r)
    {
        r.Put(0, [.. r.Value("DiffuseTiling1", 2, 1, 1), r.Integer("DiffuseUV1"), r.Scalar("HDRMul", 1)]);
        r.Put(1, [.. r.Value("DiffuseColor1", 3, 1, 1, 1), r.Scalar("InverseNormalAttenuation")]);
        r.Put(2, r.Value("UVAnimControlFlags", 4));
        r.Put(3, r.Value("UVAnimControlParams", 4));
        float power = r.Scalar("NormalAttenuationPower");
        // The alpha test's reference is the engine's RenderState AlphaValues.x, set in code: one half until it's known.
        r.Put(4, power, .5f, Blending(r));

        bool diffuse = r.Texture(0, "DiffuseTexture1");
        bool video = r.File.Find("VideoTexture1") is { Kind: MaterialValueKind.Video } named && named.Text.Length > 0;

        var m = r.Material;
        m.ColourSlot = 0;
        m.AlphaTest = r.AlphaTest;
        m.DoubleSided = r.TwoSided;
        r.Put(5, r.Define(r.Flag("UseVertexColor"), "VERTEX_COLOR"), r.Define(power > 0, "ATTENUATION"), r.Define(m.AlphaTest, "ALPHA_TEST"),
            r.Define(r.Flag("AffectedByExposure", true), "AFFECTED_BY_EXPOSURE"));
        r.Define(diffuse && !video, "DIFFUSE_MAP_BASE");
        r.Define(video, "VIDEO_MAP_BASE");
        r.Define(r.Flag("NeedsElectricPower", true), "ELECTRIC_MATERIAL");
        r.Put(6, r.Define(r.Flag("IsAffectedByTimeOfDay"), "AFFECTED_BY_TIMEOFDAY"));
        r.Put(7, r.Value("LightIntensityCurveSel", 4, 1, 0, 0, 0));
        r.Put(8, r.Value("LightOffColor", 3, .25f, .25f, .25f));
    }

    /// <summary>
    /// The blending the shader's blend (0 opaque or by alpha, 1 added, 2 premultiplied, 3 no colour) and the material's
    /// flags take from the descriptor's BlendingType: 1 Alpha; 2 Additive, with 3 Screen and 5 Multiply add drawn added
    /// too; 4 Pre-multiplied alpha; 6 ZMask and 9 WaterMask, which write no colour. The engine's blend states are set in
    /// code: the game's shaders write their additive alpha as unused (One, One).
    /// </summary>
    internal static int Blending(WatchDogsMaterialReader r)
    {
        var m = r.Material;
        switch (r.Blending)
        {
            case MaterialBlending.Alpha:
                m.Blended = true;
                return 0;
            case MaterialBlending.Additive or MaterialBlending.Screen or MaterialBlending.MultiplyAdd:
                m.Blended = true;
                m.Additive = true;
                return 1;
            case MaterialBlending.PremultipliedAlpha:
                m.Blended = true;
                return 2;
            case MaterialBlending.ZMask or MaterialBlending.WaterMask:
                m.Blended = true;
                return 3;
            default:
                return 0;
        }
    }
}
