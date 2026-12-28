using System.Numerics;
using HikariHopper.Rendering.World;

namespace HikariHopper.Rendering;

// Placements moved in the session: where each stands now, in place of its map's transform. A move rewrites the
// placement's rows in its asset's storage where they are, and its node's culling spheres; nothing is written to the
// game's files or the world's cache.
internal sealed unsafe partial class ViewportRenderer
{
    private readonly Dictionary<(WorldEntityId Id, int Instance), Matrix4x4> worldMoves = [];

    // The same moves by what's placed and where it stood: a placement two maps both hold (a DLC's copy of a map shown
    // with the map, as GTA V's heist maps are), drawn twice in one spot, moves as one, wherever its copies stream in.
    private readonly Dictionary<(uint Asset, uint Member, Vector3 At), Matrix4x4> worldTwinMoves = [];

    // The spheres of the nodes moved since the last frame, where they were and where they are: the shadow cascades they
    // touch are cast again in the next frame, not in their turn, or a placement dragged through one would be shadowed
    // by itself where it stood (FitWorldShadows).
    private readonly List<(Vector3 Center, float Radius)> worldMovedSpheres = [];

    // The assets placements were moved of, so the rest of the world is known at once not to have moved.
    private readonly HashSet<uint> worldMovedAssets = [];

    /// <summary>Changes each time a placement is moved, or put back.</summary>
    internal long WorldMovesRevision { get; private set; }

    /// <summary>The placements moved in the session, by entity and instance (-1 for one without), and where each stands now.</summary>
    internal IReadOnlyDictionary<(WorldEntityId Id, int Instance), Matrix4x4> WorldMoves => worldMoves;

    /// <summary>
    /// Moves a placement (a node, and which of its instances, -1 for none) to a transform, or with none back to its map's;
    /// with it any copy of it another map places at the same spot, unless it's one the user placed. Shown from the next frame: their rows in their
    /// assets' storage, their culling and shadows, and the outline when it's the one picked.
    /// </summary>
    public void MoveWorldPlacement(WorldLodNode node, int instance, Matrix4x4? transform) => MoveWorldPlacements([(node, instance, transform)]);

    /// <summary>Moves placements as <see cref="MoveWorldPlacement"/> does each, in one go through the world.</summary>
    public void MoveWorldPlacements(IReadOnlyCollection<(WorldLodNode Node, int Instance, Matrix4x4? To)> moves)
    {
        var nodes = new HashSet<WorldLodNode>(ReferenceEqualityComparer.Instance);
        var assets = new HashSet<uint>();
        var twins = new HashSet<(uint Asset, uint Member, Vector3 At)>();
        foreach (var (node, instance, to) in moves)
        {
            nodes.Add(node);
            assets.Add(node.Asset.Hash);
            worldMovedAssets.Add(node.Asset.Hash);
            Matrix4x4 original = Original(node, instance);
            MarkMoved(node, original, MoveOf(node, instance, original) ?? original);
            MarkMoved(node, original, to ?? original);
            var twin = TwinKey(node.Asset, original);
            if (!node.Placed)
                twins.Add(twin);
            if (to is { } moved)
            {
                worldMoves[(node.Id, instance)] = moved;
                if (!node.Placed)
                    worldTwinMoves[twin] = moved;
            }
            else
            {
                worldMoves.Remove((node.Id, instance));
                if (!node.Placed)
                    worldTwinMoves.Remove(twin);
            }
        }
        WorldMovesRevision++;
        worldCull.Moves = worldMoves.Count > 0 || worldTwinMoves.Count > 0 ? MoveOf : null;
        PrepareAgain(nodes, assets, twins);
        for (int i = 0; i < worldPicks.Length; i++)
            if (nodes.Contains(worldPicks[i].Node))
                worldPicks[i] = worldPicks[i] with { Transform = WorldTransformOf(worldPicks[i].Node, worldPicks[i].Instance) };
    }

    /// <summary>Takes what's told of placements as they're prepared, their light and look, again (<see cref="WorldAmbientScale"/>, <see cref="WorldLook"/>).</summary>
    public void RefreshWorldPlacements(IReadOnlyCollection<WorldLodNode> nodes)
    {
        if (nodes.Count > 0)
            PrepareAgain(new(nodes, ReferenceEqualityComparer.Instance), [.. nodes.Select(node => node.Asset.Hash)], []);
    }

    // Prepares nodes of these assets again where they are, and the covered ones that are twins of one.
    private void PrepareAgain(HashSet<WorldLodNode> nodes, HashSet<uint> assets, HashSet<(uint Asset, uint Member, Vector3 At)> twins)
    {
        // The nodes, and the covered nodes placing the same things at the same spots, prepared again where they are now.
        WorldCullSet set = worldCull;
        for (int n = 0; n < set.Nodes.Length; n++)
        {
            WorldLodNode covered = set.Nodes[n];
            if (!assets.Contains(covered.Asset.Hash) || !nodes.Contains(covered) && (covered.Placed || !Places(covered, twins)))
                continue;
            worldMovedSpheres.Add((set.Center[n], set.Radius[n]));
            WorldCullSet.PreparedNode block = set.Move(n);
            worldMovedSpheres.Add((set.Center[n], set.Radius[n]));
            if (worldAssets.TryGetValue(covered.Asset, out WorldGpuAsset? asset) && asset.Slots.TryGetValue(covered, out WorldSourceSlot slot)
                && asset.SourceInstances is { } storage)
            {
                int count = Math.Min(slot.Count, block.Count);
                for (int i = 0; i < count; i++)
                    asset.Sources.Set(slot.First + i, block.World[i], WithWorldFade(block.Normal[i], covered));
                queue.WriteBuffer(storage.Buffer, storage.Offset + (ulong)slot.First * 128,
                    (ReadOnlySpan<Matrix4x4>)asset.Sources.Matrices.AsSpan(slot.First * 2, count * 2));
            }
        }
        worldCastersRevision++;
        worldVisibilityDirty = true;
    }

    /// <summary>Where a placement stands now: where the session moved it, or its map's transform.</summary>
    internal Matrix4x4 WorldTransformOf(WorldLodNode node, int instance)
    {
        Matrix4x4 original = Original(node, instance);
        return MoveOf(node, instance, original) ?? original;
    }

    /// <summary>A node standing where the session moved it, or its instances; null for one it moved nothing of.</summary>
    internal WorldLodNode? WorldMovedNode(WorldLodNode node)
    {
        if (!worldMovedAssets.Contains(node.Asset.Hash))
            return null;
        if (node.Instances.Count == 0)
            return MoveOf(node, -1, node.Transform) is { } at ? node with { Transform = at } : null;
        WorldInstance[]? instances = null;
        for (int i = 0; i < node.Instances.Count; i++)
            if (MoveOf(node, i, node.Instances[i].Transform) is { } at)
                (instances ??= [.. node.Instances])[i] = new WorldInstance(new(new(at.M11, at.M21, at.M31, at.M41), new(at.M12, at.M22, at.M32, at.M42), new(at.M13, at.M23, at.M33, at.M43)),
                    node.Instances[i].Center, node.Instances[i].Radius);
        return instances is null ? null : node with { Instances = instances };
    }

    // Where the session moved a placement, by its entity, or by what it places and where (a copy in another map).
    private Matrix4x4? MoveOf(WorldLodNode node, int instance, Matrix4x4 original) =>
        worldMoves.TryGetValue((node.Id, instance), out Matrix4x4 moved) || !node.Placed && worldTwinMoves.TryGetValue(TwinKey(node.Asset, original), out moved)
            ? moved : null;

    // Whether a node places something at the spot of one of these twin keys.
    private static bool Places(WorldLodNode node, HashSet<(uint Asset, uint Member, Vector3 At)> twins)
    {
        if (node.Instances.Count == 0)
            return twins.Contains(TwinKey(node.Asset, node.Transform));
        for (int i = 0; i < node.Instances.Count; i++)
            if (twins.Contains(TwinKey(node.Asset, node.Instances[i].Transform)))
                return true;
        return false;
    }

    // What's placed and where, to the centimetre.
    private static (uint Asset, uint Member, Vector3 At) TwinKey(WorldAssetKey asset, Matrix4x4 original)
    {
        Vector3 at = original.Translation;
        return (asset.Hash, asset.Member, new Vector3(MathF.Round(at.X * 100), MathF.Round(at.Y * 100), MathF.Round(at.Z * 100)));
    }

    private static Matrix4x4 Original(WorldLodNode node, int instance) => instance >= 0 ? node.Instances[instance].Transform : node.Transform;
}
