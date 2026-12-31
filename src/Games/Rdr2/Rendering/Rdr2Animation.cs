using System.Numerics;
using HikariHopper.Rendering.Animation;
using RedFury.Animations;
using Jenkins = RedFury.Hashing.Jenkins;
using RedModel = RedFury.Drawables.DrawableModel;
using RedGeometry = RedFury.Drawables.DrawableGeometry;
using RedSemantic = RedFury.Drawables.VertexSemantic;

namespace HikariHopper.Games.Rdr2.Rendering;

/// <summary>How the game animates an object, from the clip dictionary (.ycd) its archetype names, and what of it follows its bones.</summary>
internal static class Rdr2Animation
{
    /// <summary>The clip with the object's name, which moves its bones, or scrolls its texture; null when the dictionary has none.</summary>
    /// <param name="name">The object's name's hash.</param>
    public static SceneAnimation? Read(RedFury.Ycd.Ycd dictionary, uint name)
    {
        if (dictionary.Clips.FirstOrDefault(clip => Jenkins.Hash(clip.ShortName) == name) is not { Animation: not null } clip)
            return null;
        SceneClip? bones = Rdr2Clip.Of(clip);
        TextureClip? textures = Rdr2TextureClip.Of(clip);
        return bones is null && textures is null ? null : new SceneAnimation(bones, textures is null ? [] : [textures]);
    }

    /// <summary>What a dictionary opened by itself animates, of the models beside it: the game keeps its objects' own there.</summary>
    /// <exception cref="InvalidDataException">The dictionary can't be read.</exception>
    public static AnimationContents Contents(byte[] data, IReadOnlyList<string> beside)
    {
        RedFury.Ycd.Ycd clips = RedFury.Ycd.Ycd.Read(data);
        return new AnimationContents(AnimationContents.Match(beside, [], Files.Rdr2ModelInputs.AssetOf, name => Read(clips, name), _ => throw new NotSupportedException()),
            [.. clips.Clips.Select(clip => (clip.ShortName, clip.Duration)).OrderBy(clip => clip.ShortName, StringComparer.OrdinalIgnoreCase)]);
    }

    /// <summary>
    /// What follows the bones of the first drawable placed: its models', bound whole to a bone or skinned to several, whose
    /// blend indices are the skeleton's bones. Not what's drawn only damaged.
    /// </summary>
    /// <param name="placed">The geometries built, with where each one's vertices begin.</param>
    public static SceneRig? Rig(IReadOnlyList<Rdr2Scene.Placed> models, IReadOnlyList<(RedGeometry Geometry, RedModel Source, int Model, int FirstVertex)> placed)
    {
        if (models.Count == 0 || models[0].Drawable.Skeleton is not { HasBindPose: true, Bones.Count: > 0 } skeleton)
            return null;
        Matrix4x4[] rest = skeleton.BindPoseMatrices();
        Matrix4x4? Back(int bone) => Matrix4x4.Invert(rest[bone], out Matrix4x4 back) ? back : null;
        var rig = new SceneRigBuilder(models[0].Name, [.. skeleton.Bones.Select((bone, i) => new RigBone(skeleton.ParentIndices[i], bone.Tag, bone.Translation, bone.Rotation, bone.Scale))], Back, Back);
        foreach (var (geometry, source, model, first) in placed)
        {
            // The bones are from the drawable's own middle: one placed elsewhere (a fragment's other drawables) has its own.
            if (models[model] is not { Transform.IsIdentity: true } own || own.Variant == HikariHopper.Rendering.ModelVariant.Damaged || !ReferenceEquals(own.Drawable.Skeleton, skeleton))
                continue;
            if (source.Binding.RigidBoneIndex is int bone)
                rig.Bound(bone, first, geometry.Vertices.VertexCount);
            else if (geometry.Vertices.Decode(RedSemantic.BlendIndices0) is { } indices && geometry.Vertices.Decode(RedSemantic.BlendWeights0) is { } weights)
                rig.Skinned(first, geometry.Vertices.VertexCount, i => ((int)MathF.Round(indices[i].X), (int)MathF.Round(indices[i].Y), (int)MathF.Round(indices[i].Z), (int)MathF.Round(indices[i].W), weights[i]));
        }
        return rig.Build();
    }
}

/// <summary>An object's clip of its bones: their positions, rotations and scales over time.</summary>
internal sealed class Rdr2Clip : SceneClip
{
    private readonly AnimationClip clip;

    // Each bone's tracks by its tag: its position's, its rotation's and its scale's; below nought for none.
    private readonly Dictionary<int, (int Position, int Rotation, int Scale)> tracks;

    private Rdr2Clip(AnimationClip clip, Dictionary<int, (int, int, int)> tracks) : base(clip.Duration) => (this.clip, this.tracks) = (clip, tracks);

    /// <summary>None for a clip that moves no bones.</summary>
    public static Rdr2Clip? Of(AnimationClip clip)
    {
        var tracks = new Dictionary<int, (int Position, int Rotation, int Scale)>();
        foreach (var (at, track) in clip.Animation!.Tracks.Index())
        {
            (int Position, int Rotation, int Scale) own = tracks.GetValueOrDefault(track.BoneId, (-1, -1, -1));
            tracks[track.BoneId] = (track.Track, track.Format) switch
            {
                (AnimationTrackId.BoneTranslation, AnimationTrackFormat.Vector3) => own with { Position = at },
                (AnimationTrackId.BoneRotation, AnimationTrackFormat.Quaternion) => own with { Rotation = at },
                (AnimationTrackId.BoneScale, AnimationTrackFormat.Vector3) => own with { Scale = at },
                _ => own,
            };
        }
        foreach (int still in tracks.Where(track => track.Value == (-1, -1, -1)).Select(track => track.Key).ToArray())
            tracks.Remove(still);
        return tracks.Count == 0 ? null : new Rdr2Clip(clip, tracks);
    }

    public override bool Moves(int tag) => tracks.ContainsKey(tag);

    public override void Sample(float seconds, RigPose pose)
    {
        for (int i = 0; i < pose.Bones.Length; i++)
        {
            ref RigBone bone = ref pose.Bones[i];
            if (!tracks.TryGetValue(bone.Tag, out var own))
                continue;
            if (own.Position >= 0)
                bone = bone with { Position = clip.Sample(own.Position, seconds).AsVector3() };
            if (own.Rotation >= 0)
                bone = bone with { Rotation = clip.Sample(own.Rotation, seconds).AsQuaternion() };
            if (own.Scale >= 0)
                bone = bone with { Scale = clip.Sample(own.Scale, seconds).AsVector3() };
        }
    }
}

/// <summary>A clip that scrolls an object's texture down it: a waterfall's, one number over time that's added to V.</summary>
internal sealed class Rdr2TextureClip : TextureClip
{
    private const float FramesPerSecond = 30;

    private readonly AnimationClip clip;
    private readonly int track;

    // Every object the game scrolls has a single material.
    private Rdr2TextureClip(AnimationClip clip, int track) : base(0, clip.Duration) => (this.clip, this.track) = (clip, track);

    /// <summary>None for a clip that moves no textures.</summary>
    public static Rdr2TextureClip? Of(AnimationClip clip) =>
        clip.Animation!.Tracks.FindIndex(track => track is { BoneId: 0, Track: AnimationTrackId.ShaderSlideV, Format: AnimationTrackFormat.Float }) is >= 0 and var at
            ? new Rdr2TextureClip(clip, at) : null;

    // By whole frames, as GTA V's.
    public override TextureShift Sample(float seconds) =>
        TextureShift.None with { V = new Vector3(0, 1, clip.Sample(track, MathF.Floor(seconds * FramesPerSecond) / FramesPerSecond).X) };
}
