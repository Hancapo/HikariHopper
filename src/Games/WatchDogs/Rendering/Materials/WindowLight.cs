namespace HikariHopper.Games.WatchDogs;

/// <summary>
/// WindowLight's constants and textures for windowlight.wgsl (meta\mesh_windowlight.fx), whose header lists the
/// layout. Its variation from the descriptor's interface: MASK_TEXTURE when MaskTexture1 is set, CEILINGS when
/// CeilingTexture is, ATTENUATION when NormalAttenuationPower is above nought, VERTEX_COLOR from UseVertexColor,
/// ELECTRIC_MATERIAL from NeedsElectricPower (shown on). Its technique always adds it (One, One), whatever BlendingType says.
/// </summary>
internal static class WindowLight
{
    public static void Fill(WatchDogsMaterialReader r)
    {
        r.Put(0, [.. r.Value("DiffuseTiling1", 2, 1, 1), r.Scalar("HDRMul", 1), r.Scalar("AmountOfUnlitWindows", .2f)]);
        r.Put(1, r.Value("DiffuseColor1", 3, 1, 1, 1));
        r.Put(2, [.. r.Value("MaskTiling1", 2, 1, 1), .. r.Value("LightsOffset", 2)]);
        r.Put(3, r.Value("LightIntensityCurveSel", 4, 1, 0, 0, 0));
        r.Put(5, [.. r.Value("CeilingIntensity", 3, 1, 16, 1f / 16), r.Scalar("CeilingTiling", 1)]);
        r.Put(6, [.. r.Value("CeilingHeightParams", 3), r.Scalar("CeilingHeightSpacing", 3)]);
        r.Put(7, r.Scalar("CeilingRandomUvOffset"));

        bool diffuse = r.Texture(0, "DiffuseTexture1");
        bool mask = r.Texture(1, "MaskTexture1");
        bool ceiling = r.Texture(2, "CeilingTexture");
        _ = diffuse;

        var m = r.Material;
        m.ColourSlot = 0;
        m.Blended = true;
        m.Additive = true;
        m.DoubleSided = r.Flag("TwoSided");
        // The vertex stage's pull towards the camera "to prevent zfighting of the windows layer and the buildings" (not a
        // low-res building's, which pulls 0.15 + 0.002 per metre).
        m.CameraPull = (.02f, .0002f);
        r.Put(4, r.Define(mask, "MASK_TEXTURE"), r.Define(r.Scalar("NormalAttenuationPower") > 0, "ATTENUATION"),
            r.Define(r.Flag("UseVertexColor"), "VERTEX_COLOR"), r.Define(ceiling, "CEILINGS"));
        r.Define(r.Flag("NeedsElectricPower", true), "ELECTRIC_MATERIAL");
    }
}
