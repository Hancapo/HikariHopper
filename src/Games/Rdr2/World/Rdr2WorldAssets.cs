using System.Numerics;
using HikariHopper.Core;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;
using HikariHopper.Textures;
using RedFury.Rpf;
using RedFury.Textures;
using VectorMath = CommonFury.Numerics.VectorMath;
using HikariHopper.Games.Rdr2.Rendering;

using CommonFury;

namespace HikariHopper.Games.Rdr2.World;

/// <summary>Red Dead Redemption 2's world assets, read from its archives and made ready to draw (WorldAsset).</summary>
internal static class Rdr2WorldAssets
{
    /// <summary>
    /// How much of the drawable dictionaries read lately a world keeps for its next assets, by their size unpacked. Each
    /// member is an asset of its own, and its dictionary's others are asked for close after it: Saint Denis asks for 2,345
    /// members of 297 dictionaries.
    /// </summary>
    internal const long DictionaryBudget = 64L * 1024 * 1024;

    /// <summary>
    /// Reads an asset from the catalog's archives: a drawable (extension 2), a fragment's intact drawables (3) or a
    /// drawable dictionary's member, or all of it (4), the dictionary kept in <paramref name="dictionaries"/> for its
    /// other members. Holds no archive open after.
    /// </summary>
    /// <exception cref="FileNotFoundException">The catalog has no such asset.</exception>
    /// <exception cref="NotSupportedException">An asset of another kind.</exception>
    public static WorldAsset Load(WorldAssetKey key, RpfTextureCatalog catalog, Rdr2Crypto crypto, RpfReadSession reads,
        RecentReads<TextureAssetLocation, RedFury.Ydd.Ydd> dictionaries)
    {
        TextureAssetLocation location = catalog.Find(key.Hash, key.Extension).LastOrDefault()
            ?? throw new FileNotFoundException($"Asset {key} not found.");
        string name = $"{key.Hash:X8}";
        IReadOnlyList<Rdr2Scene.Placed> models = key.Extension switch
        {
            2 => [new Rdr2Scene.Placed(name, location.Load(crypto, entry => RedFury.Ydr.Ydr.FromEntry(entry), reads).Drawable, Matrix4x4.Identity)],
            3 => [.. Rdr2Scene.Fragment(location.Load(crypto, entry => RedFury.Yft.Yft.FromEntry(entry), reads), name).Where(placed => placed.Variant != ModelVariant.Damaged)],
            4 => [.. dictionaries.Get(location, () => location.Load(crypto, entry => (RedFury.Ydd.Ydd.FromEntry(entry), (long)entry.Record.LogicalSize), reads))
                .Drawables.Where(member => key.Member == 0 || member.NameHash == key.Member)
                .Select(member => new Rdr2Scene.Placed(member.Label, member.Drawable, Matrix4x4.Identity))],
            _ => throw new NotSupportedException($"Unsupported world asset {key}."),
        };
        TextureBindingPlan binding = catalog.Bind(key.Member == 0 ? key.Hash : key.Member, key.Extension, location.RootPath, [key.TextureDictionary]);
        DictionaryTexture? Find(RedFury.Drawables.TextureReference reference) =>
            binding.Resolve(reference.NameHash) is { } found ? Rdr2Textures.Of(found) : null;
        DrawableScene scene = Rdr2Scene.BuildWorld(models, Find);
        // Each level's switch distance, the furthest of its drawables' (unlimited where none says).
        float[] distances = [0, 0, 0, 0];
        foreach (Rdr2Scene.Placed model in models)
            for (int lod = 0; lod < WorldAsset.Lods; lod++)
                if (model.Drawable.Lods.TryGetValue((CommonFury.Assets.DrawableLod)lod, out var level) && level.Count != 0
                    && lod < model.Drawable.LodDistances.Count && model.Drawable.LodDistances[lod] is > 0 and var distance)
                    distances[lod] = Math.Max(distances[lod], distance);
        return new WorldAsset(key, scene, distances, LightBones(models));
    }

    /// <summary>Each bone's bind matrix, then its model's placement; a tag bound two ways stays unresolved.</summary>
    public static WorldLightBones LightBones(IReadOnlyList<Rdr2Scene.Placed> models)
    {
        bool hasSkeleton = false;
        var transforms = new Dictionary<ushort, Matrix4x4?>();
        foreach (Rdr2Scene.Placed model in models)
        {
            if (model.Drawable.Skeleton is not { } skeleton)
                continue;
            hasSkeleton = true;
            if (!skeleton.HasBindPose || !VectorMath.IsFinite(model.Transform))
                continue;
            Matrix4x4[] pose = skeleton.BindPoseMatrices();
            for (int i = 0; i < skeleton.Bones.Count; i++)
            {
                ushort tag = skeleton.Bones[i].Tag;
                Matrix4x4 matrix = pose[i] * model.Transform;
                if (!VectorMath.IsFinite(matrix))
                    continue;
                if (!transforms.TryGetValue(tag, out Matrix4x4? previous))
                    transforms.Add(tag, matrix);
                else if (previous != matrix)
                    transforms[tag] = null;
            }
        }
        return hasSkeleton ? WorldLightBones.Posed(transforms) : WorldLightBones.Empty;
    }
}
