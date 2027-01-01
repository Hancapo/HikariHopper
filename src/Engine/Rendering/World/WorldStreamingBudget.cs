
namespace HikariHopper.Rendering.World;

/// <summary>
/// What the world may keep in memory, and what each asset costs (RedFury's, copied): its estimates outlive an asset's
/// eviction, its decoded data doesn't. The streamer holds its lock around every call. The limit is fixed for now.
/// </summary>
internal sealed class WorldStreamingBudget(long limit)
{
    internal long Limit { get; } = limit;

    /// <summary>What the plan aims for: the limit, less room for what's coming in while the old goes.</summary>
    internal long Target => Math.Max(0, Limit - 256L * 1024 * 1024);

    private readonly Dictionary<WorldAssetKey, long> costs = [];
    private readonly HashSet<WorldAssetKey> pinned = [];
    private long pinnedBytes, replacementBytes;
    private readonly Dictionary<WorldAssetKey, WorldMemoryCost> footprints = [];
    private static readonly WorldMemoryCost UnknownCost = new(1024 * 1024);
    private readonly Dictionary<long, long> pinnedShared = [], extraShared = [];
    private readonly HashSet<WorldAssetKey> extraKeys = [];
    private long pinnedFootprintBytes;
    private long pinnedRevision = -1;

    internal long Revision { get; private set; }

    // For a snapshot, the revision of the budget it was copied from, and that budget.
    private long copiedRevision = -1;
    private WorldStreamingBudget? copiedFrom;

    // The streamer runs one plan at a time on this snapshot. Keep its scratch space between plans.
    private WorldCutCost? cut;

    /// <summary>
    /// The cut of the graph the budget allows from <paramref name="eye"/>, and whether it had to leave anything out.
    /// Run on a snapshot only: it reads nothing the loader changes.
    /// </summary>
    internal WorldPlan Plan(WorldLodGraph graph, System.Numerics.Vector3 eye, Func<WorldAssetKey, bool> unavailable,
        int? hour = null, IReadOnlySet<uint>? closed = null)
    {
        // Each asset's cost, kept as a running total over the cut while it's refined (RedFury's per-asset Plan): pricing
        // the whole cut at every step allocated most of what the world allocated while flying.
        return graph.Plan(eye, cut ??= new WorldCutCost(Cost), Target, unavailable, hour is { } h ? node => WorldTimeFilter.ActiveAt(node, h, closed) : null);
    }

    /// <summary>
    /// The costs alone, for planning in the background: it never reads the live loader's. Into <paramref name="reuse"/>
    /// when there's one no plan reads any more: a copy made for each plan, ten a second while the camera moves, was a
    /// fifth of what the world allocated then.
    /// </summary>
    internal WorldStreamingBudget Snapshot(WorldStreamingBudget? reuse = null)
    {
        // Copied already at this revision: the costs are as they were (they change only with it).
        if (reuse is not null && reuse.copiedRevision == Revision && reuse.copiedFrom == this)
            return reuse;
        WorldStreamingBudget snapshot = reuse ?? new WorldStreamingBudget(Limit);
        snapshot.copiedRevision = Revision;
        snapshot.copiedFrom = this;
        snapshot.replacementBytes = replacementBytes;
        snapshot.costs.Clear();
        snapshot.footprints.Clear();
        foreach (var pair in costs)
            snapshot.costs.Add(pair.Key, pair.Value);
        foreach (var pair in footprints)
            snapshot.footprints.Add(pair.Key, pair.Value);
        return snapshot;
    }

    internal void Observe(WorldAssetKey key, WorldMemoryCost footprint)
    {
        if (footprints.TryGetValue(key, out WorldMemoryCost? previous) && ReferenceEquals(previous, footprint))
            return;
        footprints[key] = footprint;
        Revision++;
        Observe(key, footprint.Bytes);
    }

    private WorldMemoryCost Cost(WorldAssetKey key) =>
        footprints.GetValueOrDefault(key) ?? (costs.TryGetValue(key, out long bytes) ? new WorldMemoryCost(bytes) : UnknownCost);

    internal void Observe(WorldAssetKey key, long bytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        long value = Math.Max(costs.GetValueOrDefault(key), bytes);
        if (!costs.TryGetValue(key, out long old) || old != value)
            Revision++;
        costs[key] = value;
        replacementBytes = Math.Max(replacementBytes, bytes);
    }

    /// <summary>Holds these assets' cost as taken: what's shown stays while more is admitted.</summary>
    internal void Pin(IEnumerable<WorldAssetKey> visible)
    {
        // Into the set there is, at each selection.
        pinned.Clear();
        pinned.UnionWith(visible);
        Repin();
    }

    // The pinned assets' cost, added up again.
    private void Repin()
    {
        pinnedBytes = pinned.Sum(k => costs.GetValueOrDefault(k));
        pinnedShared.Clear();
        pinnedFootprintBytes = 0;
        foreach (WorldAssetKey key in pinned)
        {
            WorldMemoryCost cost = Cost(key);
            pinnedFootprintBytes = checked(pinnedFootprintBytes + cost.OwnedBytes);
            foreach (WorldSharedMemory item in cost.Shared)
            {
                long previous = pinnedShared.GetValueOrDefault(item.Identity);
                if (item.Bytes > previous)
                {
                    pinnedFootprintBytes = checked(pinnedFootprintBytes + item.Bytes - previous);
                    pinnedShared[item.Identity] = item.Bytes;
                }
            }
        }
        pinnedRevision = Revision;
    }

    internal void Forget(WorldAssetKey key)
    {
        Revision++;
        costs.Remove(key);
        footprints.Remove(key);
        pinned.Remove(key);
        pinnedBytes = pinned.Sum(k => costs.GetValueOrDefault(k));
        replacementBytes = costs.Values.DefaultIfEmpty().Max();
        Repin();
    }

    /// <summary>Whether the assets a refinement needs fit beside the pinned ones.</summary>
    internal bool Allows(WorldRefinement group)
    {
        if (pinnedRevision != Revision)
            Repin();
        if (footprints.Count == 0)
            return pinnedBytes + group.Required.Where(k => !pinned.Contains(k)).Distinct().Sum(k => costs.GetValueOrDefault(k)) + replacementBytes <= Limit;
        long bytes = pinnedFootprintBytes;
        extraShared.Clear();
        extraKeys.Clear();
        foreach (WorldAssetKey key in group.Required)
        {
            if (pinned.Contains(key) || !extraKeys.Add(key))
                continue;
            WorldMemoryCost cost = Cost(key);
            bytes = checked(bytes + cost.OwnedBytes);
            foreach (WorldSharedMemory item in cost.Shared)
            {
                long previous = Math.Max(pinnedShared.GetValueOrDefault(item.Identity), extraShared.GetValueOrDefault(item.Identity));
                if (item.Bytes > previous)
                {
                    bytes = checked(bytes + item.Bytes - previous);
                    extraShared[item.Identity] = item.Bytes;
                }
            }
        }
        return bytes <= Limit - 1024 * 1024;
    }
}

/// <summary>
/// Assets the renderer turned away for want of room (RedFury's, copied): not asked for again until what's wanted, what's
/// protected or the budget changes.
/// </summary>
internal sealed class WorldDeferredRequests
{
    private readonly HashSet<WorldAssetKey> previousWanted = [], previousProtected = [];
    private readonly HashSet<WorldAssetKey> deferred = [];
    private long previousBudget;

    internal bool Contains(WorldAssetKey key) => deferred.Contains(key);

    internal void Add(WorldAssetKey key) => deferred.Add(key);

    internal void Update(IEnumerable<WorldAssetKey> wanted, IEnumerable<WorldAssetKey> protectedAssets, long budget = 0)
    {
        // The sets before are kept, and filled again only when they differ: this runs ten times a second.
        bool wantedChanged = !previousWanted.SetEquals(wanted), protectedChanged = !previousProtected.SetEquals(protectedAssets);
        if (previousBudget != budget || wantedChanged || protectedChanged)
            deferred.Clear();
        previousBudget = budget;
        if (wantedChanged)
        {
            previousWanted.Clear();
            previousWanted.UnionWith(wanted);
        }
        if (protectedChanged)
        {
            previousProtected.Clear();
            previousProtected.UnionWith(protectedAssets);
        }
    }
}
