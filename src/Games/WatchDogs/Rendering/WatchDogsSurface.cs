using HikariHopper.Rendering;
using HikariHopper.Textures;

namespace HikariHopper.Games.WatchDogs;

internal sealed class WatchDogsSurface : SceneMaterial
{
    public WatchDogsMaterial? Material { get; private init; }
    public DictionaryTexture? Diffuse { get; private init; }
    public WatchDogsEnvironment? Environment { get; set; }
    private bool Added { get; init; }

    internal override bool DrawnInWorld => !Added && Material?.Additive != true;
    internal override IEnumerable<DictionaryTexture?> BoundTextures() => Material?.Textures ?? [Diffuse];

    public static WatchDogsSurface Shaded(WatchDogsMaterial material) =>
        new()
        {
            Shader = material.Type,
            Material = material,
            Diffuse = material.Textures[material.ColourSlot],
            AlphaMode = material.Blended ? AlphaMode.Blend : material.AlphaTest ? AlphaMode.Mask : AlphaMode.Opaque,
            MissingTextures = material.MissingTextures,
        };

    public static WatchDogsSurface PlainSurface(string path, DictionaryTexture? diffuse = null,
        IReadOnlyList<string>? missing = null, bool added = false) => new()
        {
            Added = added,
            Shader = Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(path)),
            Diffuse = diffuse,
            MissingTextures = missing ?? [],
        };
}
