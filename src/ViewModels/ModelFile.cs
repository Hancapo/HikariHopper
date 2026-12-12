using HikariHopper.Textures;
using HikariHopper.Games.Gta5.Rendering;

namespace HikariHopper.ViewModels;

/// <summary>
/// A collision, navmesh, drawable or fragment file opened for the 3D viewer: its name and its bytes, and for a drawable
/// the texture dictionaries found beside it.
/// </summary>
public sealed record ModelFile(string Name, byte[] Data)
{
    /// <summary>The largest file the viewer reads.</summary>
    public const long MaxSize = 256L * 1024 * 1024;

    /// <summary>The .ytd files named for a drawable (<see cref="DictionaryNames"/>), read, in that order.</summary>
    public IReadOnlyList<byte[]> Dictionaries { get; init; } = [];

    /// <summary>
    /// The game's dictionaries for a drawable, as the game finds them: those its archetypes name and their parents
    /// (gtxd), searched after <see cref="Dictionaries"/> and before <see cref="Nearby"/>. Null outside a game; until the
    /// game's tables are ready, it waits for them.
    /// </summary>
    internal Task<IReadOnlyList<Rendering.NearbyDictionary>>? GameDictionaries { get; init; }

    /// <summary>
    /// The game's dictionaries that hold a texture of a name, nearest the drawable first, from its texture directory
    /// (<see cref="Core.GameTextureDirectory"/>), searched after <see cref="GameDictionaries"/>; none when the game has none,
    /// null when it can't say, and then <see cref="Nearby"/> are searched instead. Null outside a game.
    /// </summary>
    internal Func<string, IReadOnlyList<Rendering.NearbyDictionary>?>? GameHolding { get; init; }

    /// <summary>For a Red Dead Redemption 2 collision opened from its game, the game's collision materials; null otherwise.</summary>
    internal Task<RedFury.Collisions.CollisionMaterialCatalog?>? CollisionMaterials { get; init; }

    /// <summary>The sun's and moon's paths across the game's sky, from its <c>time.xml</c>; null outside a game.</summary>
    internal Task<Rendering.SkyPath>? GameSky { get; init; }

    /// <summary>
    /// The game's car colours and the model's combinations of them, for a vehicle opened from a game; none outside one.
    /// </summary>
    internal Task<CarPaints?>? GamePaints { get; init; }

    /// <summary>
    /// Opens the file's embedded textures in the texture viewer, as the 3D viewer has them now, or none for a file that
    /// can't; each save in the editor goes into the 3D viewer's drawable (<see cref="EmbeddedTextures.Saved"/>), which
    /// writes them when it is saved.
    /// </summary>
    internal Action<EmbeddedTextures>? OpenTextures { get; init; }

    /// <summary>Where the viewer saves the file once its shader values are changed; none for one it can't save.</summary>
    internal SaveTarget? SaveTarget { get; init; }

    /// <summary>
    /// The other .ytd files beside a drawable, read only if a texture is still missing and the game's texture directory
    /// can't say where it is (<see cref="GameHolding"/>): a vehicle's parent dictionary (its interior's, say) is among
    /// them under a name of its own.
    /// </summary>
    internal IReadOnlyList<Rendering.NearbyDictionary> Nearby { get; init; } = [];

    /// <summary>Whether a file of this name is a drawable, a drawable dictionary or a fragment, which have textures.</summary>
    public static bool IsDrawableName(string name) =>
        Path.GetExtension(name).ToLowerInvariant() is ".ydr" or ".ydd" or ".yft";

    /// <summary>
    /// The texture dictionaries that usually hold a drawable's textures when it doesn't embed them, in the order they're
    /// looked in: the one sharing its name; for a vehicle's high-detail model (adder_hi.yft), its own (adder+hi.ytd)
    /// and then the vehicle's; and for any fragment, the textures vehicles share (vehshare.ytd).
    /// </summary>
    public static IReadOnlyList<string> DictionaryNames(string name)
    {
        if (!IsDrawableName(name))
            return [];
        string stem = Path.GetFileNameWithoutExtension(name);
        var names = new List<string>();
        bool fragment = name.EndsWith(".yft", StringComparison.OrdinalIgnoreCase);
        if (fragment && stem.EndsWith("_hi", StringComparison.OrdinalIgnoreCase))
        {
            string vehicle = stem[..^3];
            names.Add(vehicle + "+hi.ytd");
            names.Add(vehicle + ".ytd");
        }
        else
            names.Add(stem + ".ytd");
        if (fragment)
            names.Add("vehshare.ytd");
        return names;
    }
}

/// <summary>
/// A drawable's embedded textures as the 3D viewer has them, for the texture editor: the file's name and the bytes the
/// viewer reads it from, and for a fragment or a dictionary the textures given to it since (null while they're still the
/// file's own). Each save in the editor is told to <see cref="Saved"/>, and goes into the viewer, not the file.
/// </summary>
internal sealed record EmbeddedTextures(string Name, byte[] Data, IReadOnlyList<DictionaryTexture>? Textures, Action<SavedDocument> Saved);
