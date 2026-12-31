using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CommonFury;

namespace HikariHopper.Rendering.World;

// Running WorldMemoryCost.Total over a multiset of assets, updated per reference instead of re-totalled.
// An asset's owned bytes count while any reference remains; a shared identity counts once at the largest size
// reported since it was last unreferenced, so mismatched sizes for one identity can only over-estimate.
// Each asset is priced once per accumulator. Rollback restores the state of the last Commit exactly.
internal sealed class WorldCutCost(Func<WorldAssetKey, WorldMemoryCost> cost)
{
    private struct AssetEntry { public int Count; public WorldMemoryCost Cost; }
    private struct SharedEntry { public int Count; public long Bytes; }
    private readonly Dictionary<WorldAssetKey, AssetEntry> assets = [];
    private readonly Dictionary<long, SharedEntry> shared = [];
    private readonly List<(WorldAssetKey Key, int Delta)> assetLog = [];
    private readonly List<(long Identity, SharedEntry Previous)> sharedLog = [];
    private long committed;
    internal long Bytes { get; private set; }
    internal IEnumerable<WorldAssetKey> Assets => assets.Where(p => p.Value.Count > 0).Select(p => p.Key);

    internal void Reset()
    {
        assets.Clear();
        shared.Clear();
        assetLog.Clear();
        sharedLog.Clear();
        Bytes = committed = 0;
    }

    internal void Add(WorldAssetKey key)
    {
        ref var asset = ref CollectionsMarshal.GetValueRefOrNullRef(assets, key);
        if (Unsafe.IsNullRef(ref asset))
        {
            var price = cost(key) ?? throw new InvalidOperationException("The asset cost callback returned null.");
            assets.Add(key, new() { Cost = price });
            asset = ref CollectionsMarshal.GetValueRefOrNullRef(assets, key);
        }
        assetLog.Add((key, 1));
        if (asset.Count++ > 0) return;
        Bytes = checked(Bytes + asset.Cost.OwnedBytes);
        var items = asset.Cost.Shared;
        for (int i = 0; i < items.Length; i++)
        {
            var item = items[i];
            ref var entry = ref CollectionsMarshal.GetValueRefOrAddDefault(shared, item.Identity, out _);
            sharedLog.Add((item.Identity, entry));
            if (entry.Count++ == 0) { Bytes = checked(Bytes + item.Bytes); entry.Bytes = item.Bytes; }
            else if (item.Bytes > entry.Bytes) { Bytes = checked(Bytes + item.Bytes - entry.Bytes); entry.Bytes = item.Bytes; }
        }
    }

    internal void Remove(WorldAssetKey key)
    {
        ref var asset = ref CollectionsMarshal.GetValueRefOrNullRef(assets, key);
        if (Unsafe.IsNullRef(ref asset) || asset.Count == 0) throw new InvalidOperationException("The asset is not referenced.");
        assetLog.Add((key, -1));
        if (--asset.Count > 0) return;
        Bytes -= asset.Cost.OwnedBytes;
        var items = asset.Cost.Shared;
        for (int i = 0; i < items.Length; i++)
        {
            ref var entry = ref CollectionsMarshal.GetValueRefOrNullRef(shared, items[i].Identity);
            sharedLog.Add((items[i].Identity, entry));
            if (--entry.Count == 0) { Bytes -= entry.Bytes; entry.Bytes = 0; }
        }
    }

    internal void Commit() { committed = Bytes; assetLog.Clear(); sharedLog.Clear(); }

    internal void Rollback()
    {
        for (int i = assetLog.Count - 1; i >= 0; i--) CollectionsMarshal.GetValueRefOrNullRef(assets, assetLog[i].Key).Count -= assetLog[i].Delta;
        for (int i = sharedLog.Count - 1; i >= 0; i--) shared[sharedLog[i].Identity] = sharedLog[i].Previous;
        Bytes = committed; assetLog.Clear(); sharedLog.Clear();
    }
}
