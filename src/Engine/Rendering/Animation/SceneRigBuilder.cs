using System.Numerics;

namespace HikariHopper.Rendering.Animation;

/// <summary>
/// Puts a scene's rig together: which run of its vertices follows which bones, each bone and what takes its vertices back
/// from where they rest once.
/// </summary>
/// <param name="rest">What takes a bone's vertices, those bound whole to it, from where they rest to its own space; null for a bone it hasn't.</param>
/// <param name="bind">The same of those skinned, which a file can keep an inverse of their own for.</param>
internal sealed class SceneRigBuilder(string name, RigBone[] bones, Func<int, Matrix4x4?> rest, Func<int, Matrix4x4?> bind)
{
    private readonly List<RigSlot> slots = [];
    private readonly Dictionary<int, int> rigid = [], skinned = [];
    private readonly List<RigRun> runs = [];
    private readonly List<RigInfluence> influences = [];

    /// <summary>A run of vertices bound whole to a bone.</summary>
    public void Bound(int bone, int first, int count)
    {
        if (Slot(rigid, bone, rest) is >= 0 and var slot)
            runs.Add(new RigRun(first, count, slot));
    }

    /// <summary>A run of vertices skinned to the bones <paramref name="of"/> says, each by its number in the run, and how much to each.</summary>
    public void Skinned(int first, int count, Func<int, (int A, int B, int C, int D, Vector4 Weights)> of)
    {
        runs.Add(new RigRun(first, count, -1, influences.Count));
        for (int i = 0; i < count; i++)
        {
            var (a, b, c, d, weights) = of(i);
            float sum = weights.X + weights.Y + weights.Z + weights.W;
            influences.Add(new RigInfluence(At(a), At(b), At(c), At(d), sum > 0 ? weights / sum : Vector4.UnitX));
        }

        int At(int bone) => Math.Max(0, Slot(skinned, bone, bind));
    }

    /// <summary>The rig; null when nothing follows a bone.</summary>
    public SceneRig? Build() => runs.Count == 0 || slots.Count == 0 ? null : new SceneRig(name, bones, [.. slots], [.. runs], [.. influences]);

    private int Slot(Dictionary<int, int> of, int bone, Func<int, Matrix4x4?> inverse)
    {
        if (of.TryGetValue(bone, out int known))
            return known;
        int slot = -1;
        if ((uint)bone < (uint)bones.Length && inverse(bone) is { } back)
        {
            slot = slots.Count;
            slots.Add(new RigSlot(bone, back));
        }
        return of[bone] = slot;
    }
}
