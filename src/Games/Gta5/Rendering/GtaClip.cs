using CommonFury.Hashing;
using FiveFury;
using FiveFury.Animations;
using FiveFury.Ycd;
using HikariHopper.Rendering.Animation;

namespace HikariHopper.Games.Gta5.Rendering;

/// <summary>An object's clip, from a clip dictionary (.ycd): its bones' positions, rotations and scales over time.</summary>
internal sealed class GtaClip : SceneClip
{
    private readonly AnimationClipSampler sampler;
    private readonly HashSet<int> tags;

    private GtaClip(string name, AnimationClipSampler sampler, HashSet<int> tags) : base(name, sampler.Duration) =>
        (this.sampler, this.tags) = (sampler, tags);

    /// <summary>
    /// The clip the game plays on an object, which has the object's name in its archetype's dictionary; none when it isn't
    /// there, or moves no bones.
    /// </summary>
    /// <exception cref="InvalidDataException">The dictionary can't be read.</exception>
    public static GtaClip? Read(ReadOnlySpan<byte> dictionary, GameTarget target, string name)
    {
        if (Ycd.Read(dictionary, target).FindClip(new Hash32(name)) is not { } clip)
            return null;
        IEnumerable<Animation?> animations = clip switch
        {
            SingleAnimationClip single => [single.Animation],
            AnimationListClip list => list.Animations.Select(entry => entry.Animation),
            _ => [],
        };
        HashSet<int> tags = [.. animations.OfType<Animation>().SelectMany(animation => animation.Tracks)
            .Where(track => track.Track is AnimationTrackId.BoneTranslation or AnimationTrackId.BoneRotation or AnimationTrackId.BoneScale)
            .Select(track => (int)track.BoneId)];
        return tags.Count == 0 ? null : new GtaClip(name, clip.Compile(), tags);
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
