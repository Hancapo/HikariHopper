namespace HikariHopper.Games.WatchDogs;

/// <summary>
/// DriverGlass's constants and textures for driverglass.wgsl (meta\mesh_driverglass.fx), whose header lists the
/// layout. It is drawn forward and blended. Its variation from the descriptor's interface: the diffuse when
/// DiffuseTexture1 is set (DIFFUSETEXTURE), its green as the opacity with "Use diffuse color as alpha"
/// (USE_DIFFUSE_AS_ALPHA), a mask when SpecularTexture1 is (SPECULARMAP), a normal map when NormalTexture1 is (NORMALMAP);
/// ReflectionTextureSource 0, "World static", is REFLECTION_STATIC, recorded only (the viewer's map stands in for the
/// static cube), and ReflectionAffectedByDaylight REFLECTION_AFFECTED_BY_DAYLIGHT, recorded only.
/// </summary>
internal static class DriverGlass
{
    public static void Fill(WatchDogsMaterialReader r)
    {
        r.Put(0, r.UvTiling("DiffuseUVTiling1", "DiffuseTiling1", "DiffuseUV1"));
        r.Put(1, r.UvTiling("SpecularUVTiling1", "SpecularTiling1", "SpecularUV1"));
        r.Put(2, r.UvTiling("NormalUVTiling1", "NormalTiling1", "NormalUV1"));
        r.Put(3, r.Value("SpecularPower", 4, 16, 0, 16f / 8192, 0));
        r.Put(4, [.. r.Value("TintColor", 3, .05f, .05f, .05f), r.Scalar("NormalIntensity", 1)]);
        r.Put(5, r.Value("Dust", 4, .5f, .5f, .5f, 0));
        r.Put(6, [.. r.Value("Opacity", 2, .25f, 0), .. r.Value("Reflectance", 2, .04f, 0)]);
        // The damage states (DAMAGE_STATES) slide by the state's index, set at run time: none, undamaged. Without them the
        // slide is by its own z (the default state, for testing).
        bool damageStates = r.Flag("DamageStateEnabled");
        float[] slide = r.Value("DamageStateUVSlide", 3);
        r.Put(7, damageStates ? 0 : slide[0] * slide[2], damageStates ? 0 : slide[1] * slide[2]);

        bool diffuse = r.Texture(0, "DiffuseTexture1");
        bool mask = r.Texture(1, "SpecularTexture1");
        bool normalMap = r.Texture(2, "NormalTexture1");

        var m = r.Material;
        m.ColourSlot = 0;
        m.Blended = true;
        m.DoubleSided = r.Flag("TwoSided");
        r.Put(8, r.Define(diffuse, "DIFFUSETEXTURE"), r.Define(diffuse && r.Flag("UseDiffuseAsAlpha"), "USE_DIFFUSE_AS_ALPHA"),
            r.Define(mask, "SPECULARMAP"), r.Define(normalMap, "NORMALMAP"));
        r.Define(damageStates, "DAMAGE_STATES");
        r.Define(r.Integer("ReflectionTextureSource") == 0, "REFLECTION_STATIC");
        r.Define(r.Flag("ReflectionAffectedByDaylight", true), "REFLECTION_AFFECTED_BY_DAYLIGHT");
    }
}
