namespace HikariHopper.Games.WatchDogs;

/// <summary>
/// DriverWater's constants and textures for driverwater.wgsl (meta\mesh_driverwater.fx), whose header lists
/// the layout. Its colour pass has one variation for the viewer (SUN, AMBIENT, SAMPLE_SHADOW: the sun and the sky; the
/// rest are weather, instancing and spline lofts) and always blends, adding its colour over what it keeps of the scene.
/// </summary>
internal static class DriverWater
{
    public static void Fill(WatchDogsMaterialReader r)
    {
        r.Put(0, r.UvTiling("NormalUVTiling1", "NormalTiling1", "NormalUV1"));
        r.Put(1, r.UvTiling("SpecularUVTiling1", "SpecularTiling1", "SpecularUV1"));
        r.Put(2, r.Value("SpecularPower", 4, 16, 0, 16f / 8192, 0));
        r.Put(3, r.Value("WaterParameters1", 4, .01f, .8f, 2, .15f));
        r.Put(4, r.Value("WaterParameters2", 4, 1, 0, 0, 0));
        r.Put(5, [.. r.Value("DiffuseColor1", 3, 1, 1, 1), r.Scalar("Reflectance", .04f)]);
        r.Put(6, [.. r.Value("DiffuseColor2", 3, 1, 1, 1), r.Scalar("NormalIntensity", 1)]);

        bool normalMap = r.Texture(0, "NormalTexture1");
        bool mask = r.Texture(1, "SpecularTexture1");
        _ = mask;
        r.Put(7, normalMap ? 1 : 0);

        var m = r.Material;
        m.Blended = true;
        m.DoubleSided = r.Flag("TwoSided");
        m.ColourSlot = 1;
        r.Define(true, "SUN");
        r.Define(true, "AMBIENT");
        r.Define(true, "SAMPLE_SHADOW");
    }
}
