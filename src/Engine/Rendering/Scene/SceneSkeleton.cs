using System.Numerics;
using CommonFury.Numerics;

namespace HikariHopper.Rendering;

/// <summary>The axes something can happen along or about.</summary>
[Flags]
internal enum BoneAxes
{
    None = 0,
    X = 1,
    Y = 2,
    Z = 4,
    All = X | Y | Z,
}

/// <summary>One thing a bone can do: about or along which axes, whether it's limited, and between what, if that is known.</summary>
internal readonly record struct BoneFreedom(BoneAxes Axes, bool Limited = false, Vector3? Least = null, Vector3? Most = null);

/// <summary>A bone as its file has it, and where it is in the scene.</summary>
/// <param name="Parent">The bone it hangs from, by its place in the skeleton; -1 for one that hangs from none.</param>
/// <param name="Position">Where it is from its parent; <paramref name="Rotation"/> and <paramref name="Scale"/> are its own too.</param>
/// <param name="At">Where its joint is, in the scene's own coordinates.</param>
/// <param name="Rotates">In degrees.</param>
/// <param name="Slides">In metres.</param>
internal sealed record SceneBone(int Index, int Parent, string Name, int Tag, Vector3 Position, Quaternion Rotation, Vector3 Scale, Vector3 At,
    BoneFreedom Rotates = default, BoneFreedom Slides = default, BoneFreedom Scales = default);

/// <summary>A drawable's bones, and which hang from which.</summary>
internal sealed class SceneSkeleton(string name, IReadOnlyList<SceneBone> bones) : SceneTree(name, [.. bones.Select(bone => bone.Parent)])
{
    public IReadOnlyList<SceneBone> Bones { get; } = bones;

    public override string NameOf(int bone) => Bones[bone].Name;

    /// <summary>
    /// Whether another has the same bones hanging the same way, as each piece of a character's clothes has. A bone is known
    /// by its tag: a character's heads name those of the face after themselves.
    /// </summary>
    public override bool Same(SceneTree other) => other is SceneSkeleton skeleton && Count == other.Count
        && Bones.Zip(skeleton.Bones).All(pair => pair.First.Parent == pair.Second.Parent && pair.First.Tag == pair.Second.Tag && (pair.First.Tag != 0 || pair.First.Name == pair.Second.Name));

    /// <summary>What holds a bone and all below it, at least a hand across.</summary>
    public override Aabb3 BoxOf(int bone)
    {
        Vector3 least = Bones[bone].At, most = least;
        foreach (int each in Below(bone))
        {
            least = Vector3.Min(least, Bones[each].At);
            most = Vector3.Max(most, Bones[each].At);
        }
        var room = new Vector3(Math.Max(.1f, (most - least).Length() * .1f));
        return new Aabb3(least - room, most + room);
    }
}
