namespace HikariHopper.Games.WatchDogs;

/// <summary>
/// NeonSign's constants and textures for neonsign.wgsl (meta\mesh_neonsign.fx), whose header lists the layout.
/// Its variation from the descriptor's interface: AnimType 0 SCROLLING, 1 FLASHING, 2 ALTERNATING, 3 ALTERNATING_THEN_FULL;
/// BACK_AND_FORTH from BackAndForth (scrolling and alternating only) and FADE from Fade (scrolling and flashing only), as
/// the meta.xml's options and the UI's hide_if have them; AnimMaskChannel 3 MASK_FROM_ALPHA_CHANNEL, 0 to 2 the mask's
/// channel (ActiveMaskChannel, when the file doesn't store it); MASK_TEXTURE when MaskTexture1 is set; the lights' defines
/// from NeedsElectricPower and IsAffectedByTimeOfDay, with the same light curves and blending as Unlit.
/// </summary>
internal static class NeonSign
{
    public static void Fill(WatchDogsMaterialReader r)
    {
        r.Put(0, [.. r.Value("DiffuseTiling1", 2, 1, 1), .. r.Value("MaskTiling1", 2, 1, 1)]);
        r.Put(1, [.. r.Value("DiffuseColor1", 3, 1, 1, 1), r.Scalar("HDRMul", 1)]);

        int channel = r.Integer("AnimMaskChannel");
        float[] active = [channel == 0 ? 1f : 0f, channel == 1 ? 1f : 0f, channel == 2 ? 1f : 0f];
        if (r.File.Find("ActiveMaskChannel") is not null)
            active = r.Value("ActiveMaskChannel", 3);
        r.Put(2, [.. active, r.Scalar("ChaosBias", 1)]);

        int animType = Math.Clamp(r.Integer("AnimType"), 0, 3);
        r.Put(3, r.Scalar("AnimSpeed", 1), r.Scalar("Threshold", .5f), r.Value("Parameters", 4)[0], animType);

        bool diffuse = r.Texture(0, "DiffuseTexture1");
        bool mask = r.Texture(1, "MaskTexture1");
        _ = diffuse;

        var m = r.Material;
        m.ColourSlot = 0;
        m.DoubleSided = r.Flag("TwoSided");
        bool backAndForth = r.Flag("BackAndForth") && animType is 0 or 2;
        bool fade = r.Flag("Fade") && animType is 0 or 1;
        r.Put(4, r.Define(channel == 3, "MASK_FROM_ALPHA_CHANNEL"), r.Define(backAndForth, "BACK_AND_FORTH"), r.Define(fade, "FADE"),
            Unlit.Blending(r));
        r.Define(animType == 0, "SCROLLING");
        r.Define(animType == 1, "FLASHING");
        r.Define(animType == 2, "ALTERNATING");
        r.Define(animType == 3, "ALTERNATING_THEN_FULL");
        r.Define(mask && channel != 3, "MASK_TEXTURE");
        r.Define(r.Flag("NeedsElectricPower", true), "ELECTRIC_MATERIAL");
        r.Put(5, r.Define(r.Flag("IsAffectedByTimeOfDay"), "AFFECTED_BY_TIMEOFDAY"));
        r.Put(6, r.Value("LightIntensityCurveSel", 4, 1, 0, 0, 0));
    }
}
