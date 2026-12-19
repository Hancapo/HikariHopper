using CommonFury.Numerics;
using HikariHopper.Textures;

namespace HikariHopper.Rendering;

/// <summary>
/// A 3D file's content for the viewport: its triangles, and the box around them. Collisions and navmeshes are placed
/// at their map coordinates, so the viewer goes to them rather than to the world's origin; a drawable is shown around
/// its own origin, with its materials, as <see cref="Surfaces"/>.
/// </summary>
internal sealed record ModelContent(Aabb3 Box, ViewportMesh Mesh, DrawableScene? Surfaces = null)
{
    /// <summary>
    /// Reads a model, collision or navmesh of any game's, by its game's <see cref="ModelFormat"/>. A drawable's
    /// textures come from its own dictionary, then from <paramref name="dictionaries"/> (the dictionaries named for it,
    /// in order), and then, each read only for a texture still missing, from <paramref name="nearby"/> (the game's
    /// dictionaries for it), the ones the game's texture directory names (<paramref name="elsewhere"/>), and, when it
    /// can't say, <paramref name="beside"/> (the other dictionaries beside it). Dictionaries that can't be read are
    /// left out. <paramref name="overrides"/> take the place of textures of their names, by the names
    /// <paramref name="renamed"/> gives them now.
    /// </summary>
    /// <exception cref="InvalidDataException">The file isn't one this can read.</exception>
    public static ModelContent Read(string name, ReadOnlySpan<byte> data, IReadOnlyList<byte[]>? dictionaries = null,
        IReadOnlyList<NearbyDictionary>? nearby = null, IReadOnlyList<DictionaryTexture>? overrides = null,
        Func<string, IReadOnlyList<NearbyDictionary>?>? elsewhere = null, IReadOnlyList<NearbyDictionary>? beside = null,
        object? collisionMaterials = null, IReadOnlyDictionary<string, string>? renamed = null, ModelSource? source = null) =>
        ModelFormat.Of(name, data).Read(name, data, new ModelReadInputs
        {
            Source = source,
            Dictionaries = dictionaries ?? [],
            Nearby = nearby ?? [],
            Overrides = overrides,
            Elsewhere = elsewhere,
            Beside = beside,
            CollisionMaterials = collisionMaterials,
            Renamed = renamed,
        });

    /// <summary>The textures a model of any game's carries in its own dictionaries, each name once.</summary>
    /// <exception cref="InvalidDataException">The file isn't a model this can read.</exception>
    public static IReadOnlyList<DictionaryTexture> EmbeddedTextures(string name, ReadOnlySpan<byte> data) =>
        ModelFormat.Of(name, data).EmbeddedTextures(name, data);
}
