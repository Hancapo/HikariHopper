using System.Runtime.CompilerServices;
using HikariHopper.Gpu;
using HikariHopper.Rendering.Animation;
using HikariHopper.Rendering.World;

namespace HikariHopper.Rendering;

// Placements drawn on their own, each with vertices of its own, as another asset with the rest of its asset's
// (WorldGpuAsset.Whole), so every pass draws it as it does any other: those with a cloth, which hangs by where it stands
// (Cloth/ViewportRenderer.Cloth.cs), and those of an object the game animates each at a pace of its own
// (Animation/ViewportRenderer.WorldMotion.cs).
internal sealed unsafe partial class ViewportRenderer
{
    // How long one out of sight is kept, in seconds.
    private const double CopyKept = 4;

    private class WorldCopy(WorldGpuAsset drawn)
    {
        internal readonly WorldGpuAsset Drawn = drawn;

        // When it was last in view.
        internal double Seen;
    }

    private sealed class SamePlacement : IEqualityComparer<(WorldLodNode Node, int Instance)>
    {
        internal static readonly SamePlacement Instance = new();

        public bool Equals((WorldLodNode Node, int Instance) a, (WorldLodNode Node, int Instance) b) =>
            ReferenceEquals(a.Node, b.Node) && a.Instance == b.Instance;

        public int GetHashCode((WorldLodNode Node, int Instance) key) => HashCode.Combine(RuntimeHelpers.GetHashCode(key.Node), key.Instance);
    }

    // The buffers of their vertices, which are written each frame: apart from the assets', which are moved about to give
    // their room back.
    private WorldBufferPages? worldCopyPages;

    private readonly List<(WorldGpuAsset Asset, (WorldLodNode, int) Key, WorldCopy Copy)> worldCopies = [];

    // What draws a placement in view: a copy of its own for one that has one, or can; else its asset.
    private WorldGpuAsset Copied(WorldGpuAsset asset, WorldLodNode node, int instance, uint row, float radius, float distance, bool casting) =>
        (asset.Cloth is not null ? ClothCopy(asset, node, instance, row, radius, distance, casting) : MotionCopy(asset, node, instance, radius, distance, casting)) ?? asset;

    // An asset for one placement of another, with the vertices given: one place in the view's list, and one in each cascade's.
    private WorldGpuAsset NewCopy(WorldGpuAsset asset, WorldVertex[] rest, VertexMotion<WorldVertex>? motion = null, (float Rate, float Start)? pace = null)
    {
        worldCopyPages ??= new(device, BufferUsage.Vertex | BufferUsage.CopyDst, WorldPageBytes);
        WorldSlice vertices = worldCopyPages.Allocate((ulong)rest.Length * WorldVertex.Size);
        queue.WriteBuffer(vertices.Buffer, vertices.Offset, (ReadOnlySpan<WorldVertex>)rest);
        return new WorldGpuAsset(asset)
        {
            Vertices = vertices,
            Motion = motion,
            MovesFor = motion is null ? 0 : asset.MovesFor,
            Spread = asset.Spread,
            Pace = pace ?? (1, 0),
            Capacity = 1,
            ShadowCapacity = WorldShadowCascades.Count,
            Instances = worldCopyPages.Allocate(sizeof(uint)),
            ShadowInstances = worldCopyPages.Allocate(WorldShadowCascades.Count * sizeof(uint)),
        };
    }

    private void Keep(WorldGpuAsset asset, WorldLodNode node, int instance, WorldCopy copy)
    {
        asset.Copies!.Add((node, instance), copy);
        worldCopies.Add((asset, (node, instance), copy));
    }

    // Those out of sight for a while are let go.
    private void ForgetUnseenCopies()
    {
        for (int i = worldCopies.Count - 1; i >= 0; i--)
        {
            var (asset, key, copy) = worldCopies[i];
            if (copy.Drawn.Listed)
                copy.Seen = clothTime;
            else if (clothTime - copy.Seen > CopyKept)
            {
                asset.Copies!.Remove(key);
                FreeCopy(copy);
                worldCopies.RemoveAt(i);
            }
        }
    }

    // An asset's placements drawn on their own go with it.
    private void ForgetCopies(WorldGpuAsset asset)
    {
        if (asset.Copies is not { Count: > 0 } copies)
            return;
        foreach (WorldCopy copy in copies.Values)
        {
            listedAssets.Remove(copy.Drawn);
            clothsMoving.RemoveAll(cloth => ReferenceEquals(cloth, copy));
            FreeCopy(copy);
        }
        worldCopies.RemoveAll(held => ReferenceEquals(held.Asset, asset));
        copies.Clear();
    }

    private void FreeCopy(WorldCopy copy)
    {
        FreeSlice(worldCopyPages!, copy.Drawn.Vertices);
        FreeSlice(worldCopyPages!, copy.Drawn.Instances);
        FreeSlice(worldCopyPages!, copy.Drawn.ShadowInstances);
    }
}
