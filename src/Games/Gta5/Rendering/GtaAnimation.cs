using System.Numerics;
using CommonFury.Hashing;
using FiveFury;
using FiveFury.Animations;
using FiveFury.Ycd;
using HikariHopper.Core;
using HikariHopper.Games.Gta5.Files;
using HikariHopper.Rendering.Animation;

namespace HikariHopper.Games.Gta5.Rendering;

/// <summary>How the game animates an object, from the clip dictionary (.ycd) its archetype names.</summary>
internal static class GtaAnimation
{
    // Further from the object's name than any material is.
    private const uint Materials = 256;

    /// <summary>
    /// The clip with the object's name, which moves its bones, and those of its materials' textures, whose names' hashes
    /// follow its own, one a material in their order; null when the dictionary has neither.
    /// </summary>
    /// <param name="name">The object's name's hash.</param>
    /// <exception cref="InvalidDataException">The dictionary can't be read.</exception>
    public static SceneAnimation? Read(ReadOnlySpan<byte> dictionary, GameTarget target, uint name) => Of(Ycd.Read(dictionary, target), name);

    /// <summary>What a dictionary opened by itself animates, of the models beside it and the game's own.</summary>
    /// <exception cref="InvalidDataException">The dictionary can't be read.</exception>
    public static async Task<AnimationContents> Contents(LoadedGame? game, byte[] data, IReadOnlyList<string> beside)
    {
        Ycd clips = await Task.Run(() => game is null ? Ycd.Read(data) : Ycd.Read(data, game.Target)).ConfigureAwait(false);
        IReadOnlyList<KeyValuePair<uint, string>> models = game is null ? [] : WithHeist(await GameTextures.ForGame(game).AnimatedModels().ConfigureAwait(false));
        return await Task.Run(() => new AnimationContents(
            AnimationContents.Match(beside, models, name => new Hash32(name).Value, name => Of(clips, name), path => GameFiles.Read(game!, path)),
            [.. clips.Clips.Select(entry => entry.Clip).OfType<AnimationClip>().Select(clip => (Path.GetFileNameWithoutExtension(clip.Name ?? ""), clip.Duration))
                .OrderBy(clip => clip.Item1, StringComparer.OrdinalIgnoreCase)])).ConfigureAwait(false);
    }

    /// <summary>
    /// The game's models, those of its map by their names in the Heists update's version of it too: that one has clips of
    /// its own (hei_po1_01_tug), some for models it has only as they were (po1_01_tug).
    /// </summary>
    internal static IReadOnlyList<KeyValuePair<uint, string>> WithHeist(IReadOnlyList<KeyValuePair<uint, string>> models)
    {
        var all = new Dictionary<uint, string>(models);
        foreach (var (_, path) in models)
            all.TryAdd(new Hash32("hei_" + Path.GetFileNameWithoutExtension(path)).Value, path);
        return [.. all];
    }

    private static SceneAnimation? Of(Ycd clips, uint name)
    {
        AnimationClip? clip = clips.FindClip(new Hash32(name));
        SceneClip? bones = clip is null ? null : GtaClip.Of(clip);
        TextureClip[] textures = [.. clips.Clips.Select(entry => (Material: unchecked(entry.Name.Value - name - 1), entry.Clip))
            .Where(entry => entry.Material < Materials && entry.Clip is not null)
            .Select(entry => GtaTextureClip.Of(entry.Clip!, (int)entry.Material)).OfType<TextureClip>()];
        return bones is null && textures.Length == 0 ? null : new SceneAnimation(bones, textures) { Varies = clip is null ? null : Variation(clip) };
    }

    // Whether the game has each placement at a pace of its own, or begin at one: the clip's properties say from what to what.
    private static ClipVariation? Variation(AnimationClip clip)
    {
        AnimationProperty? rate = Property("RandomiseRate"), start = Property("RandomiseStartPhase");
        return rate is null && start is null ? null : new ClipVariation(Value(rate, "MinRate", 1), Value(rate, "MaxRate", 1), Value(start, "MinPhase", 0), Value(start, "MaxPhase", 0));

        AnimationProperty? Property(string name) => clip.PropertySet?.Properties.FirstOrDefault(property => property.Name == new Hash32(name));
        static float Value(AnimationProperty? property, string name, float unsaid) =>
            property?.Attributes.OfType<FloatAnimationAttribute>().FirstOrDefault(attribute => attribute.Name == new Hash32(name))?.Value ?? unsaid;
    }

    /// <summary>What a clip's animations drive.</summary>
    internal static IEnumerable<AnimationTrackInfo> Tracks(AnimationClip clip) => (clip switch
    {
        SingleAnimationClip single => [single.Animation],
        AnimationListClip list => list.Animations.Select(entry => entry.Animation),
        _ => Enumerable.Empty<Animation?>(),
    }).OfType<Animation>().SelectMany(animation => animation.Tracks);
}

/// <summary>An object's clip of its bones: their positions, rotations and scales over time.</summary>
internal sealed class GtaClip : SceneClip
{
    private readonly AnimationClipSampler sampler;
    private readonly HashSet<int> tags;

    private GtaClip(AnimationClipSampler sampler, HashSet<int> tags) : base(sampler.Duration) => (this.sampler, this.tags) = (sampler, tags);

    /// <summary>None for a clip that moves no bones.</summary>
    public static GtaClip? Of(AnimationClip clip)
    {
        HashSet<int> tags = [.. GtaAnimation.Tracks(clip)
            .Where(track => track.Track is AnimationTrackId.BoneTranslation or AnimationTrackId.BoneRotation or AnimationTrackId.BoneScale)
            .Select(track => (int)track.BoneId)];
        return tags.Count == 0 ? null : new GtaClip(clip.Compile(), tags);
    }

    public override bool Moves(int tag) => tags.Contains(tag);

    public override void Sample(float seconds, RigPose pose)
    {
        AnimationPose now = sampler.SampleAtTime(seconds, loop: AnimationLoopMode.Clamp);
        for (int i = 0; i < pose.Bones.Length; i++)
        {
            ref RigBone bone = ref pose.Bones[i];
            if (!tags.Contains(bone.Tag))
                continue;
            AnimationTransform at = now.Bone((ushort)bone.Tag);
            bone = bone with { Position = at.Translation ?? bone.Position, Rotation = at.Rotation ?? bone.Rotation, Scale = at.Scale ?? bone.Scale };
        }
    }
}

/// <summary>A clip of a material's textures: the two rows its shader takes their coordinates by, over time.</summary>
internal sealed class GtaTextureClip : TextureClip
{
    private readonly AnimationClipSampler sampler;

    private GtaTextureClip(int material, AnimationClipSampler sampler) : base(material, sampler.Duration) => this.sampler = sampler;

    /// <summary>None for a clip that moves no textures.</summary>
    public static GtaTextureClip? Of(AnimationClip clip, int material) =>
        GtaAnimation.Tracks(clip).Any(track => track.Track is AnimationTrackId.ShaderSlideU or AnimationTrackId.ShaderSlideV)
            ? new GtaTextureClip(material, clip.Compile()) : null;

    // By whole frames, as the game: many show the pictures of a sheet one after another, with nothing between two.
    public override TextureShift Sample(float seconds)
    {
        AnimationUvTransform now = sampler.SampleAtTime(seconds, interpolate: false, loop: AnimationLoopMode.Clamp).Uv();
        return new TextureShift(now.SlideU ?? Vector3.UnitX, now.SlideV ?? Vector3.UnitY);
    }
}
