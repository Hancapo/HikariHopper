using CommonFury;

namespace HikariHopper.Rendering.World;

/// <summary>Snapshot of indexed parent relationships, without spatial transform inheritance.</summary>
internal sealed class IndexedParentGraph
{
    public IReadOnlyList<int> Parents { get; }
    /// <summary>Nodes explicitly using the -1 root sentinel.</summary>
    public IReadOnlyList<int> Roots { get; }
    /// <summary>Nodes with a parent below -1 or beyond the local node table.</summary>
    public IReadOnlyList<int> ExternalParents { get; }
    public IReadOnlyList<IReadOnlyList<int>> Children { get; }
    /// <summary>Stable topological order; empty if any cycle exists.</summary>
    public IReadOnlyList<int> TopologicalOrder { get; }
    public bool HasCycles { get; }
    private IndexedParentGraph(int[] parents)
    {
        Parents = Array.AsReadOnly(parents);
        var children = new List<int>[parents.Length]; var roots = new List<int>(); var external = new List<int>();
        var degree = new int[parents.Length];
        for (int i = 0; i < children.Length; i++) children[i] = [];
        for (int i = 0; i < parents.Length; i++)
        {
            int parent = parents[i];
            if (parent == -1) roots.Add(i);
            else if (parent < -1 || parent >= parents.Length) external.Add(i);
            else { children[parent].Add(i); degree[i] = 1; }
        }
        var queue = new Queue<int>(); var order = new List<int>(parents.Length);
        for (int i = 0; i < degree.Length; i++) if (degree[i] == 0) queue.Enqueue(i);
        while (queue.TryDequeue(out int node))
        {
            order.Add(node);
            foreach (int child in children[node]) if (--degree[child] == 0) queue.Enqueue(child);
        }
        HasCycles = order.Count != parents.Length;
        TopologicalOrder = Array.AsReadOnly(HasCycles ? [] : order.ToArray());
        Roots = roots.AsReadOnly(); ExternalParents = external.AsReadOnly();
        Children = Array.AsReadOnly(children.Select(c => (IReadOnlyList<int>)c.AsReadOnly()).ToArray());
    }
    /// <summary>Copies the parent table; derivation does not recurse.</summary>
    public static IndexedParentGraph Build(IEnumerable<int> parents)
    { ArgumentNullException.ThrowIfNull(parents); return new(parents.ToArray()); }
}
