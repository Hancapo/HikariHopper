namespace HikariHopper.Games.WatchDogs;

/// <summary>
/// RealTreeDriverTrunk's constants and textures for realtreedrivertrunk.wgsl (meta\realtree_drivertrunk.fx),
/// whose header lists the layout. Its variation from the descriptor's interface: a normal map when NormalTexture1 is set
/// (NORMALMAP), a gloss and specular occlusion map when SpecularTexture1 is (SPECULARMAP), a second diffuse blended in by
/// the vertex colour's green when DiffuseTexture2 is (DIFFUSEMAP2). Opaque, drawn from the front.
/// </summary>
internal static class RealTreeDriverTrunk
{
    public static void Fill(WatchDogsMaterialReader r)
    {
        r.Put(0, [.. r.Value("DiffuseTiling1", 2, 1, 1), .. r.Value("DiffuseTiling2", 2, 1, 1)]);
        r.Put(1, [.. r.Value("NormalTiling1", 2, 1, 1), .. r.Value("SpecularTiling1", 2, 1, 1)]);
        r.Put(2, r.Value("SpecularPower", 4, 16, 0, 16f / 8192, 0));
        r.Put(3, [.. r.Value("DiffuseColor1", 3, 1, 1, 1), r.Scalar("Reflectance", .04f)]);
        r.Put(4, [.. r.Value("DiffuseColor2", 3, 1, 1, 1), r.Scalar("OcclusionIntensity", 1)]);

        bool diffuse = r.Texture(0, "DiffuseTexture1");
        bool diffuse2 = r.Texture(1, "DiffuseTexture2");
        bool normalMap = r.Texture(2, "NormalTexture1");
        bool mask = r.Texture(3, "SpecularTexture1");
        _ = diffuse;

        r.Material.ColourSlot = 0;
        r.Put(5, r.Define(normalMap, "NORMALMAP"), r.Define(mask, "SPECULARMAP"), r.Define(diffuse2, "DIFFUSEMAP2"));
    }
}
