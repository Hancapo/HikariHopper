using System.Numerics;
using HikariHopper.Core;
using HikariHopper.Rendering.Animation;
using HikariHopper.Rendering.World;

namespace HikariHopper.Rendering;

// The world's objects as their games animate them (Animation/VertexMotion.cs): an asset's vertices are written each frame
// it's in view, or casts into it, for every placement of it at once, as the games play one clip on them all by the clock;
// but where the game has each at a pace of its own, a farm's windmills, each near enough has vertices of its own.
internal sealed unsafe partial class ViewportRenderer
{
    // How many pixels tall a placement has to be for its shadow to be cast as it moves.
    private const float MovingShadowPixels = 12;

    // How many placements move at a pace of their own at once, and how many pixels tall one has to be to.
    private const int MotionCopies = 96;
    private const float MotionPixels = 12;

    // How long an asset's vertices are good for, in seconds: no screen shows more, and faster frames only cost more.
    private const double MotionGoodFor = 1 / 250d;

    // When they last moved.
    private double motionAt = double.NegativeInfinity;

    // Whether they move in this frame: known before they do, as the shadows are planned.
    private bool MotionDue => ObjectsMove && clothTime - motionAt >= MotionGoodFor;

    // Those in view, and those of them whose vertices are written this frame.
    private readonly List<WorldGpuAsset> assetsMoving = [], assetsDue = [];
    private int motionCopiesListed;
    private bool[] assetsMoved = [];

    // Round each placement in view whose bones move.
    private readonly List<(Vector3 Center, float Radius)> movingSpheres = [];

    /// <summary>Whether the world's objects move as their games animate them: for measuring what they cost.</summary>
    internal bool ObjectsMove { get; set; } = true;

    /// <summary>The assets whose placements in view are animated now.</summary>
    internal int WorldAssetsMoving => assetsMoving.Count;

    /// <summary>The placements with vertices of their own to move at their own pace, those just out of view among them.</summary>
    internal int WorldMotionCopies => worldCopies.Count(held => held.Copy.Drawn.Motion is not null);

    // What draws a placement of an object whose placements each move at a pace of their own; null for its asset, when it's
    // too far to tell, or there are as many as there can be.
    private WorldGpuAsset? MotionCopy(WorldGpuAsset asset, WorldLodNode node, int instance, float radius, float distance, bool casting)
    {
        WorldCopy? copy = asset.Copies!.GetValueOrDefault((node, instance));
        if (copy is not { Drawn.Listed: true } || !ObjectsMove)
        {
            float pixels = height * radius / (Math.Max(distance, .1f) * Camera.TanHalf);
            if (!ObjectsMove || pixels < MotionPixels || casting && distance > CastingReach(radius) || motionCopiesListed >= MotionCopies)
                return null;
            if (copy is null)
            {
                VertexMotion<WorldVertex> motion = asset.Motion!.Another();
                // By where what stands in for it from afar is, so that moves as it does. The game's own: a byte of the
                // distance from the world's middle, squared.
                Vector3 at = instance >= 0 ? node.Instances[instance].Center : (WorldRoot?.Invoke(node) ?? node).Center;
                var pace = asset.Varies!.Value.At((byte)(uint)at.LengthSquared() / 255f, asset.MovesFor);
                copy = new WorldCopy(NewCopy(asset, motion.Vertices, motion, pace));
                Keep(asset, node, instance, copy);
            }
            motionCopiesListed++;
        }
        return copy.Drawn;
    }

    // How far one that only casts into the view, seen by its shadow alone, is moved: not much farther than it's tall.
    private static float CastingReach(float radius) => 40 + 4 * radius;

    private bool InReach(WorldGpuAsset asset)
    {
        if (asset.Data.Count > 0 || asset.Whole is not null)
            return true;
        foreach (WorldLodNode node in asset.Slots.Keys)
            if (Vector3.Distance(node.Center, Camera.Eye) <= CastingReach(node.Radius))
                return true;
        return false;
    }

    private void MoveWorldAssets()
    {
        assetsMoving.Clear();
        assetsDue.Clear();
        movingSpheres.Clear();
        if (!ObjectsMove)
            return;
        foreach (WorldGpuAsset asset in listedAssets)
            if (asset is { Motion: not null, Vertices: not null } && InReach(asset))
                assetsMoving.Add(asset);
        if (assetsMoving.Count == 0)
            return;
        double time = clothTime;
        if (MotionDue)
            motionAt = time;
        foreach (WorldGpuAsset asset in assetsMoving)
            if (asset.PosedAt is not { } posed || motionAt == time && posed != time)
            {
                asset.PosedAt = time;
                assetsDue.Add(asset);
            }
        if (assetsMoved.Length < assetsDue.Count)
            assetsMoved = new bool[assetsDue.Count];
        // Several share the workers one each; a single one has them all.
        bool alone = assetsDue.Count > 1;
        if (assetsDue.Count > 0)
            QuietWait.For(assetsDue.Count, i =>
            {
                WorldGpuAsset asset = assetsDue[i];
                assetsMoved[i] = asset.Motion!.Pose(asset.MovesFor > 0 ? (float)((asset.Pace.Start + time * asset.Pace.Rate) % asset.MovesFor) : 0, time, alone);
            });
        for (int i = 0; i < assetsDue.Count; i++)
        {
            WorldGpuAsset asset = assetsDue[i];
            WorldSlice slice = asset.Vertices!.Value;
            if (assetsMoved[i])
                foreach (var (first, count) in asset.Motion!.Changed())
                    queue.WriteBuffer(slice.Buffer, slice.Offset + (ulong)first * WorldVertex.Size, (ReadOnlySpan<WorldVertex>)asset.Motion.Vertices.AsSpan(first, count));
        }
        foreach (var (_, (node, _), copy) in worldCopies)
            if (copy.Drawn is { Listed: true, MovesFor: > 0 })
                Cast(copy.Drawn, node);
        foreach (WorldGpuAsset asset in assetsMoving)
            if (asset is { MovesFor: > 0, Whole: null })
                foreach (WorldLodNode node in asset.Slots.Keys)
                    Cast(asset, node);

        void Cast(WorldGpuAsset asset, WorldLodNode node)
        {
            if (height * node.Radius > MovingShadowPixels * Camera.TanHalf * Vector3.Distance(node.Center, Camera.Eye))
                movingSpheres.Add((node.Center, node.Radius + asset.Spread));
        }
    }

    // Whether something that moves is drawn between two distances from the camera along its view: a cascade's slice.
    private bool MovesIn(Vector3 forward, float near, float far)
    {
        foreach (var (center, radius) in movingSpheres)
            if (Vector3.Dot(center - Camera.Eye, forward) is var distance && distance + radius > near && distance - radius < far)
                return true;
        return false;
    }

    // Whether something in a cascade moves, large enough in the view to see its shadow move.
    private bool Moving(ShadowCascade cascade, Vector3 eye)
    {
        foreach (var (center, radius) in movingSpheres)
            if (cascade.Intersects(center - eye, radius))
                return true;
        return false;
    }
}
