using System.Collections.Immutable;

namespace HikariHopper.Rendering.World;

/// <summary>Memory shared by several assets, identified by its storage allocation rather than a name hash.</summary>
internal readonly record struct WorldSharedMemory(long Identity, long Bytes);

/// <summary>Geometry cost and shared storage charges for one asset.</summary>
internal sealed class WorldMemoryCost
{
    /// <summary>Bytes unique to one asset, including its conservative CPU/GPU geometry charge.</summary>
    public long OwnedBytes { get; }
    public ImmutableArray<WorldSharedMemory> Shared { get; }

    internal long Bytes
    {
        get
        {
            long total = OwnedBytes;
            foreach (WorldSharedMemory item in Shared)
                total = checked(total + item.Bytes);
            return total;
        }
    }

    /// <summary>Copies a nonnegative footprint, rejecting inconsistent identities.</summary>
    public WorldMemoryCost(long ownedBytes, IEnumerable<WorldSharedMemory>? shared = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(ownedBytes);
        OwnedBytes = ownedBytes;
        Shared = shared?.ToImmutableArray() ?? [];
        if (!Shared.IsEmpty && (Shared.Any(e => e.Identity <= 0 || e.Bytes < 0) || Shared.Select(e => e.Identity).Distinct().Count() != Shared.Length))
            throw new ArgumentException("Invalid shared memory identities or sizes.", nameof(shared));
    }
    /// <summary>Counts each shared allocation once and private storage once per supplied footprint.</summary>
    public static long Total(IEnumerable<WorldMemoryCost> costs)
    {
        long total = 0; var shared = new Dictionary<long, long>();
        foreach (var cost in costs)
        {
            total = checked(total + cost.OwnedBytes);
            foreach (var item in cost.Shared)
            {
                long previous = shared.GetValueOrDefault(item.Identity);
                if (item.Bytes > previous) { total = checked(total + item.Bytes - previous); shared[item.Identity] = item.Bytes; }
            }
        }
        return total;
    }
}
