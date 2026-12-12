using System.Numerics;
using CommonFury;

namespace HikariHopper.Rendering.World;

/// <summary>Grass batch index; instances stay in the owning YMAP until requested.</summary>
internal sealed record WorldGrassBatch(int BatchIndex, int InstanceCount, Vector3 ModelCenter, float ModelRadius);
/// <summary>Static per-instance grass shader attributes; fade distances are in world units.</summary>
internal readonly record struct WorldGrassAttributes(Vector3 Color, float AmbientOcclusion, float FadeStart, float FadeEnd);

/// <summary>Grass batches' admission for drawing.</summary>
internal static class WorldGrass
{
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
