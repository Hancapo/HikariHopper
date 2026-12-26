using System.Numerics;
using HikariHopper.Rendering.World;

namespace HikariHopper.Tests;

// RedFury's tests of the world plan's memory costs, which the world copied from it.
public sealed class WorldPlanCostTests
{
    private static WorldLodNode Node(uint id, uint? parent, uint asset, float x, int children = 0) => new(new(id, 0),
        parent is { } p ? new(p, 0) : null, new(asset, 2), Matrix4x4.Identity, new(x, 0, 0), 10, 3000, 1000, children);

    // The incremental plan must agree with re-totalling the whole cut on every step.
    private static (IReadOnlySet<WorldEntityId> Refinements, bool Pressure) Retotalled(WorldLodGraph graph, Vector3 eye,
        Func<WorldAssetKey, WorldMemoryCost> cost, long budget, Func<WorldAssetKey, bool>? unavailable = null, Func<WorldLodNode, bool>? active = null)
    {
        bool pressure = false;
        long Estimate(IEnumerable<WorldAssetKey> keys)
        { long bytes = WorldMemoryCost.Total(keys.Distinct().Select(cost)); pressure |= bytes > budget; return bytes; }
        return (graph.Plan(eye, Estimate, budget, unavailable, active), pressure);
    }

    private static void AssertPlan(WorldLodGraph graph, Func<WorldAssetKey, WorldMemoryCost> cost, long budget, bool pressure, params uint[] refined)
    {
        var plan = graph.Plan(Vector3.Zero, cost, budget);
        Assert.Equal(refined.Order(), plan.Refinements.Select(id => id.Map).Order());
        Assert.Equal(pressure, plan.Pressure);
        var old = Retotalled(graph, Vector3.Zero, cost, budget);
        Assert.True(old.Refinements.SetEquals(plan.Refinements)); Assert.Equal(old.Pressure, plan.Pressure);
    }

    [Fact]
    public void SharedAssetsAndTexturesAreChargedOnceAndRejectedStepsAreUndone()
    {
        // Two children share asset 2 and both share texture 1 with root 3. Initial cut {1, 3} costs 120.
        // Refining 1 gives {2, 3} = 50 + 10 + 100 = 160; refining 3 after that gives {2, 4} = 170.
        var graph = new WorldLodGraph([Node(1, null, 1, 0, 2), Node(11, 1, 2, 0), Node(12, 1, 2, 0),
            Node(3, null, 3, 100, 1), Node(31, 3, 4, 100)]);
        var costs = new Dictionary<uint, WorldMemoryCost>
        {
            [1] = new(10), [2] = new(50, [new(1, 100)]), [3] = new(10, [new(1, 100)]), [4] = new(20, [new(1, 100)]),
        };
        WorldMemoryCost Cost(WorldAssetKey key) => costs[key.Hash];
        AssertPlan(graph, Cost, 170, false, 1, 3);
        AssertPlan(graph, Cost, 160, true, 1);
        // Refining 1 (160) is rejected; refining 3 from the restored {1, 3} gives {1, 4} = 130.
        AssertPlan(graph, Cost, 159, true, 3);
        AssertPlan(graph, Cost, 119, true);
    }

    [Fact]
    public void ThePlanListsWhatItsCutDrawsNearestFirst()
    {
        var graph = new WorldLodGraph([Node(1, null, 1, 0, 2), Node(11, 1, 2, 40), Node(12, 1, 5, 20), Node(3, null, 3, 100, 1), Node(31, 3, 5, 100)]);
        WorldMemoryCost Cost(WorldAssetKey key) => new(key.Hash == 5 ? 30 : 10);
        uint[] Assets(long budget) => [.. graph.Plan(Vector3.Zero, Cost, budget).Assets.Select(asset => asset.Hash)];
        // Both refined, asset 5 once, where it's nearest; then neither, the roots kept.
        Assert.Equal([5, 2], Assets(100));
        Assert.Equal([1, 3], Assets(20));
    }

    [Fact]
    public void RejectedStepRestoresASharedSizeItRaised()
    {
        // Roots 1 and 3 share identity 1 at 100 bytes; refining 1 raises it to 150 (210 in all) and is rejected.
        // Refining 3 then fits exactly at 140 only if the raise was undone.
        var graph = new WorldLodGraph([Node(1, null, 1, 0, 1), Node(11, 1, 2, 0), Node(3, null, 3, 100, 1), Node(31, 3, 4, 100)]);
        var costs = new Dictionary<uint, WorldMemoryCost>
        {
            [1] = new(0, [new(1, 100)]), [2] = new(60, [new(1, 150)]), [3] = new(0, [new(1, 100)]), [4] = new(40),
        };
        WorldMemoryCost Cost(WorldAssetKey key) => costs[key.Hash];
        AssertPlan(graph, Cost, 140, true, 3);
        AssertPlan(graph, Cost, 250, false, 1, 3);
        AssertPlan(graph, Cost, 210, true, 1);
    }

    [Fact]
    public void PlanningAgainUsesTheNewFootprintsAndLeavesThePreviousCutIntact()
    {
        var graph = new WorldLodGraph([Node(1, null, 1, 0, 1), Node(2, 1, 2, 0)]);
        var budget = new WorldStreamingBudget(256L * 1024 * 1024 + 100);
        var child = new WorldAssetKey(2, 2);
        budget.Observe(child, new WorldMemoryCost(20, [new(1, 80)]));
        WorldStreamingBudget snapshot = budget.Snapshot();
        var first = snapshot.Plan(graph, Vector3.Zero, _ => false);
        budget.Observe(child, new WorldMemoryCost(20, [new(1, 81)]));
        var second = budget.Snapshot(snapshot).Plan(graph, Vector3.Zero, _ => false);
        Assert.Single(first.Refinements);
        Assert.False(first.Pressure);
        Assert.Empty(second.Refinements);
        Assert.True(second.Pressure);
    }

    [Fact]
    public void PressureReportsOnlyBudgetRejections()
    {
        var graph = new WorldLodGraph([Node(1, null, 1, 0, 1), Node(2, 1, 2, 0), Node(3, null, 3, 0, 2), Node(4, 3, 4, 0)]);
        WorldMemoryCost Cost(WorldAssetKey key) => new(key.Hash == 2 ? 1000 : 1);
        // Node 3 expects two children but has one, and node 2's asset is unavailable: neither is a budget rejection.
        var plan = graph.Plan(Vector3.Zero, Cost, 10, unavailable: key => key.Hash == 2);
        Assert.Empty(plan.Refinements); Assert.False(plan.Pressure);
        plan = graph.Plan(Vector3.Zero, Cost, 10);
        Assert.Empty(plan.Refinements); Assert.True(plan.Pressure);
        // An inactive child is not charged.
        plan = graph.Plan(Vector3.Zero, Cost, 10, active: node => node.Id.Map != 2);
        Assert.Contains(new WorldEntityId(1, 0), plan.Refinements); Assert.False(plan.Pressure);
    }

    [Fact]
    public void IncrementalPlanMatchesRetotalledPlanOnRandomForests()
    {
        int refinements = 0, pressured = 0, relaxed = 0;
        for (int seed = 0; seed < 300; seed++)
        {
            var random = new Random(seed);
            var (graph, cost) = RandomForest(random);
            long full = WorldMemoryCost.Total(graph.Nodes.Select(n => n.Asset).Distinct().Select(cost));
            long budget = random.NextInt64(0, full + 1);
            var unavailable = new HashSet<WorldAssetKey>(graph.Nodes.Where(_ => random.Next(10) == 0).Select(n => n.Asset));
            Func<WorldLodNode, bool>? active = seed % 3 == 0 ? node => node.Id.Map % 7 != 0 : null;
            var eye = new Vector3(random.NextSingle() * 800 - 400, random.NextSingle() * 800 - 400, 0);
            var plan = graph.Plan(eye, cost, budget, unavailable.Contains, active);
            var old = Retotalled(graph, eye, cost, budget, unavailable.Contains, active);
            Assert.True(old.Refinements.SetEquals(plan.Refinements), $"seed {seed}");
            Assert.Equal(old.Pressure, plan.Pressure);
            refinements += plan.Refinements.Count; if (plan.Pressure) pressured++; else relaxed++;
        }
        Assert.True(refinements > 150 && pressured > 30 && relaxed > 30, $"{refinements} {pressured} {relaxed}");
    }

    // Nested LOD levels, assets shared across nodes, texture identities shared across assets, mismatched child counts.
    private static (WorldLodGraph Graph, Func<WorldAssetKey, WorldMemoryCost> Cost) RandomForest(Random random)
    {
        var nodes = new List<WorldLodNode>(); uint next = 1;
        int assets = random.Next(5, 40);
        void Add(WorldEntityId? parent, Vector3 center, int depth)
        {
            int children = depth < 3 ? random.Next(0, 4) : 0;
            int expected = random.Next(8) == 0 ? children + 1 : children;
            var id = new WorldEntityId(next++, 0);
            nodes.Add(new(id, parent, new((uint)random.Next(assets), 2), Matrix4x4.Identity, center, 10,
                random.Next(200, 1500), random.Next(2) == 0 ? 0 : random.Next(100, 900), expected)
                { EntityFlags = random.Next(4) == 0 ? 2u : 0 });
            for (int i = 0; i < children; i++)
                Add(id, center + new Vector3(random.NextSingle() * 200 - 100, random.NextSingle() * 200 - 100, 0), depth + 1);
        }
        for (int i = random.Next(1, 8); i > 0; i--) Add(null, new(random.NextSingle() * 800 - 400, random.NextSingle() * 800 - 400, 0), 0);
        var textures = Enumerable.Range(1, 10).Select(i => new WorldSharedMemory(i, random.Next(1, 500))).ToArray();
        var costs = Enumerable.Range(0, assets).Select(_ => new WorldMemoryCost(random.Next(0, 300),
            textures.Where(_ => random.Next(4) == 0))).ToArray();
        return (new WorldLodGraph(nodes), key => costs[key.Hash]);
    }

    [Fact]
    public void IncrementalPlanAllocatesFarLessThanRetotalling()
    {
        // 64 roots of 8 children of 8 grandchildren: 4,672 nodes, all refined into a 4,096-node cut.
        var nodes = new List<WorldLodNode>(); uint next = 1;
        for (int r = 0; r < 64; r++)
        {
            var root = Node(next++, null, next, r, 8); nodes.Add(root);
            for (int c = 0; c < 8; c++)
            {
                var child = Node(next++, root.Id.Map, next, r, 8); nodes.Add(child);
                for (int g = 0; g < 8; g++) nodes.Add(Node(next++, child.Id.Map, next, r));
            }
        }
        var graph = new WorldLodGraph(nodes);
        var costs = new Dictionary<WorldAssetKey, WorldMemoryCost>();
        foreach (var node in nodes) costs[node.Asset] = new(100, [new(node.Asset.Hash % 97 + 1, 1000)]);
        WorldMemoryCost Cost(WorldAssetKey key) => costs[key];
        long Allocated(Action plan)
        {
            plan();
            long before = GC.GetAllocatedBytesForCurrentThread(); plan();
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        long incremental = Allocated(() => Assert.Equal(576, graph.Plan(Vector3.Zero, Cost, long.MaxValue).Refinements.Count));
        long retotalled = Allocated(() => Assert.Equal(576, Retotalled(graph, Vector3.Zero, Cost, long.MaxValue).Refinements.Count));
        Assert.True(incremental * 20 < retotalled, $"{incremental} vs {retotalled} bytes");
    }
}
