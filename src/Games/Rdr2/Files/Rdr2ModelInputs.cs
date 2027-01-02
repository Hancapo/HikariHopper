using System.Globalization;
using HikariHopper.Core;
using HikariHopper.Rendering;

namespace HikariHopper.Games.Rdr2.Files;

/// <summary>
/// What Red Dead Redemption 2 gives the 3D viewer for one of its models (<see cref="GameModule.ModelInputs"/>): the
/// dictionaries RedFury looks in for its textures, its animation, and the game's collision materials.
/// </summary>
internal static class Rdr2ModelInputs
{
    public static ModelGameInputs For(LoadedGame game, string modelName) => game.Keys is not Rdr2Keys keys ? ModelGameInputs.None : new()
    {
        Dictionaries = Rendering.Rdr2ModelFormat.Instance.IsDrawable(modelName) ? Dictionaries(Rdr2TextureIndex.ForGame(game.Root, keys.Crypto), modelName) : null,
        Animation = Path.GetExtension(modelName).ToLowerInvariant() is ".ydr" or ".yft" ? AnimationOf(Rdr2TextureIndex.ForGame(game.Root, keys.Crypto), modelName) : null,
        // A navmesh is the one that collides with nothing.
        CollisionMaterials = modelName.EndsWith(".ynv", StringComparison.OrdinalIgnoreCase)
            ? null : Opaque(Rdr2CollisionMaterials.ForGame(game.Root, keys.Crypto)),
    };

    // A model's name's hash: named, or shown as its hash where the game's names don't say (0x1A2B3C4D.ydr).
    internal static uint AssetOf(string modelName)
    {
        string stem = Path.GetFileNameWithoutExtension(modelName);
        return stem.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            && uint.TryParse(stem[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint hash)
            ? hash : RedFury.Hashing.Jenkins.Hash(stem);
    }

    /// <summary>How the game animates an object, whose archetype names the dictionary of its clips; none for one without, or that can't be read.</summary>
    private static async Task<HikariHopper.Rendering.Animation.SceneAnimation?> AnimationOf(Rdr2TextureIndex index, string modelName)
    {
        if (await index.ClipsFor(AssetOf(modelName)).ConfigureAwait(false) is not var (archive, indices, name))
            return null;
        try
        {
            return Rendering.Rdr2Animation.Read(RedFury.Ycd.Ycd.Read(index.ReadDictionary(archive, indices)), name);
        }
        catch (Exception error) when (OperationErrors.IsExpected(error))
        {
            Serilog.Log.Warning(error, "Couldn't read {Model}'s animation from {Archive}", modelName, archive);
            return null;
        }
    }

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
        uint asset = AssetOf(modelName);
        byte extension = Path.GetExtension(modelName).ToLowerInvariant() switch { ".yft" => 3, ".ydd" => 4, _ => 2 };
        var found = await index.DictionariesFor(asset, extension).ConfigureAwait(false);
        return [.. found.Select(dictionary =>
        {
            string inside = string.Join('/', dictionary.Indices);
            return new HikariHopper.Rendering.NearbyDictionary($"{dictionary.Archive}[{inside}]", dictionary.Size,
                () => index.ReadDictionary(dictionary.Archive, dictionary.Indices),
                HikariHopper.Rendering.NearbyDictionary.KeyFor(Path.Combine(index.Root, dictionary.Archive), inside))
            {
                OwnHighDefinition = dictionary.OwnHighDefinition,
                Where = () => World.Rdr2WorldFiles.Locate(index.Root, Path.Combine(index.Root, dictionary.Archive), dictionary.Indices, index.Crypto) is { } file ? Path.Combine([index.Root, .. file.Path.Split('/')]) : null,
            };
        })];
    }
}
