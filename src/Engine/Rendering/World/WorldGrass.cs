using System.Numerics;

namespace HikariHopper.Rendering.World;

/// <summary>Grass batch index; instances stay in the owning YMAP until requested.</summary>
internal sealed record WorldGrassBatch(int BatchIndex, int InstanceCount, Vector3 ModelCenter, float ModelRadius);
/// <summary>Static per-instance grass shader attributes; fade distances are in world units.</summary>
internal readonly record struct WorldGrassAttributes(Vector3 Color, float AmbientOcclusion, float FadeStart, float FadeEnd)
{
    // How much of a batch's fade each plant takes to shrink away, and how unevenly the plants share it: most go early.
    private const float FadeRange = .25f, FadePower = 3;

    /// <summary>
    /// Where a plant begins to shrink and where it's gone, in a batch that thins out from one distance to another, from its
    /// place and its number: the games' own scatter, so neighbours go one by one.
    /// </summary>
    internal static (float Start, float End) Fade(float x, float y, int number, float start, float end)
    {
        float share = MathF.Pow((MathF.Cos(MathF.Sin(x) + MathF.Sin(y) + number) + 1) / 2, FadePower) * (1 - FadeRange);
        return (start + share * (end - start), start + (share + FadeRange) * (end - start));
    }
}

/// <summary>Grass batches admitted for drawing and their expanded instances. The streamer holds its gate while using these.</summary>
internal sealed class WorldGrass
{
    private WorldLodNode[] wanted = [];
    private readonly HashSet<WorldLodNode> admitted = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<WorldLodNode, WorldLodNode> ready = new(ReferenceEqualityComparer.Instance);

    public WorldLodNode? Next(IReadOnlySet<WorldEntityId> failed)
    {
        foreach (var node in wanted)
            if (!ready.ContainsKey(node) && !failed.Contains(node.Id))
                return node;
        return null;
    }

    // The selection can change while the worker expands a batch. Even the same ID may now have a new descriptor.
    public bool Complete(WorldLodNode source, WorldLodNode expanded)
    {
        if (!admitted.Contains(source)) return false;
        ready[source] = expanded;
        return true;
    }

    /// <summary>Keep regular placements in order, followed by the ready grass batches in admission order.</summary>
    public IReadOnlyList<WorldLodNode> Update(IReadOnlyList<WorldLodNode> nodes, Vector3 eye, int maximumInstances, out int instances)
    {
        int regular = 0;
        for (int i = 0; i < nodes.Count; i++)
            if (nodes[i].Grass is null) regular++;

        instances = 0;
        admitted.Clear();
        if (regular == nodes.Count)
        {
            wanted = [];
            ready.Clear();
            return nodes;
        }

        wanted = Limit(nodes, eye, maximumInstances);
        foreach (var node in wanted) admitted.Add(node);
        foreach (var source in ready.Keys)
            if (!admitted.Contains(source)) ready.Remove(source);

        var coverage = new WorldLodNode[regular + ready.Count];
        int at = 0;
        for (int i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            if (node.Grass is null) coverage[at++] = node;
        }
        foreach (var source in wanted)
            if (ready.TryGetValue(source, out var batch))
            {
                coverage[at++] = batch;
                instances = checked(instances + batch.Instances.Count);
            }
        return coverage;
    }

    /// <summary>Admits whole batches by priority class, then nearest first, up to maximumInstances; camera orientation is ignored.</summary>
    public static WorldLodNode[] Limit(IEnumerable<WorldLodNode> nodes, Vector3 eye, int maximumInstances)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maximumInstances);
        var result = new List<WorldLodNode>(); int remaining = maximumInstances;
        foreach (var node in nodes.Where(n => n.Grass is not null).OrderBy(n => n.StreamLowPriority).ThenBy(n => Math.Max(0, Vector3.Distance(eye, n.Center) - n.Radius))
            .ThenBy(n => n.Id.Map).ThenBy(n => n.Id.Index))
        {
            int count = node.Grass!.InstanceCount;
            if (count <= 0 || count > remaining) continue;
            remaining -= count; result.Add(node);
        }
        return result.ToArray();
    }
}
