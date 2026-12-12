using HikariHopper.Rendering.World;

namespace HikariHopper.Tests;

// RedFury's test of the parent graph the world copied from it.
public sealed class IndexedParentGraphTests
{
    [Fact]
    public void IndexedGraphPreservesExternalParentsAndHandlesDeepCyclesWithoutRecursion()
    {
        var graph = IndexedParentGraph.Build([2, -2, -1, 100]);
        Assert.Equal(new[] { 2 }, graph.Roots); Assert.Equal(new[] { 1, 3 }, graph.ExternalParents);
        Assert.Equal(new[] { 0 }, graph.Children[2]); Assert.False(graph.HasCycles);
        Assert.Equal(new[] { 1, 2, 3, 0 }, graph.TopologicalOrder);
        var cyclic = IndexedParentGraph.Build([1, 0, -1]); Assert.True(cyclic.HasCycles); Assert.Empty(cyclic.TopologicalOrder);
        int[] parents = Enumerable.Range(0, 100_000).Select(i => i - 1).ToArray();
        Assert.Equal(parents.Length, IndexedParentGraph.Build(parents).TopologicalOrder.Count);
    }
}
