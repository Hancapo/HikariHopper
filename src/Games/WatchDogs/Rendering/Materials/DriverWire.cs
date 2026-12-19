namespace HikariHopper.Games.WatchDogs;

/// <summary>
/// DriverWire's constants and textures for driverwire.wgsl (meta\mesh_driverwire.fx), whose header lists the
/// layout. It has one variation for the viewer (AMBIENT, SUN, SAMPLE_SHADOW: the sun and the sky; the rest are
/// instancing, the extra lights and the depth and shadow passes). Its vertex stage builds the wire from the stored
/// template, so the viewer's shadow, which draws the template as stored, leaves it out; it's blended by how much of a
/// pixel it covers (its technique's SrcAlpha, InvSrcAlpha).
/// </summary>
internal static class DriverWire
{
    public static void Fill(WatchDogsMaterialReader r)
    {
        r.Put(0, [.. r.Value("DiffuseTiling1", 2, 1, 1), r.Scalar("WireRadius", 2)]);
        r.Put(1, r.Value("DiffuseColor1", 3, 1, 1, 1));
        // Mesh_BoundingBoxMin and Max, set in code: the model's box.
        var (min, max) = r.MeshBounds;
        r.Put(2, min.X, min.Y, min.Z);
        r.Put(3, max.X, max.Y, max.Z);
        r.Put(4, r.Value("WaveParams", 3));

        bool diffuse = r.Texture(0, "DiffuseTexture1");
        _ = diffuse;

        var m = r.Material;
        m.ColourSlot = 0;
        m.Blended = true;
        m.ShapedInVertexStage = true;
        r.Define(true, "AMBIENT");
        r.Define(true, "SUN");
        r.Define(true, "SAMPLE_SHADOW");
    }
}
