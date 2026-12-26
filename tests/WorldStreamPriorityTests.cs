using System.Numerics;
using HikariHopper.Rendering.World;

namespace HikariHopper.Tests;

// RedFury's tests of the world's streaming priority, which the world copied from it.
public sealed class WorldStreamPriorityTests
{
    private static WorldLodNode Node(uint id, float x, uint flags = 0, WorldEntityId? parent = null, int children = 0)
        => new(new(id, 0), parent, new(id, 2), Matrix4x4.Identity, new(x, 0, 0), 1, 1000, 500, children) { EntityFlags = flags };

    [Fact]
    public void NormalRootsLoadBeforeCloserLowPriorityRootsWithoutDroppingEither()
    {
        var low = Node(1, 1, 2); var normal = Node(2, 100);
        var selection = new WorldLodGraph([low, normal]).Select(Vector3.Zero, _ => false);
        Assert.Equal(new[] { normal.Asset, low.Asset }, selection.Requested);
    }

    [Fact]
    public void RefinementWaitsForEveryBranchAndVisibilityDoesNotChangeCoverage()
    {
        var root = Node(1, 10, children: 2);
        var left = Node(2, 5, parent: root.Id);
        var right = Node(3, 15, parent: root.Id, children: 1);
        var leaf = Node(4, 15, parent: right.Id);
        var graph = new WorldLodGraph([root, left, right, leaf]);
        var ready = new HashSet<WorldAssetKey> { root.Asset, left.Asset };
        Assert.Equal([root], graph.Select(Vector3.Zero, ready.Contains).Visible);

        ready.Add(leaf.Asset);
        var full = graph.Select(Vector3.Zero, ready.Contains);
        var filtered = graph.Select(Vector3.Zero, ready.Contains, (center, _) => center.X < 10);
        Assert.Equal([left, leaf], full.Visible);
        Assert.Equal([left], filtered.Visible);
        Assert.Equal(full.Visible, filtered.Coverage);
        Assert.Equal(full.Requested, filtered.Requested);
    }

    [Fact]
    public void SharedAssetUsesItsMostUrgentPlacement()
    {
        var low = Node(1, 1, 2); var normal = Node(2, 100) with { Asset = low.Asset };
        var other = Node(3, 200);
        Assert.Equal(new[] { low.Asset, other.Asset }, new WorldLodGraph([low, other, normal]).Select(Vector3.Zero, _ => false).Requested);
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(2u)]
    public void MixedSiblingGroupIsAdmittedBeforeLowGroupAndRequestedWhole(uint parentFlags)
    {
        var lowParent = Node(1, 1, 0, children: 2); var lowChild = Node(2, 1, 2, lowParent.Id);
        var lowSibling = Node(6, 1, 2, lowParent.Id);
        var parent = Node(3, 100, parentFlags, children: 2);
        var a = Node(4, 100, 2, parent.Id); var b = Node(5, 100, 0, parent.Id);
        var graph = new WorldLodGraph([lowParent, lowChild, lowSibling, parent, a, b]);
        var selection = graph.Select(Vector3.Zero, k => k == parent.Asset || k == lowParent.Asset);
        Assert.Equal(parent.Id, selection.Refinement!.Parent);
        Assert.Contains(a.Asset, selection.Requested); Assert.Contains(b.Asset, selection.Requested);
        Assert.DoesNotContain(lowChild.Asset, selection.Requested);
        Assert.Equal(new[] { lowParent, parent }, selection.Coverage);
        var plan = graph.Plan(Vector3.Zero, keys => keys.Count() * 10, 30);
        Assert.Contains(parent.Id, plan); Assert.DoesNotContain(lowParent.Id, plan);
    }

    [Fact]
    public void MergedAdmissionRetainsAllLowPriorityMetadata()
    {
        var a = Node(1, 1, children: 1); var b = Node(2, 2, children: 1);
        var c = Node(3, 1, 2, a.Id); var d = Node(4, 2, 2, b.Id);
        var selection = new WorldLodGraph([a, b, c, d]).Select(Vector3.Zero,
            k => k == a.Asset || k == b.Asset, admitRefinement: g => g.LowPriority, maxRefinementGroups: 2);
        Assert.Contains(c.Asset, selection.Requested); Assert.Contains(d.Asset, selection.Requested);
    }
}
