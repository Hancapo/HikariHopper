namespace HikariHopper.Games.WatchDogs;

/// <summary>
/// DriverWaterDecal's constants and textures for driverwaterdecal.wgsl (meta\mesh_driverwaterdecal.fx), whose
/// header lists the layout. Its variation from the descriptor's interface: UseBaseSurfaceNormal keeps the normal beneath
/// (PRESERVE_NORMAL), otherwise NormalTexture1 is its normal map (NORMALMAP) or, without one, the vertex normal is
/// blended in; a mask when SpecularTexture1 is set (SPECULARMAP). Every one is a blended decal (GBUFFER_BLENDED).
/// </summary>
internal static class DriverWaterDecal
{
    public static void Fill(WatchDogsMaterialReader r)
    {
        r.Put(0, r.UvTiling("OpacityUVTiling1", "OpacityTiling1", "OpacityUV1"));
        r.Put(1, r.UvTiling("NormalUVTiling1", "NormalTiling1", "NormalUV1"));
        r.Put(2, r.UvTiling("SpecularUVTiling1", "SpecularTiling1", "SpecularUV1"));
        r.Put(3, r.Value("SpecularPower", 4, 16, 0, 16f / 8192, 0));
        r.Put(4, [.. r.Value("FresnelMinimum", 2, .06f, .94f), r.Scalar("FresnelPower", 2), r.Scalar("Reflectance", .04f)]);
        r.Put(5, [.. r.Value("NormalIntensity", 2, 1, 0), r.Flag("AlwaysVisible") ? 1 : 0]);

        bool opacity = r.Texture(0, "OpacityTexture1");
        bool preserveNormal = r.Flag("UseBaseSurfaceNormal");
        bool normalTexture = !preserveNormal && r.Texture(1, "NormalTexture1");
        bool mask = r.Texture(2, "SpecularTexture1");
        _ = opacity;

        r.Define(preserveNormal, "PRESERVE_NORMAL");
        r.Put(6, !preserveNormal ? 1 : 0, r.Define(normalTexture, "NORMALMAP"), r.Define(mask, "SPECULARMAP"));

        var m = r.Material;
        m.Blended = true;
        m.ColourSlot = 0;
        r.Define(true, "GBUFFER_BLENDED");
    }
}
