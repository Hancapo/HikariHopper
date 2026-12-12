using System.Collections.Concurrent;
using System.Globalization;
using HikariHopper.Core;
using HikariHopper.Rendering;

namespace HikariHopper.Games.Gta5.Files;

/// <summary>
/// What GTA V gives the 3D viewer for one of its models (<see cref="GameModule.ModelInputs"/>): the dictionaries its
/// archetypes name and their parents, its texture directory, a vehicle's paints, and the game's sky.
/// </summary>
internal static class GtaModelInputs
{
    public static GtaModelGameInputs For(LoadedGame game, string modelName, string? gamePath) => new()
    {
        Dictionaries = HikariHopper.Rendering.ModelFormat.IsDrawableName(modelName) ? Dictionaries(game, modelName) : null,
        Holding = Holding(game, gamePath),
        Paints = modelName.EndsWith(".yft", StringComparison.OrdinalIgnoreCase) ? GameTextures.ForGame(game).PaintsFor(modelName) : null,
        Sky = SkyOf(game),
    };

    /// <summary>
    /// The game's dictionaries for a drawable's textures (<see cref="GameTextures"/>): the ones its archetypes name and
    /// their parents, each read when the search reaches it, with a reader of its own, off the UI thread; none for a
    /// drawable no archetype names.
    /// </summary>
    private static async Task<IReadOnlyList<HikariHopper.Rendering.NearbyDictionary>> Dictionaries(LoadedGame game, string modelName)
    {
        IReadOnlyList<GameDictionary> found = await GameTextures.ForGame(game).DictionariesFor(modelName).ConfigureAwait(false);
        // And the texture directory, which says where the rest are (Holding): a model shown before either is ready is
        // read again with both once they are. One that can't be read only leaves the rest to search for.
        try
        {
            await GameTextureDirectory.ForGame(game).Load().ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
        }
        return [.. found.Select(dictionary => GameFileDictionary(game, dictionary))];
    }

    private static HikariHopper.Rendering.NearbyDictionary GameFileDictionary(LoadedGame game, GameDictionary dictionary) =>
        new(Path.GetFileName(dictionary.Path), dictionary.Size, () => GameFiles.Read(game, dictionary.Path),
            HikariHopper.Rendering.NearbyDictionary.KeyForGameFile(game.Root, dictionary.Path))
        { OwnHighDefinition = dictionary.OwnHighDefinition };

    /// <summary>How many of the dictionaries holding a texture of a name are tried for it, nearest first.</summary>
    internal const int HoldersTried = 4;

    /// <summary>
    /// The game's dictionaries holding a texture of a name, nearest the drawable at <paramref name="modelPath"/> (from the
    /// game folder) first, from the game's texture directory (<see cref="GameTextureDirectory"/>); null for a drawable
    /// outside the game's RPFs, which the directory doesn't cover; the lookup then searches beside it instead.
    /// </summary>
    internal static Func<string, IReadOnlyList<HikariHopper.Rendering.NearbyDictionary>?>? Holding(LoadedGame game, string? modelPath)
    {
        if (modelPath is null || !HikariHopper.Rendering.ModelFormat.IsDrawableName(modelPath)
            || !modelPath.Split('/')[..^1].Any(part => part.EndsWith(".rpf", StringComparison.OrdinalIgnoreCase)))
            return null;
        GameTextureDirectory directory = GameTextureDirectory.ForGame(game);
        return name => directory.Holding(name, modelPath) is { } holding
            ? [.. holding.Take(HoldersTried).Select(dictionary => GameFileDictionary(game, dictionary))] : null;
    }

    /// <summary>
    /// Where the game's <c>time.xml</c> is, in the order the game would take it: a mod's update, the game's update, then
    /// the one in common.rpf, which both editions ship.
    /// </summary>
    internal static readonly string[] TimeXmlPaths =
        ["mods/update/update.rpf/common/data/levels/gta5/time.xml", "update/update.rpf/common/data/levels/gta5/time.xml", "common.rpf/data/levels/gta5/time.xml"];

    // Each game's sky, read once, until its archives change.
    private static readonly ConcurrentDictionary<string, Task<HikariHopper.Rendering.SkyPath>> Skies = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The sun's and moon's paths across the game's sky, from its <c>time.xml</c>, read off the UI thread once per game;
    /// the game's own paths where no file is found or it can't be read.
    /// </summary>
    internal static Task<HikariHopper.Rendering.SkyPath> SkyOf(LoadedGame game)
    {
        string Stamp(string archive)
        {
            string path = Path.Combine(game.Root, archive);
            return File.Exists(path) ? File.GetLastWriteTimeUtc(path).Ticks.ToString(CultureInfo.InvariantCulture) : "-";
        }
        string key = $"{game.Root}|{game.Target}|{Stamp("mods/update/update.rpf")}|{Stamp("update/update.rpf")}|{Stamp("common.rpf")}";
        return Skies.GetOrAdd(key, _ => Task.Run(() => ReadSky(game)));
    }

    private static HikariHopper.Rendering.SkyPath ReadSky(LoadedGame game)
    {
        foreach (string path in TimeXmlPaths)
        {
            try
            {
                if (HikariHopper.Rendering.SkyPath.Read(GameFiles.Read(game, path)) is { } sky)
                    return sky;
            }
            catch (Exception error) when (OperationErrors.IsExpected(error))
            {
            }
        }
        return HikariHopper.Rendering.SkyPath.Game;
    }
}

/// <summary>What GTA V gives the 3D viewer for one of its models, with a vehicle's paints.</summary>
internal sealed record GtaModelGameInputs : ModelGameInputs
{
    /// <summary>The game's car colours and a vehicle's combinations of them.</summary>
    public Task<HikariHopper.Games.Gta5.Rendering.CarPaints?>? Paints { get; init; }
}
