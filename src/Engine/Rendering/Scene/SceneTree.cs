using CommonFury.Numerics;

namespace HikariHopper.Rendering;

/// <summary>One of several trees' things: a bone of a skeleton, a shape of a collision.</summary>
internal readonly record struct ScenePick(int Tree, int Item);

/// <summary>Things that hang from one another, as a model's bones and the shapes it collides with do.</summary>
internal abstract class SceneTree
{
    private readonly int[] above;
    private readonly int[][] children;

    /// <param name="name">What it's the tree of.</param>
    /// <param name="parents">What each hangs from, by its place; -1 for one that hangs from none.</param>
    protected SceneTree(string name, IReadOnlyList<int> parents)
    {
        Name = name;
        above = new int[parents.Count];
        var under = new List<int>[parents.Count];
        var roots = new List<int>();
        for (int i = 0; i < parents.Count; i++)
        {
            // One whose parent isn't there, or that hangs from itself in the end, is a root: a file can say anything.
            above[i] = Hangs(parents, i) ? parents[i] : -1;
            if (above[i] >= 0)
                (under[above[i]] ??= []).Add(i);
            else
                roots.Add(i);
        }
        children = [.. under.Select(each => each?.ToArray() ?? [])];
        Roots = roots;
    }

    public string Name { get; }

    public int Count => above.Length;

    /// <summary>Those that hang from none.</summary>
    public IReadOnlyList<int> Roots { get; }

    /// <summary>Those that hang from one.</summary>
    public IReadOnlyList<int> Under(int item) => children[item];

    /// <summary>What one hangs from; -1 for a root.</summary>
    public int Above(int item) => above[item];

    /// <summary>Every one below one, however far.</summary>
    public IEnumerable<int> Below(int item) => children[item].SelectMany(each => Below(each).Prepend(each));

    public abstract string NameOf(int item);

    /// <summary>What holds one, for the camera to turn to it.</summary>
    public abstract Aabb3 BoxOf(int item);

    /// <summary>Whether another is of the same things hanging the same way, as when a model is read again.</summary>
    public abstract bool Same(SceneTree other);

    private static bool Hangs(IReadOnlyList<int> parents, int item)
    {
        int parent = parents[item];
        for (int steps = 0, at = parent; at >= 0 && at < parents.Count; at = parents[at])
            if (at == item || ++steps > parents.Count)
                return false;
        return parent >= 0 && parent < parents.Count;
    }
}
