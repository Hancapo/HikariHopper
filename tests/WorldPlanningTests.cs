using System.Numerics;
using HikariHopper.Rendering.World;

namespace HikariHopper.Tests;

// RedFury's tests of the world's LOD planning, which the world copied from it.
public sealed class WorldPlanningTests
{
    private static WorldLodNode Node(uint id, uint? parent, float x, int children = 0) => new(new(id, 0), parent is { } p ? new(p, 0) : null,
        new(id, 2), Matrix4x4.Identity, new(x, 0, 0), 10, 3000, 1000, children);

    [Fact]
    public void DesiredBudgetMovesToNearHdAndDoesNotDependOnOldResidentDetail()
    {
        var a = Node(1, null, 0, 3); var b = Node(5, null, 900, 1); var hd = Node(6, 5, 900);
        var children = new[] { Node(2, 1, 0), Node(3, 1, 0), Node(4, 1, 0) };
        var graph = new WorldLodGraph(new[] { a, b, hd }.Concat(children));
        var prices = new Dictionary<uint, long> { [1] = 20, [2] = 160, [3] = 160, [4] = 160, [5] = 20, [6] = 150 };
        long Estimate(IEnumerable<WorldAssetKey> keys) => keys.Distinct().Sum(k => prices[k.Hash]);
        var origin = graph.Plan(Vector3.Zero, Estimate, 600);
        Assert.Contains(a.Id, origin); Assert.DoesNotContain(b.Id, origin);
        var near = graph.Plan(b.Center, Estimate, 600);
        Assert.Contains(b.Id, near); Assert.DoesNotContain(a.Id, near);
        var resident = new HashSet<WorldAssetKey>(children.Select(n => n.Asset)) { b.Asset };
        var switching = graph.Select(b.Center, resident.Contains, desiredRefinements: near);
        Assert.True(children.All(switching.Coverage.Contains)); Assert.Contains(a.Asset, switching.Requested);
        resident.Add(a.Asset); resident.Add(hd.Asset);
        var complete = graph.Select(b.Center, resident.Contains, desiredRefinements: near);
        Assert.Contains(a, complete.Coverage); Assert.Contains(hd, complete.Coverage);
        Assert.DoesNotContain(children[0], complete.Coverage);
        Assert.Equal(complete.Requested, graph.Select(b.Center, resident.Contains, (_, _) => false, desiredRefinements: near).Requested);
    }

    [Fact]
    public void IndependentRootTakesBudgetBeforeOptionalRefinements()
    {
        var a = Node(1, null, 0, 1); var child = Node(2, 1, 0);
        var orphan = Node(3, null, 7) with { Radius = .165f };
        var graph = new WorldLodGraph([a, child, orphan]);
        var plan = graph.Plan(Vector3.Zero, keys => keys.Sum(k => k.Hash == 1 ? 20L : 300L), 500);
        Assert.Empty(plan);
        var selected = graph.Select(Vector3.Zero, _ => true, desiredRefinements: plan);
        Assert.Contains(orphan, selected.Coverage); Assert.Contains(a, selected.Coverage);
    }
    [Fact]
    public void AncestorsInheritPriorityFromTheNearDetailTheyUnlock()
    {
        var large = Node(1, null, 0, 1) with { Radius = 1000 };
        var intermediate = Node(2, 1, 0, 1) with { Radius = 100 };
        var hd = Node(3, 2, 0) with { Radius = 1 };
        var other = Node(4, null, 25, 1); var otherHd = Node(5, 4, 25);
        var graph = new WorldLodGraph([large, intermediate, hd, other, otherHd]);
        long Estimate(IEnumerable<WorldAssetKey> keys) => keys.Sum(k => k.Hash is 3 or 5 ? 80L : 10L);
        var plan = graph.Plan(Vector3.Zero, Estimate, 100);
        Assert.Contains(large.Id, plan); Assert.Contains(intermediate.Id, plan); Assert.DoesNotContain(other.Id, plan);
    }

    [Fact]
    public void CoarseningReplacementsPrecedeNewRefinementAndKeepOldCoverage()
    {
        var old = Node(1, null, 700, 1); var oldHd = Node(2, 1, 700);
        var near = Node(3, null, 0, 1); var nearHd = Node(4, 3, 0);
        var graph = new WorldLodGraph([old, oldHd, near, nearHd]);
        var ready = new HashSet<WorldAssetKey> { oldHd.Asset, near.Asset };
        var selected = graph.Select(Vector3.Zero, ready.Contains, desiredRefinements: new HashSet<WorldEntityId> { near.Id });
        Assert.Equal(old.Asset, selected.Requested[0]);
        Assert.Contains(oldHd, selected.Coverage); Assert.Null(selected.Refinement);
        ready.Add(old.Asset);
        selected = graph.Select(Vector3.Zero, ready.Contains, desiredRefinements: new HashSet<WorldEntityId> { near.Id });
        Assert.DoesNotContain(oldHd, selected.Coverage); Assert.Contains(nearHd.Asset, selected.Requested);
    }

    [Fact]
    public void UnavailableCoarseReplacementKeepsItsChildrenWithoutBlockingOtherBranches()
    {
        var old = Node(1, null, 700, 1); var oldHd = Node(2, 1, 700);
        var near = Node(3, null, 0, 1); var nearHd = Node(4, 3, 0);
        var graph = new WorldLodGraph([old, oldHd, near, nearHd]);
        var ready = new HashSet<WorldAssetKey> { oldHd.Asset, near.Asset };
        var selected = graph.Select(Vector3.Zero, ready.Contains, unavailable: k => k == old.Asset,
            desiredRefinements: new HashSet<WorldEntityId> { near.Id });
        Assert.DoesNotContain(old.Asset, selected.Requested); Assert.Contains(oldHd, selected.Coverage);
        Assert.Contains(nearHd.Asset, selected.Requested);
    }

    [Fact]
    public void PlannedNearBranchDoesNotWaitForAnUnrelatedMissingRoot()
    {
        var parent = Node(1, null, 0, 1); var child = Node(2, 1, 0); var distant = Node(3, null, 2000);
        var graph = new WorldLodGraph([parent, child, distant]);
        var plan = graph.Plan(Vector3.Zero, keys => keys.Count(), 100);
        var selected = graph.Select(Vector3.Zero, k => k == parent.Asset, desiredRefinements: plan);
        Assert.Contains(child.Asset, selected.Requested);
        Assert.Contains(distant.Asset, selected.Requested);
        Assert.Contains(parent, selected.Coverage);
    }

    [Fact]
    public void SharedAllocationsAreChargedOnceButDistinctSameSizeTexturesAreNotMerged()
    {
        var a = new WorldMemoryCost(10, [new(1, 100), new(2, 30)]);
        var b = new WorldMemoryCost(20, [new(1, 100), new(3, 30)]);
        Assert.Equal(190, WorldMemoryCost.Total([a, b]));
        Assert.Equal(140, WorldMemoryCost.Total([a]));
    }
}
