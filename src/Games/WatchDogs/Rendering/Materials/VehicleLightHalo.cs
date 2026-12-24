using DogsFury.Materials;

namespace HikariHopper.Games.WatchDogs;

/// <summary>
/// VehicleLightHalo's constants and textures for vehiclelighthalo.wgsl (meta\mesh_vehiclelighthalo.fx), whose
/// header lists the layout. Its blending from the descriptor's BlendingType combo box: 0 opaque, 1 alpha, 2 additive,
/// 3 screen and 5 multiply add drawn additive (the viewer has no such blends), 4 pre-multiplied alpha, 6 ZMask (depth
/// only: no colour). The vehicle's lights are taken as on: USE_INTENSITIES (the engine's choice, with its run-time
/// modifier) reads the material's own HaloIntensities0..4, one each by default.
/// </summary>
internal static class VehicleLightHalo
{
    public static void Fill(WatchDogsMaterialReader r)
    {
        r.Put(0, [.. r.Value("DiffuseColor1", 3, 1, 1, 1), r.Scalar("HDRMul", 1)]);
        // The alpha test's reference is the engine's RenderState AlphaValues.x, set in code: one half until it's known.
        r.Put(1, [.. r.Value("DiffuseTiling1", 2, 1, 1), r.Scalar("NormalAttenuationPower", 2), .5f]);
        for (int i = 0; i < 5; i++)
            r.Put(2 + i, r.Value($"HaloIntensities{i}", 4, 1, 1, 1, 1));

        r.Texture(0, "DiffuseTexture1");

        var m = r.Material;
        m.ColourSlot = 0;
        m.DoubleSided = r.TwoSided;
        m.AlphaTest = r.AlphaTest;
        MaterialBlending blending = r.Blending;
        m.Blended = blending is >= MaterialBlending.Alpha and <= MaterialBlending.MultiplyAdd;
        m.Additive = blending is MaterialBlending.Additive or MaterialBlending.Screen or MaterialBlending.MultiplyAdd;
        r.Put(7, r.Define(true, "USE_INTENSITIES"), r.Define(m.AlphaTest, "ALPHA_TEST"), blending == MaterialBlending.PremultipliedAlpha ? 1 : 0, blending == MaterialBlending.ZMask ? 1 : 0);
    }
}
