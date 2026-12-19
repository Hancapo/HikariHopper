namespace HikariHopper.Games.WatchDogs;

/// <summary>
/// DriverMinimap's constants and textures for driverminimap.wgsl (meta\mesh_driverminimap.fx), whose header
/// lists the layout. Its variation from the descriptor's interface: DiffuseTexture0 set (USE_DIFFUSETEXTURE0, the world
/// mode's pattern, on screen or by the map's UVs with UseUVs), DiffuseTexture1 set (USE_DIFFUSETEXTURE1, the grid mode's
/// pattern). Drawn opaque. The minimap modifier's values are the engine's; they stand in as the plain world map.
/// </summary>
internal static class DriverMinimap
{
    public static void Fill(WatchDogsMaterialReader r)
    {
        r.Put(0, r.UvTiling("DiffuseUVTiling0", "DiffuseTiling0", "DiffuseUV0"));
        r.Put(1, r.UvTiling("DiffuseUVTiling1", "DiffuseTiling1", "DiffuseUV1"));
        r.Put(2, [.. r.Value("DiffuseColor", 3, 1, 1, 1), r.Scalar("Opacity", 1)]);
        r.Put(3, [.. r.Value("HemiSkyColor", 3, .65f, .65f, .75f), r.Flag("UseUVs") ? 1 : 0]);
        r.Put(4, r.Value("HemiGroundColor", 3, .65f, .75f, .65f));

        bool diffuse0 = r.Texture(0, "DiffuseTexture0");
        bool diffuse1 = r.Texture(1, "DiffuseTexture1");
        r.Put(5, r.Define(diffuse0, "USE_DIFFUSETEXTURE0"), r.Define(diffuse1, "USE_DIFFUSETEXTURE1"));

        // MinimapModifier.fx, set in code: TransitionParameters (centre; dot shading outside and inside the radius) with
        // no transition running, TransitionRadius, the dot shading's gradient (MeshParams.w, one over a guessed 100 m)
        // and offset (DotParams.w), the pattern's screen scale (FogOfWarGlitchTextureParam.x, one 64-pixel tile), and no
        // OverlayColor.
        r.Put(6, 0, 0, 0, 0);
        r.Put(7, 0, .01f, 0, 1f / 64);
        r.Put(8, 0, 0, 0, 0);

        var m = r.Material;
        m.ColourSlot = 0;
    }
}
