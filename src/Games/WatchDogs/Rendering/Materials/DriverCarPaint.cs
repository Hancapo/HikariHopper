namespace HikariHopper.Games.WatchDogs;

/// <summary>
/// DriverCarPaint's constants and textures for drivercarpaint.wgsl (meta\mesh_drivercarpaint.fx), whose header
/// lists the layout. Its variation from the descriptor's interface: the wear mask when SpecularTexture1 is set
/// (SPECULARMAP, with the bump of its defects), the decal when DecalTexture is (DECALMAP), and the alpha test when
/// AlphaTestEnabled is on and the damage texture holding its cut-out is found (ALPHA_TEST). The paint has no colour
/// texture: the decal's slot stands as its colour slot.
/// </summary>
internal static class DriverCarPaint
{
    public static void Fill(WatchDogsMaterialReader r)
    {
        r.Put(0, r.UvTiling("SpecularUVTiling1", "SpecularTiling1", "SpecularUV1"));
        r.Put(1, r.UvTiling("DamageUVTiling1", "DamageTiling1", "DamageUV1"));
        r.Put(2, r.UvTiling("DecalUVTiling", "DecalTiling", "DecalUV"));
        r.Put(3, [.. r.Value("DiffuseColor1", 3, 1, 1, 1), r.Scalar("BottomDarkening", .7f)]);
        r.Put(4, [.. r.Value("DiffuseColor2", 3, .5f, .5f, .5f), r.Scalar("Reflectance", .04f)]);
        r.Put(5, r.Value("SpecularPower", 4, 16, 0, 16f / 8192, 0));
        r.Put(6, r.Value("Maskcoef", 4, 0, 0, 0, 4));
        // The alpha test's reference is the engine's RenderState AlphaValues.x, set in code: one half until it's known.
        r.Put(7, [.. r.Value("DustColor", 3, .5f, .5f, .5f), .5f]);

        bool mask = r.Texture(0, "SpecularTexture1");
        bool damage = r.Texture(1, "DamageTexture1");
        bool decal = r.Texture(2, "DecalTexture");

        var m = r.Material;
        m.ColourSlot = 2;
        m.DoubleSided = r.Flag("TwoSided");
        m.AlphaTest = r.Flag("AlphaTestEnabled") && damage;
        r.Put(8, [.. r.Value("Intensities", 2, .3f, .5f), r.Flag("DualCarpaint") ? 1f : 0f]);
        r.Put(9, r.Define(mask, "SPECULARMAP"), r.Define(decal, "DECALMAP"), r.Define(m.AlphaTest, "ALPHA_TEST"));
    }
}
