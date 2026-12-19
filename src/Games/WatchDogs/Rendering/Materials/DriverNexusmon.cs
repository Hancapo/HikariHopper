namespace HikariHopper.Games.WatchDogs;

/// <summary>
/// DriverNexusmon's constants and textures for drivernexusmon.wgsl (meta\mesh_drivernexusmon.fx), whose header
/// lists the layout. Its variation from the descriptor's interface: a gloss and specular mask map when SpecularTexture is
/// set (SPECULARMAP), ShadingMode 1 the Gooch shading (GOOCHSHADING; 0 is Phong), with MidToneColorEnabled its mid tone
/// (GOOCHSHADING_ADDMIDTONECOLOR), RimLightEnabled the rim light (RIMLIGHTING). Forward, opaque, drawn from the front: the
/// program's colour pass writes an alpha of one and alpha-tests nothing.
/// </summary>
internal static class DriverNexusmon
{
    public static void Fill(WatchDogsMaterialReader r)
    {
        r.Put(0, r.UvTiling("DiffuseUVTiling", "DiffuseTiling", "DiffuseUV"));
        r.Put(1, r.UvTiling("SpecularUVTiling", "SpecularTiling", "SpecularUV"));
        r.Put(2, r.Value("SpecularPower", 4, 16, 0, 16f / 8192, 0));
        r.Put(3, [.. r.Value("Reflectance", 3, .04f, 0, 1), r.Scalar("RimWidthControl", .25f)]);
        r.Put(4, [.. r.Value("UserDefinedLightDirection", 3, 0, 0, -1), r.Scalar("UserDefinedLightIntensity", 1)]);
        r.Put(5, [.. r.Value("UserDefinedLightColor", 3, 1, 1, 1), r.Scalar("MidToneColorIntensity", 1)]);
        r.Put(6, [.. r.Value("UserDefinedAmbientColor", 3, .1f, .1f, .1f), r.Scalar("RimLightColorIntensity", 1)]);
        r.Put(7, r.Value("LiteColor", 3, .8f, .5f, .1f));
        r.Put(8, r.Value("DarkColor", 3, 0, 0, 0));
        r.Put(9, r.Value("WarmColor", 3, .5f, .4f, .05f));
        r.Put(10, r.Value("CoolColor", 3, .05f, .05f, .6f));
        r.Put(11, r.Value("GoochColorIntensity", 4, 1, 1, 1, 1));
        r.Put(12, r.Value("MidToneColor", 3, .8f, .5f, .1f));
        r.Put(13, r.Value("RimLightColor", 3, .9f, .9f, .9f));

        bool diffuse = r.Texture(0, "DiffuseTexture");
        bool mask = r.Texture(1, "SpecularTexture");
        _ = diffuse;

        r.Material.ColourSlot = 0;
        bool gooch = r.Integer("ShadingMode") == 1;
        r.Put(14, r.Define(mask, "SPECULARMAP"), r.Define(gooch, "GOOCHSHADING"),
            r.Define(gooch && r.Flag("MidToneColorEnabled"), "GOOCHSHADING_ADDMIDTONECOLOR"), r.Define(r.Flag("RimLightEnabled"), "RIMLIGHTING"));
        r.Define(true, "FORWARD_LIGHTING");
    }
}
