using System.Numerics;
using HikariHopper.Core;
using HikariHopper.Rendering;
using HikariHopper.Rendering.Animation;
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
    /// Reads an asset from the catalog's archives: a drawable (extension 2), a fragment's intact drawables (3) or a
    /// drawable dictionary's member, or all of it (4), the dictionary kept for its other members, and what the game animates it
    /// with when it <paramref name="moves"/> by itself. On any thread.
    /// </summary>
    /// <exception cref="FileNotFoundException">The catalog has no such asset.</exception>
    /// <exception cref="NotSupportedException">An asset of another kind.</exception>
    public static WorldAsset Load(WorldAssetKey key, Rdr2WorldReads reads, WorldMovingObject? moves = null)
    {
        TextureAssetLocation location = reads.Catalog.Find(key.Hash, key.Extension).LastOrDefault()
            ?? throw new FileNotFoundException($"Asset {key} not found.");
        string name = $"{key.Hash:X8}";
        IReadOnlyList<Rdr2Scene.Placed> models = key.Extension switch
        {
            2 => [new Rdr2Scene.Placed(name, reads.Read(location, entry => RedFury.Ydr.Ydr.FromEntry(entry)).Drawable, Matrix4x4.Identity)],
            3 => [.. Rdr2Scene.Fragment(reads.Read(location, entry => RedFury.Yft.Yft.FromEntry(entry)), name).Where(placed => placed.Variant != ModelVariant.Damaged)],
            4 => [.. reads.Drawables(location).Drawables.Where(member => key.Member == 0 || member.NameHash == key.Member)
                .Select(member => new Rdr2Scene.Placed(member.Label, member.Drawable, Matrix4x4.Identity))],
            _ => throw new NotSupportedException($"Unsupported world asset {key}."),
        };
        TextureBindingPlan binding = reads.Bind(key.Member == 0 ? key.Hash : key.Member, key.Extension, location.RootPath, [key.TextureDictionary]);
        DictionaryTexture? Find(RedFury.Drawables.TextureReference reference) =>
            binding.Resolve(reference.NameHash) is { } found ? Rdr2Textures.Of(found) : null;
        SceneAnimation? animation = moves is { } own ? AnimationOf(own, reads) : null;
        DrawableScene scene = Rdr2Scene.BuildWorld(models, Find, moves: animation?.Bones is not null);
        // Each level's switch distance, the furthest of its drawables' (unlimited where none says).
        float[] distances = [0, 0, 0, 0];
        foreach (Rdr2Scene.Placed model in models)
            for (int lod = 0; lod < WorldAsset.Lods; lod++)
                if (model.Drawable.Lods.TryGetValue((CommonFury.Assets.DrawableLod)lod, out var level) && level.Count != 0
                    && lod < model.Drawable.LodDistances.Count && model.Drawable.LodDistances[lod] is > 0 and var distance)
                    distances[lod] = Math.Max(distances[lod], distance);
        return new WorldAsset(key, scene, distances, LightBones(models), animation: animation);
    }

    // How the game animates an object by itself; none for one whose clips can't be read.
    private static SceneAnimation? AnimationOf(WorldMovingObject own, Rdr2WorldReads reads)
    {
        try
        {
            return reads.Catalog.Find(own.Clips, ClipExtension).LastOrDefault() is { } location
                && Rdr2Animation.Read(reads.Read(location, RedFury.Ycd.Ycd.FromEntry), own.Name) is { } animation ? own.Of(animation) : null;
        }
        catch (Exception error) when (OperationErrors.IsExpected(error))
        {
            Serilog.Log.Warning(error, "Couldn't read the animation of {Object:X8}", own.Name);
            return null;
        }
    }

    // A clip dictionary's (.ycd), in RPF8.
    private const byte ClipExtension = 67;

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
