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
internal sealed class SceneSkeleton
{
    private readonly int[][] children;

    /// <param name="name">What it's the skeleton of.</param>
    public SceneSkeleton(string name, IReadOnlyList<SceneBone> bones)
    {
        (Name, Bones) = (name, bones);
        var under = new List<int>[bones.Count];
        var roots = new List<int>();
        for (int i = 0; i < bones.Count; i++)
        {
            // One whose parent isn't there, or that hangs from itself in the end, is a root: a file can say anything.
            if (Hangs(bones, i))
                (under[bones[i].Parent] ??= []).Add(i);
            else
                roots.Add(i);
        }
        children = [.. under.Select(each => each?.ToArray() ?? [])];
        Roots = roots;
    }

    public string Name { get; }

    public IReadOnlyList<SceneBone> Bones { get; }

    /// <summary>The bones that hang from none.</summary>
    public IReadOnlyList<int> Roots { get; }

    /// <summary>The bones that hang from one.</summary>
    public IReadOnlyList<int> Under(int bone) => children[bone];

    /// <summary>The bone one hangs from; -1 for a root.</summary>
    public int Above(int bone) => Hangs(Bones, bone) ? Bones[bone].Parent : -1;

    /// <summary>Every bone below one, however far.</summary>
    public IEnumerable<int> Below(int bone) => children[bone].SelectMany(each => Below(each).Prepend(each));

    /// <summary>
    /// Whether another has the same bones hanging the same way, as each piece of a character's clothes has. A bone is known
    /// by its tag: a character's heads name those of the face after themselves.
    /// </summary>
    public bool Same(SceneSkeleton other) => Bones.Count == other.Bones.Count
        && Bones.Zip(other.Bones).All(pair => pair.First.Parent == pair.Second.Parent && pair.First.Tag == pair.Second.Tag && (pair.First.Tag != 0 || pair.First.Name == pair.Second.Name));

    /// <summary>What holds a bone and all below it, at least a hand across.</summary>
    public Aabb3 BoxOf(int bone)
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

    private static bool Hangs(IReadOnlyList<SceneBone> bones, int bone)
    {
        int parent = bones[bone].Parent;
        for (int steps = 0, at = parent; at >= 0 && at < bones.Count; at = bones[at].Parent)
            if (at == bone || ++steps > bones.Count)
                return false;
        return parent >= 0 && parent < bones.Count;
    }
}
