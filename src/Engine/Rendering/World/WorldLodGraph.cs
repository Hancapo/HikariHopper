using System.Numerics;
using CommonFury;
using TransformMath = CommonFury.Numerics.TransformMath;
using VectorMath = CommonFury.Numerics.VectorMath;

namespace HikariHopper.Rendering.World;

/// <summary>Entity identity within an effective, overlay-selected map.</summary>
internal readonly record struct WorldEntityId(uint Map, int Index);
/// <summary>Shared render asset identity; Member selects a drawable within a dictionary.</summary>
internal readonly record struct WorldAssetKey(uint Hash, byte Extension, uint Member = 0, uint TextureDictionary = 0);
/// <summary>Compact placement and LOD metadata.</summary>
internal sealed record WorldLodNode(WorldEntityId Id, WorldEntityId? Parent, WorldAssetKey Asset,
    Matrix4x4 Transform, Vector3 Center, float Radius, float Distance, float ChildDistance, int ExpectedChildren)
{
    public uint EntityFlags { get; init; }
    /// <summary>Entity tint index (CEntityDef tintValue): the tint palette row for this placement; 0 keeps the material's row.</summary>
    public uint TintValue { get; init; }
    /// <summary>
    /// How far this placement's most detailed drawable level goes, where its game sets that by the entity; nought for the
    /// asset's own distances (<see cref="WorldAsset.LodReach2"/>).
    /// </summary>
    public float LevelReach { get; init; }
    /// <summary>Full 64-bit archetype mask, distinct from the archetype's 32-bit Flags field.</summary>
    public ulong ArchetypeFlags { get; init; }
    /// <summary>Time-archetype hours and flags (see <see cref="WorldTimeFlags"/>); untimed archetypes are active every hour.</summary>
    public uint TimeFlags { get; init; } = WorldTimeFlags.AllHours;
    /// <summary>False for untimed archetypes and for time flags that enable every hour.</summary>
    public bool IsTimed => (TimeFlags & WorldTimeFlags.AllHours) != WorldTimeFlags.AllHours;
    /// <summary>Asset-local coordinates; no activation or entity override policy is applied.</summary>
    public WorldLightSet ArchetypeLights { get; init; } = WorldLightSet.Empty;
    public WorldLightSet EntityLights { get; init; } = WorldLightSet.Empty;
    /// <summary>Requests are secondary to normal placements, except when needed by a normal sibling transaction.</summary>
    public bool StreamLowPriority => (EntityFlags & 2) != 0;
    /// <summary>World-space instances sharing this asset; empty means a single regular placement.</summary>
    public IReadOnlyList<WorldInstance> Instances { get; init; } = [];
    /// <summary>Optional weights for the two local X offsets in UV2, one pair per placement including a single placement.</summary>
    public Vector2[]? MorphWeights { get; init; }
    /// <summary>
    /// Placed in the session, in a map of the user's: where it stands is a move of the session's (its own transform is
    /// only where it was made), and what the game's maps have at the same spot doesn't move with it.
    /// </summary>
    public bool Placed { get; init; }
    /// <summary>An unexpanded grass batch must not be drawn as a regular entity.</summary>
    public WorldGrassBatch? Grass { get; init; }
}
/// <summary>Compact world-space prop transform and its conservative bounding sphere.</summary>
internal readonly record struct WorldInstance(CommonFury.Numerics.Matrix3x4 TransformRows, Vector3 Center, float Radius)
{
    /// <summary>Null for ordinary props.</summary>
    public WorldGrassAttributes? Grass { get; init; }
    /// <summary>Row-vector affine matrix, independent of the batch node's transform.</summary>
    public Matrix4x4 Transform => TransformMath.FromPackedBasis(TransformRows);
}
/// <summary>A culled drawing list plus camera-orientation-independent load and retention requests.</summary>
internal sealed record WorldSelection(IReadOnlyList<WorldLodNode> Visible, IReadOnlyList<WorldAssetKey> Requested)
{
    /// <summary>The unculled resident LOD cut. Instance storage must be reserved for these placements, not only Visible.</summary>
    public IReadOnlyList<WorldLodNode> Coverage { get; init; } = Visible;
    /// <summary>The single next-level sibling transaction being prepared, if any.</summary>
    public WorldRefinement? Refinement { get; init; }
}
/// <summary>A next-level coverage replacement; the parent stays visible until the group is resident.</summary>
internal sealed record WorldRefinement(WorldEntityId Parent, IReadOnlyList<WorldAssetKey> Required, float Priority)
{
    /// <summary>True only when every member of this complete replacement group has low streaming priority.</summary>
    public bool LowPriority { get; init; }
}

/// <summary>Parents to refine, as desired refinements for <see cref="WorldLodGraph.Select"/>. <c>Pressure</c> is true when
/// the budget turned at least one refinement away.</summary>
internal sealed record WorldPlan(IReadOnlySet<WorldEntityId> Refinements, bool Pressure)
{
    /// <summary>The assets of the planned cut, each once: normal priority before low, nearest first.</summary>
    public IReadOnlyList<WorldAssetKey> Assets { get; init; } = [];
}

/// <summary>Resolved inter-map LOD forest.</summary>
/// <remarks>Selection is single-threaded and never transforms children by their LOD parent.</remarks>
internal sealed class WorldLodGraph
{
    public static WorldEntityId? ParentReference(uint map, uint parentMap, int parentIndex, uint flags)
        => parentIndex == -1 ? null : new((flags & 8) != 0 ? parentMap : map, parentIndex);
    private const float CellSize = 512;
    private readonly WorldLodNode[] nodes;
    private readonly IndexedParentGraph graph;
    private readonly Dictionary<(int X, int Y), List<int>> cells = [];
    private readonly List<int> largeRoots = [];
    private readonly HashSet<int> refined = [];
    private WorldEntityId? preparing;
    public IReadOnlyList<WorldLodNode> Nodes { get; }
    public IReadOnlyList<string> Diagnostics { get; }
    /// <summary>Rejects duplicate identities and non-finite bounds.</summary>
    public WorldLodGraph(IEnumerable<WorldLodNode> source)
    {
        nodes = source.ToArray(); Nodes = Array.AsReadOnly(nodes); byMap = new(ByMap);
        var ids = new Dictionary<WorldEntityId, int>(); var diagnostics = new List<string>();
        for (int i = 0; i < nodes.Length; i++)
        {
            var n = nodes[i];
            if (!float.IsFinite(n.Center.LengthSquared()) || !float.IsFinite(n.Radius) || n.Radius < 0 ||
                !float.IsFinite(n.Distance) || n.Distance <= 0 || !float.IsFinite(n.ChildDistance) || n.ExpectedChildren < 0 ||
                !VectorMath.IsFinite(n.Transform))
                throw new ArgumentException("Invalid world placement bounds or distances.", nameof(source));
            if (!ids.TryAdd(n.Id, i)) throw new ArgumentException("Duplicate world entity identity.", nameof(source));
            if (n.Grass is { } grass && (grass.BatchIndex < 0 || grass.InstanceCount is < 0 or > 65535 ||
                !float.IsFinite(grass.ModelCenter.LengthSquared()) || !float.IsFinite(grass.ModelRadius) || grass.ModelRadius <= 0))
                throw new ArgumentException("Invalid deferred grass descriptor.", nameof(source));
            foreach (var instance in n.Instances)
                if (!float.IsFinite(instance.Center.LengthSquared()) || !float.IsFinite(instance.Radius) || instance.Radius < 0 || !VectorMath.IsFinite(instance.Transform))
                    throw new ArgumentException("Invalid world instance bounds or transform.", nameof(source));
        }
        int[] parents = new int[nodes.Length];
        for (int i = 0; i < nodes.Length; i++)
        {
            parents[i] = -1;
            if (nodes[i].Parent is { } parent)
            {
                if (ids.TryGetValue(parent, out int index)) parents[i] = index;
                else { parents[i] = -2; diagnostics.Add($"Missing LOD parent {parent} for {nodes[i].Id}; branch awaits its parent."); }
            }
        }
        graph = IndexedParentGraph.Build(parents);
        if (graph.HasCycles) diagnostics.Add("Cyclic LOD branches are excluded from rendering.");
        for (int i = 0; i < nodes.Length; i++)
            if (nodes[i].ExpectedChildren != graph.Children[i].Count)
                diagnostics.Add($"LOD child count mismatch at {nodes[i].Id}: {graph.Children[i].Count}/{nodes[i].ExpectedChildren}.");
        foreach (int root in graph.Roots)
        {
            var n = nodes[root]; float radius = n.Distance + n.Radius;
            int x0 = Cell(n.Center.X - radius), x1 = Cell(n.Center.X + radius), y0 = Cell(n.Center.Y - radius), y1 = Cell(n.Center.Y + radius);
            if (((long)x1 - x0 + 1) * ((long)y1 - y0 + 1) > 256) { largeRoots.Add(root); continue; }
            for (int x = x0; x <= x1; x++) for (int y = y0; y <= y1; y++)
            { if (!cells.TryGetValue((x, y), out var list)) cells.Add((x, y), list = []); list.Add(root); }
        }
        Diagnostics = diagnostics.AsReadOnly();
    }
    // Where each map's placements are among the nodes, in runs, as most of a map's come one after another; and the maps
    // whose placements stand in for another map's from afar. Made as they're first asked for.
    private readonly Lazy<(Dictionary<uint, List<(int First, int End)>> Runs, HashSet<uint> StandingIn)> byMap;

    /// <summary>A map's placements.</summary>
    public IEnumerable<WorldLodNode> OfMap(uint map)
    {
        if (!byMap.Value.Runs.TryGetValue(map, out var runs))
            yield break;
        foreach (var (first, end) in runs)
            for (int i = first; i < end; i++)
                yield return nodes[i];
    }

    /// <summary>The placement that stands in for one from farthest: its parent's parent, as far as they go; itself without any.</summary>
    public WorldLodNode RootOf(WorldLodNode node)
    {
        if (!byMap.Value.Runs.TryGetValue(node.Id.Map, out var runs))
            return node;
        foreach (var (first, end) in runs)
            for (int i = first; i < end; i++)
                if (nodes[i].Id == node.Id)
                {
                    // One that goes round in a circle ends.
                    for (int step = 0; step < 16 && graph.Parents[i] >= 0; step++)
                        i = graph.Parents[i];
                    return nodes[i];
                }
        return node;
    }

    /// <summary>Whether a map has placements that stand in for another map's from afar.</summary>
    public bool StandsIn(uint map) => byMap.Value.StandingIn.Contains(map);

    private (Dictionary<uint, List<(int First, int End)>> Runs, HashSet<uint> StandingIn) ByMap()
    {
        var runs = new Dictionary<uint, List<(int First, int End)>>();
        var standing = new HashSet<uint>();
        for (int first = 0, i = 0; i < nodes.Length; i++)
        {
            uint map = nodes[i].Id.Map;
            if (nodes[i].Parent is { } parent && parent.Map != map)
                standing.Add(parent.Map);
            if (i + 1 < nodes.Length && nodes[i + 1].Id.Map == map)
                continue;
            if (!runs.TryGetValue(map, out var own))
                runs.Add(map, own = []);
            own.Add((first, i + 1));
            first = i + 1;
        }
        return (runs, standing);
    }

    private static int Cell(float value) => (int)Math.Clamp(Math.Floor((double)value / CellSize), -1_000_000_000, 1_000_000_000);
    private static float DistancePriority(Vector3 eye, WorldLodNode node)
        => Math.Max(0, Vector3.Distance(eye, node.Center) - node.Radius) + node.Radius * .05f;
    private float ChildThreshold(int index)
    {
        var node = nodes[index];
        if (node.ChildDistance > 0) return node.ChildDistance;
        var children = graph.Children[index]; float threshold = 0;
        for (int k = 0; k < children.Count; k++) threshold = Math.Max(threshold, nodes[children[k]].Distance);
        return threshold;
    }
    private float RefinementPriority(int index, Vector3 eye, Dictionary<int, float> cache, Func<WorldLodNode, bool>? active, int depth = 0)
    {
        if (cache.TryGetValue(index, out float priority)) return priority;
        var node = nodes[index]; priority = DistancePriority(eye, node);
        var children = graph.Children[index];
        if (depth < 128 && children.Count > 0 && children.Count == node.ExpectedChildren && Vector3.Distance(eye, node.Center) - node.Radius < ChildThreshold(index))
            for (int k = 0; k < children.Count; k++)
                if (active?.Invoke(nodes[children[k]]) ?? true) priority = Math.Min(priority, RefinementPriority(children[k], eye, cache, active, depth + 1));
        cache[index] = priority; return priority;
    }
    private static readonly WorldMemoryCost Unpriced = new(0);
    /// <summary>Plans as <see cref="Plan(Vector3, Func{WorldAssetKey, WorldMemoryCost}, long, Func{WorldAssetKey, bool}, Func{WorldLodNode, bool})"/>,
    /// but <paramref name="estimate"/> prices the whole cut's distinct assets on every refinement step, so planning cost grows
    /// with the square of the cut. Returns the parents to refine.</summary>
    public IReadOnlySet<WorldEntityId> Plan(Vector3 eye, Func<IEnumerable<WorldAssetKey>, long> estimate, long budget,
        Func<WorldAssetKey, bool>? unavailable = null, Func<WorldLodNode, bool>? active = null)
    {
        ArgumentNullException.ThrowIfNull(estimate); ArgumentOutOfRangeException.ThrowIfNegative(budget);
        return Plan(eye, new WorldCutCost(_ => Unpriced), cut => estimate(cut.Assets) <= budget, unavailable, active).Refinements;
    }
    /// <summary>Plans the distance-based cut from scratch under <paramref name="budget"/>; resident state and camera
    /// orientation do not influence it. An over-budget coarse cut is kept rather than dropping root entities.
    /// Entities failing <paramref name="active"/> (time archetypes out of hours) and their LOD subtrees are absent.</summary>
    /// <remarks><paramref name="cost"/> is called at most once per distinct asset and plan. The cut is charged as by
    /// <see cref="WorldMemoryCost.Total"/> and kept as a running total; when footprints disagree on the size of one shared
    /// identity, the largest reported since that identity was last unreferenced is charged.</remarks>
    public WorldPlan Plan(Vector3 eye, Func<WorldAssetKey, WorldMemoryCost> cost, long budget,
        Func<WorldAssetKey, bool>? unavailable = null, Func<WorldLodNode, bool>? active = null)
    {
        ArgumentNullException.ThrowIfNull(cost); ArgumentOutOfRangeException.ThrowIfNegative(budget);
        return Plan(eye, new WorldCutCost(cost), budget, unavailable, active);
    }

    internal WorldPlan Plan(Vector3 eye, WorldCutCost cut, long budget,
        Func<WorldAssetKey, bool>? unavailable, Func<WorldLodNode, bool>? active)
    {
        cut.Reset();
        return Plan(eye, cut, current => current.Bytes <= budget, unavailable, active);
    }
    private WorldPlan Plan(Vector3 eye, WorldCutCost cut, Func<WorldCutCost, bool> fits,
        Func<WorldAssetKey, bool>? unavailable, Func<WorldLodNode, bool>? active)
    {
        if (!float.IsFinite(eye.LengthSquared())) throw new ArgumentOutOfRangeException(nameof(eye));
        Scratch scratch = Take(ref planScratch);
        var split = new HashSet<WorldEntityId>(); bool pressure = false; var planned = scratch.Indexes;
        var priorities = scratch.Priorities;
        var queue = scratch.Queue;
        void Candidate(int i)
        {
            var n = nodes[i]; var children = graph.Children[i];
            if (children.Count == 0 || children.Count != n.ExpectedChildren) return;
            bool low = true;
            for (int k = 0; k < children.Count; k++)
            {
                int c = children[k];
                if (!Active(c)) continue;
                if (unavailable?.Invoke(nodes[c].Asset) ?? false) return;
                low &= nodes[c].StreamLowPriority;
            }
            if (Math.Max(0, Vector3.Distance(eye, n.Center) - n.Radius) < ChildThreshold(i))
                queue.Enqueue(i, (low, RefinementPriority(i, eye, priorities, active), i));
        }
        bool Active(int i) => active?.Invoke(nodes[i]) ?? true;
        void Root(int i)
        {
            var n = nodes[i];
            if (Active(i) && Vector3.Distance(eye, n.Center) - n.Radius <= n.Distance && !(unavailable?.Invoke(n.Asset) ?? false))
            { cut.Add(n.Asset); planned.Add(i); Candidate(i); }
        }
        if (cells.TryGetValue((Cell(eye.X), Cell(eye.Y)), out var roots)) foreach (int i in roots) Root(i);
        foreach (int i in largeRoots) Root(i);
        cut.Commit();
        while (queue.TryDequeue(out int parent, out _))
        {
            var children = graph.Children[parent];
            cut.Remove(nodes[parent].Asset);
            for (int k = 0; k < children.Count; k++) if (Active(children[k])) cut.Add(nodes[children[k]].Asset);
            if (fits(cut))
            {
                cut.Commit(); split.Add(nodes[parent].Id); planned.Remove(parent);
                for (int k = 0; k < children.Count; k++) if (Active(children[k])) { planned.Add(children[k]); Candidate(children[k]); }
            }
            else { cut.Rollback(); pressure = true; }
        }
        var plan = new WorldPlan(split, pressure) { Assets = Nearest(eye, planned, scratch.Requests) };
        planScratch = scratch;
        return plan;
    }
    // What a plan and a selection work with, a few thousand entries each and ten a second while the camera moves: kept
    // for the next. One of each runs at a time; another at once has its own.
    private sealed class Scratch
    {
        internal readonly HashSet<int> Indexes = [];
        internal readonly Dictionary<int, float> Priorities = [];
        internal readonly Dictionary<int, bool> Coverage = [];
        internal readonly Dictionary<WorldAssetKey, (bool Low, float Distance)> Requests = [];
        internal readonly PriorityQueue<int, (bool Low, float Distance, int Index)> Queue = new();
    }

    private Scratch? planScratch, selectScratch;

    private static Scratch Take(ref Scratch? kept)
    {
        Scratch scratch = Interlocked.Exchange(ref kept, null) ?? new();
        scratch.Indexes.Clear();
        scratch.Priorities.Clear();
        scratch.Coverage.Clear();
        scratch.Requests.Clear();
        scratch.Queue.Clear();
        return scratch;
    }

    // Each asset of these placements once, as its nearest one asks for it.
    private WorldAssetKey[] Nearest(Vector3 eye, HashSet<int> placements, Dictionary<WorldAssetKey, (bool Low, float Distance)> assets)
    {
        foreach (int i in placements)
        {
            var priority = (nodes[i].StreamLowPriority, DistancePriority(eye, nodes[i]));
            if (!assets.TryGetValue(nodes[i].Asset, out var nearest) || priority.CompareTo(nearest) < 0) assets[nodes[i].Asset] = priority;
        }
        return [.. assets.OrderBy(asset => asset.Value).Select(asset => asset.Key)];
    }
    /// <summary>Selects nearby coverage independent of camera orientation; a parent is replaced only when all sibling subtrees
    /// are ready. <paramref name="visible"/> filters drawing only; offscreen coverage stays requested and protected from eviction.
    /// Up to <paramref name="maxRefinementGroups"/> groups are prepared, normal priority before low and nearest first, while
    /// the merged group passes <paramref name="admitRefinement"/>. Entities failing <paramref name="active"/> (time archetypes
    /// out of hours) and their LOD subtrees are neither requested nor drawn, and count as covered for their parent.</summary>
    public WorldSelection Select(Vector3 eye, Func<WorldAssetKey, bool> ready, Func<Vector3, float, bool>? visible = null,
        Func<WorldRefinement, bool>? admitRefinement = null, Func<WorldAssetKey, bool>? unavailable = null,
        IReadOnlySet<WorldEntityId>? desiredRefinements = null, int maxRefinementGroups = 1, Func<WorldLodNode, bool>? active = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxRefinementGroups, 1);
        if (!float.IsFinite(eye.LengthSquared())) throw new ArgumentOutOfRangeException(nameof(eye));
        ArgumentNullException.ThrowIfNull(ready);
        Scratch scratch = Take(ref selectScratch);
        var selected = new List<WorldLodNode>(); var requests = scratch.Requests; var nextRefined = scratch.Indexes;
        var groups = new List<WorldRefinement>(); var coverage = scratch.Coverage;
        var priorities = scratch.Priorities;
        bool missingCoverage = false, coarsening = false;
        bool Complete(int i) => graph.Children[i].Count > 0 && graph.Children[i].Count == nodes[i].ExpectedChildren;
        bool Active(int i) => active?.Invoke(nodes[i]) ?? true;
        float Priority(int i) => desiredRefinements is not null ? RefinementPriority(i, eye, priorities, active)
            : Math.Max(0, Vector3.Distance(eye, nodes[i].Center) - nodes[i].Radius) / Math.Max(nodes[i].Radius, 1);
        void Request(WorldAssetKey key, float priority, bool low = false)
        {
            var value = (low, priority);
            if (!(unavailable?.Invoke(key) ?? false) && (!requests.TryGetValue(key, out var previous) || value.CompareTo(previous) < 0)) requests[key] = value;
        }
        bool Covered(int index, int depth)
        {
            if (depth >= 128) return false;
            if (!coverage.TryGetValue(index, out bool result))
            {
                result = !Active(index) || ready(nodes[index].Asset) || Complete(index) && ChildrenCovered(index, depth);
                coverage[index] = result;
            }
            return result;
        }
        bool ChildrenCovered(int index, int depth)
        {
            var children = graph.Children[index];
            for (int k = 0; k < children.Count; k++)
                if (!Covered(children[k], depth + 1)) return false;
            return true;
        }
        void Hold(int index, int depth)
        {
            if (depth >= 128 || !Active(index)) return;
            if (ready(nodes[index].Asset)) { selected.Add(nodes[index]); Request(nodes[index].Asset, Priority(index), nodes[index].StreamLowPriority); }
            else foreach (int child in graph.Children[index]) Hold(child, depth + 1);
        }
        void Visit(int index, int depth)
        {
            var n = nodes[index];
            if (depth >= 128 || !Active(index)) return;
            bool complete = Complete(index), fine = false;
            if (complete)
            {
                float threshold = ChildThreshold(index) * (refined.Contains(index) ? 1.1f : 1);
                fine = desiredRefinements?.Contains(n.Id) ?? Vector3.Distance(eye, n.Center) - n.Radius < threshold;
                if (fine && ChildrenCovered(index, depth))
                {
                    nextRefined.Add(index);
                    foreach (int child in graph.Children[index]) Visit(child, depth + 1);
                    return;
                }
            }
            Request(n.Asset, Priority(index), n.StreamLowPriority);
            if (ready(n.Asset))
            {
                selected.Add(n);
                if (fine) groups.Add(new(n.Id, graph.Children[index].Where(Active).Select(c => nodes[c].Asset).Distinct().ToArray(), Priority(index))
                    { LowPriority = graph.Children[index].Where(Active).All(c => nodes[c].StreamLowPriority) });
            }
            else if (complete && ChildrenCovered(index, depth))
            {
                // During coarsening, keep the old coverage while the requested parent loads.
                coarsening |= !(unavailable?.Invoke(n.Asset) ?? false);
                Request(n.Asset, float.MinValue);
                foreach (int child in graph.Children[index]) Hold(child, depth + 1);
            }
        }
        void Root(int root)
        {
            var n = nodes[root];
            if (Active(root) && Vector3.Distance(eye, n.Center) - n.Radius <= n.Distance)
            {
                missingCoverage |= !Covered(root, 0) && !(unavailable?.Invoke(n.Asset) ?? false);
                Visit(root, 0);
            }
        }
        if (cells.TryGetValue((Cell(eye.X), Cell(eye.Y)), out var candidates)) foreach (int root in candidates) Root(root);
        foreach (int root in largeRoots) Root(root);
        refined.Clear(); refined.UnionWith(nextRefined);
        // An explicit budgeted plan already reserves independent coverage. A missing unrelated
        // root must not hold up its near branches. Legacy unplanned callers remain coarse-first.
        var eligible = groups.Where(g => !coarsening && (!missingCoverage || desiredRefinements is not null) && (admitRefinement is null || admitRefinement(g))).ToArray();
        var preparedGroup = eligible.OrderBy(g => g.LowPriority).ThenBy(g => g.Parent == preparing ? 0 : 1).ThenBy(g => g.Priority).FirstOrDefault();
        preparing = preparedGroup?.Parent;
        if (preparedGroup is not null)
        {
            foreach (var key in preparedGroup.Required) Request(key, preparedGroup.Priority + 1, preparedGroup.LowPriority);
            // Additional groups keep the decoder fed between selection ticks; the merged admission check keeps
            // their combined cost (shared resources charged once) inside the same budget as a single group.
            var admitted = preparedGroup.Required.ToList();
            bool admittedLow = preparedGroup.LowPriority;
            int remaining = maxRefinementGroups - 1;
            foreach (var group in eligible.Where(g => g != preparedGroup).OrderBy(g => g.LowPriority).ThenBy(g => g.Priority))
            {
                if (remaining == 0) break;
                var merged = new WorldRefinement(group.Parent, admitted.Concat(group.Required).Distinct().ToArray(), group.Priority)
                    { LowPriority = admittedLow && group.LowPriority };
                if (admitRefinement is not null && !admitRefinement(merged)) continue;
                admitted = [.. merged.Required]; admittedLow = merged.LowPriority; remaining--;
                foreach (var key in group.Required) Request(key, group.Priority + 1, group.LowPriority);
            }
        }
        var cut = selected.AsReadOnly();
        var selection = new WorldSelection(visible is null ? cut : selected.Where(n => visible(n.Center, n.Radius)).ToArray(),
            requests.OrderBy(p => p.Value).Select(p => p.Key).ToArray()) { Coverage = cut, Refinement = preparedGroup };
        selectScratch = scratch;
        return selection;
    }
}
