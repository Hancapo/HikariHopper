using HikariHopper.Rendering;
using HikariHopper.Rendering.Animation;
using HikariHopper.Rendering.World;
using HikariHopper.Textures;

namespace HikariHopper.Games.Gta5.World;

/// <summary>GTA V's world assets made ready to draw (WorldAsset) from the scenes GtaWorldIndex reads.</summary>
internal static class GtaWorldAssets
{
    /// <summary>
    /// An asset made ready from its scene: each level's switch distance its drawables' furthest (unlimited where none
    /// says), what its textures hold, the dictionaries' shared with other assets, and what the game animates it with.
    /// </summary>
    public static WorldAsset From(WorldAssetKey key, DrawableScene scene, IEnumerable<FiveFury.Drawables.Drawable> drawables,
        Func<DictionaryTexture, WorldTextureId?>? identify = null, bool tree = false, string name = "", SceneAnimation? animation = null,
        WorldLayout? upload = null)
    {
        float[] distances = [0, 0, 0, 0];
        foreach (FiveFury.Drawables.Drawable drawable in drawables)
            for (int lod = 0; lod < WorldAsset.Lods; lod++)
                if (drawable.Lods[(CommonFury.Assets.DrawableLod)lod] is { Models.Count: > 0, Distance: > 0 and var distance })
                    distances[lod] = Math.Max(distances[lod], distance);
        return new WorldAsset(key, scene, distances, WorldLightBones.Carrying(scene.Lights, scene.LightCoronas, scene.LightRules), identify, animation, upload)
        {
            Tree = tree,
            Connectors = GtaStuntConnectors.Find(name, scene),
        };
    }
}
