using System.Numerics;

namespace HikariHopper.Rendering.Animation;

/// <summary>A bone as its model rests, from its parent; a clip moves it by its tag.</summary>
internal readonly record struct RigBone(int Parent, int Tag, Vector3 Position, Quaternion Rotation, Vector3 Scale);

/// <summary>A bone vertices follow, and what takes them from where they rest to where the bone has them.</summary>
internal readonly record struct RigSlot(int Bone, Matrix4x4 Inverse);

/// <summary>
/// A run of a scene's vertices that follow bones: all of them one slot, or each its own <see cref="RigInfluence"/>, from
/// <paramref name="Influences"/> on, when <paramref name="Slot"/> is -1.
/// </summary>
internal readonly record struct RigRun(int FirstVertex, int Count, int Slot, int Influences = 0);

/// <summary>The slots a vertex follows and how much it does each, which come to one.</summary>
internal readonly record struct RigInfluence(int A, int B, int C, int D, Vector4 Weights);

/// <summary>
/// Which of a scene's vertices follow which of its model's bones, whichever game it's from, for a <see cref="SceneClip"/>
/// to move them (<see cref="ModelMotion"/>). It doesn't change.
/// </summary>
/// <param name="name">The skeleton's, as the scene's overlays have it.</param>
internal sealed class SceneRig(string name, RigBone[] bones, RigSlot[] slots, RigRun[] runs, RigInfluence[] influences)
{
    public string Name { get; } = name;

    public RigBone[] Bones { get; } = bones;

    public RigSlot[] Slots { get; } = slots;

    public RigRun[] Runs { get; } = runs;

    public RigInfluence[] Influences { get; } = influences;
}

/// <summary>Where a rig's bones are from their parents at a moment, for a clip to fill in: as they rest until it does.</summary>
internal sealed class RigPose(RigBone[] bones)
{
    private readonly Matrix4x4[] placed = new Matrix4x4[bones.Length];
    private readonly bool[] done = new bool[bones.Length];

    public RigBone[] Bones { get; } = [.. bones];

    /// <summary>Where each bone is in the model.</summary>
    public ReadOnlySpan<Matrix4x4> Placed => placed;

    /// <summary>Puts every bone back where it rests.</summary>
    public void Rest() => bones.CopyTo(Bones, 0);

    /// <summary>Works out <see cref="Placed"/>. A file can have a bone before its parent, or hung from itself.</summary>
    public void Place()
    {
        Array.Clear(done);
        for (int i = 0; i < Bones.Length; i++)
            Place(i, 0);
    }

    private void Place(int index, int deep)
    {
        if (done[index])
            return;
        RigBone bone = Bones[index];
        Matrix4x4 own = Matrix4x4.CreateScale(bone.Scale) * Matrix4x4.CreateFromQuaternion(bone.Rotation) * Matrix4x4.CreateTranslation(bone.Position);
        if ((uint)bone.Parent < (uint)Bones.Length && bone.Parent != index && deep < Bones.Length)
        {
            Place(bone.Parent, deep + 1);
            own *= placed[bone.Parent];
        }
        placed[index] = own;
        done[index] = true;
    }
}

/// <summary>A clip that moves a model's bones, as its game's library reads it.</summary>
internal abstract class SceneClip(float duration)
{
    /// <summary>In seconds.</summary>
    public float Duration { get; } = duration;

    /// <summary>Whether it moves the bone tagged <paramref name="tag"/>.</summary>
    public abstract bool Moves(int tag);

    /// <summary>Puts the bones it moves where it has them at <paramref name="seconds"/>, from 0 to its duration.</summary>
    public abstract void Sample(float seconds, RigPose pose);
}

/// <summary>A clip that moves a material's textures over the model, or shows them one after another.</summary>
/// <param name="material">Which of the scene's materials.</param>
internal abstract class TextureClip(int material, float duration)
{
    public int Material { get; } = material;

    /// <summary>In seconds.</summary>
    public float Duration { get; } = duration;

    /// <summary>What each vertex's texture coordinates (u, v, 1) are taken by at <paramref name="seconds"/>, from 0 to its duration.</summary>
    public abstract TextureShift Sample(float seconds);
}

/// <summary>Where texture coordinates (u, v, 1) go: each of the two, their product with its row.</summary>
internal readonly record struct TextureShift(Vector3 U, Vector3 V)
{
    /// <summary>Leaves them as they are.</summary>
    public static readonly TextureShift None = new(Vector3.UnitX, Vector3.UnitY);

    public Vector2 Of(Vector2 uv) => new(U.X * uv.X + U.Y * uv.Y + U.Z, V.X * uv.X + V.Y * uv.Y + V.Z);
}

/// <summary>The paces a clip of bones is played at, and how far into it it begins, as a share of it: each placement's its own.</summary>
internal readonly record struct ClipVariation(float MinRate, float MaxRate, float MinStart, float MaxStart)
{
    /// <summary>One's, by a number of its own from nought to one: its pace, and the seconds into a clip as long as <paramref name="duration"/> it begins at.</summary>
    public (float Rate, float Start) At(float own, float duration) => (float.Lerp(MinRate, MaxRate, own), float.Lerp(MinStart, MaxStart, own) * duration);
}

/// <summary>How a game animates one of its models: what moves its bones, if anything does, and its materials' textures.</summary>
internal sealed record SceneAnimation(SceneClip? Bones, IReadOnlyList<TextureClip> Textures)
{
    /// <summary>How its placements in a world differ in it; null where they all move at once.</summary>
    public ClipVariation? Varies { get; init; }

    /// <summary>What of it moves something of a scene's; null when nothing does.</summary>
    public SceneAnimation? For(DrawableScene scene)
    {
        SceneClip? bones = Bones is { Duration: > 0 } && scene.Rig?.Value is { Runs.Length: > 0 } rig && rig.Bones.Any(bone => Bones.Moves(bone.Tag)) ? Bones : null;
        TextureClip[] textures = [.. Textures.Where(clip => clip.Duration > 0 && scene.Parts.Any(part => part.Material == clip.Material))];
        return bones is null && textures.Length == 0 ? null : this with { Bones = bones, Textures = textures };
    }

    /// <summary>How long it is, in seconds: its bones' clip, or else the longest of its textures'.</summary>
    public float Duration => Bones?.Duration ?? Textures.Select(clip => clip.Duration).DefaultIfEmpty().Max();
}
