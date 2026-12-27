using System.Globalization;
using HikariHopper.Core;
using HikariHopper.Rendering;

namespace HikariHopper.Games.Rdr2.Files;

/// <summary>
/// What Red Dead Redemption 2 gives the 3D viewer for one of its models (<see cref="GameModule.ModelInputs"/>): the
/// dictionaries RedFury looks in for its textures, and the game's collision materials.
/// </summary>
internal static class Rdr2ModelInputs
{
    public static ModelGameInputs For(LoadedGame game, string modelName) => game.Keys is not Rdr2Keys keys ? ModelGameInputs.None : new()
    {
        Dictionaries = Rendering.Rdr2ModelFormat.Instance.IsDrawable(modelName) ? Dictionaries(Rdr2TextureIndex.ForGame(game.Root, keys.Crypto), modelName) : null,
        // A navmesh is the one that collides with nothing.
        CollisionMaterials = modelName.EndsWith(".ynv", StringComparison.OrdinalIgnoreCase)
            ? null : Opaque(Rdr2CollisionMaterials.ForGame(game.Root, keys.Crypto)),
    };

    // The catalog as the viewer carries it, which only this game's model format reads.
    private static async Task<object?> Opaque(Task<RedFury.Collisions.CollisionMaterialCatalog?> catalog) => await catalog.ConfigureAwait(false);

    /// <summary>
    /// The game's dictionaries for a model, in the order RedFury looks in them (<see cref="Rdr2TextureIndex"/>): the
    /// high-definition ones bound to it (its own taking the place of the textures it embeds), then its archetypes' and
    /// the one sharing its name, each with its parents; each read when the search reaches it, and parsed once for every
    /// model that reads it.
    /// </summary>
    private static async Task<IReadOnlyList<HikariHopper.Rendering.NearbyDictionary>> Dictionaries(Rdr2TextureIndex index, string modelName)
    {
        string stem = Path.GetFileNameWithoutExtension(modelName);
        // Named, or shown as its hash where the game's names don't say (0x1A2B3C4D.ydr).
        uint asset = stem.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            && uint.TryParse(stem[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint hash)
            ? hash : RedFury.Hashing.Jenkins.Hash(stem);
        byte extension = Path.GetExtension(modelName).ToLowerInvariant() switch { ".yft" => 3, ".ydd" => 4, _ => 2 };
        var found = await index.DictionariesFor(asset, extension).ConfigureAwait(false);
        return [.. found.Select(dictionary =>
        {
            string inside = string.Join('/', dictionary.Indices);
            return new HikariHopper.Rendering.NearbyDictionary($"{dictionary.Archive}[{inside}]", dictionary.Size,
                () => index.ReadDictionary(dictionary.Archive, dictionary.Indices),
                HikariHopper.Rendering.NearbyDictionary.KeyFor(Path.Combine(index.Root, dictionary.Archive), inside))
            { OwnHighDefinition = dictionary.OwnHighDefinition };
        })];
    }
}
