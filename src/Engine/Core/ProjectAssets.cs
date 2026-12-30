using HikariHopper.Rendering.World;

namespace HikariHopper.Core;

/// <summary>
/// What a mod's files are to the world its folder is open beside (<see cref="WorldIndex.ReadProject"/>): objects of its
/// own, and models and textures in the place of the game's of the same name. It doesn't change: a folder that has is read again.
/// </summary>
/// <param name="objects">The objects its files define whose models it or the game has, by name.</param>
/// <param name="problems">What's wrong with the files that couldn't be read, by their paths.</param>
internal abstract class ProjectAssets(IReadOnlyList<WorldObject> objects, IReadOnlyDictionary<string, string> problems)
{
    private readonly Dictionary<uint, WorldObject> byHash = objects.ToDictionary(item => item.Hash);

    public IReadOnlyList<WorldObject> Objects => objects;

    public IReadOnlyDictionary<string, string> Problems => problems;

    /// <summary>Its object of a hash; null for one it doesn't define.</summary>
    public WorldObject? Find(uint hash) => byHash.GetValueOrDefault(hash);

    /// <summary>Whether an asset, or a texture it may be drawn with, is one of its files.</summary>
    public abstract bool Has(WorldAssetKey key);
}
