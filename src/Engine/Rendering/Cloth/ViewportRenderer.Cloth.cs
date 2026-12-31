using System.Numerics;
using HikariHopper.Core;
using HikariHopper.Gpu;
using HikariHopper.Rendering.Cloth;
using HikariHopper.Rendering.World;

namespace HikariHopper.Rendering;

// Cloths as they move (Cloth/ClothMotion.cs). The model viewer's is worked out each frame and its vertices written where
// the model's are. In a world every placement in view with one, near enough to be seen moving, is drawn on its own
// (World/ViewportRenderer.WorldCopies.cs), so each hangs by where it stands.
internal sealed unsafe partial class ViewportRenderer
{
    // How many placements move at once, and how many pixels tall one has to be to: smaller, it keeps its model's shape.
    private const int ClothCopies = 96;
    private const float ClothPixels = 12;

    // How far one that only casts into the view moves, in metres.
    private const float ClothShadowReach = 40;

    // How long a cloth just come into view has been in the wind for, in seconds, caught up over its first frames.
    private const float ClothBegun = 1.5f, ClothCaughtUp = .09f;

    // An asset's cloth: its vertices as its model has them, from its origin.
    private sealed class WorldCloth(ClothSheet sheet, WorldVertex[] vertices, Vector3 origin)
    {
        internal readonly ClothSheet Sheet = sheet;
        internal readonly WorldVertex[] Vertices = vertices;
        internal readonly Vector3 Origin = origin;
    }

    private sealed class WorldClothCopy(WorldCloth cloth, WorldGpuAsset drawn, bool sheltered) : WorldCopy(drawn)
    {
        internal readonly WorldCloth Cloth = cloth;
        internal readonly ClothMotion Motion = new(cloth.Sheet);

        // Whether it's in an interior, out of the wind.
        internal readonly bool Sheltered = sheltered;

        // Its place in its asset's storage, and how much of its beginning is still to catch up.
        internal uint Row;
        internal float Begun = ClothBegun;

        // The vertices of its cloth as they are this frame, and whether they changed.
        internal readonly WorldVertex[][] Written = [.. cloth.Sheet.Surfaces.Select(surface => new WorldVertex[surface.Follows.Length])];
        internal bool Changed;
    }

    private readonly List<WorldClothCopy> clothsMoving = [];
    private int clothCopiesListed;

    // The cloths' clock and the animations', in seconds: the frames', so nothing moves in a picture drawn on its own.
    private double clothTime;

    private ClothMotion? modelCloth;
    private DrawableScene? modelClothScene;
    private SurfaceVertex[][] modelClothVertices = [];
    private Vector2 modelWind;

    /// <summary>The wind the world's cloths move in, in metres a second across its ground.</summary>
    internal Vector2 WorldWind { get; set; } = ClothWind.Heading * ClothWind.Breeze;

    /// <summary>Whether the world's cloths move: for measuring what they cost.</summary>
    internal bool ClothsMove { get; set; } = true;

    /// <summary>The placements whose cloth moves on its own now.</summary>
    internal int WorldClothsMoving => clothsMoving.Count;

    /// <summary>The placements with vertices of their own for their cloth, those just out of view among them.</summary>
    internal int WorldClothCopies => worldCopies.Count(held => held.Copy is WorldClothCopy);

    /// <summary>The model's cloth as it hangs now; none for a model without one that moves.</summary>
    internal ClothMotion? ModelCloth => modelCloth;

    /// <summary>Whether vertices of the model shown aren't where its scene has them: its cloth's, or those its clip moves.</summary>
    internal bool ModelMoves => modelCloth is not null || modelMotion is not null;

    /// <summary>Where a vertex of the model shown is, its cloth as it hangs now and its bones where its clip has them, from the scene's origin.</summary>
    internal Vector3 ModelVertex(int vertex)
    {
        if (modelCloth is { Posed: true } && modelClothScene?.Cloth is { } sheet)
            for (int s = 0; s < sheet.Surfaces.Count; s++)
                if (vertex - sheet.Surfaces[s].FirstVertex is var at and >= 0 && at < modelClothVertices[s].Length)
                    return modelClothVertices[s][at].Position;
        return modelMotion?.Vertices[vertex].Position ?? modelClothScene?.Vertices[vertex].Position ?? default;
    }

    private void ShowModelCloth(DrawableScene? drawable)
    {
        (modelCloth, modelClothScene, modelClothVertices) = (null, null, []);
        if (drawable?.Cloth is not { Moves: true } sheet)
            return;
        (modelCloth, modelClothScene) = (new ClothMotion(sheet), drawable);
        modelClothVertices = [.. sheet.Surfaces.Select(surface => new SurfaceVertex[surface.Follows.Length])];
        // A breeze from its pole's side: the flag streams where its model has it. Less of one for what covers the model.
        modelWind = (sheet.Leeward is var leeward && leeward != default ? leeward : ClothWind.Heading) * (ClothWind.Breeze * (sheet.Covers ? .6f : 1));
    }

    private void MoveModelCloth()
    {
        clothTime += Math.Max(0, FrameSeconds);
        if (modelCloth is null || modelClothScene is not { Cloth: { } sheet } scene || FrameSeconds <= 0
            || !modelCloth.Advance(FrameSeconds, clothTime, Matrix4x4.CreateTranslation(scene.Origin), new ClothWind(modelWind)))
            return;
        for (int s = 0; s < sheet.Surfaces.Count; s++)
        {
            ClothSurface surface = sheet.Surfaces[s];
            SurfaceVertex[] into = modelClothVertices[s];
            for (int i = 0; i < into.Length; i++)
            {
                modelCloth.Pose(surface.Follows[i], out Vector3 position, out Vector3 normal, out Vector3 tangent);
                ref readonly SurfaceVertex vertex = ref scene.Vertices[surface.FirstVertex + i];
                into[i] = vertex with { Position = position, Normal = normal, Tangent = new Vector4(tangent, vertex.Tangent.W) };
            }
            queue.WriteBuffer(surfaceVertices!, (ulong)surface.FirstVertex * SurfaceVertex.Size, (ReadOnlySpan<SurfaceVertex>)into);
        }
    }

    // What draws a placement with a cloth in view: its own, or null for its asset, when it's too far to see moving, or
    // there are as many as there can be. The view's come nearest first, then what only casts into it.
    private WorldGpuAsset? ClothCopy(WorldGpuAsset asset, WorldLodNode node, int instance, uint row, float radius, float distance, bool casting)
    {
        WorldCloth cloth = asset.Cloth!;
        var copy = asset.Copies!.GetValueOrDefault((node, instance)) as WorldClothCopy;
        if (copy is not { Drawn.Listed: true } || !ClothsMove)
        {
            float pixels = height * radius / (Math.Max(distance, .1f) * Camera.TanHalf);
            if (!ClothsMove || pixels < ClothPixels || casting && distance > ClothShadowReach || clothCopiesListed >= ClothCopies)
                return null;
            if (copy is null)
            {
                copy = new WorldClothCopy(cloth, NewCopy(asset, cloth.Vertices), worldCull.Ambient?.Invoke(node) is not null);
                Keep(asset, node, instance, copy);
            }
            clothCopiesListed++;
        }
        copy.Row = row;
        return copy.Drawn;
    }

    // The cloths of the placements in view, or casting into it, moved on by the frame, each on its own worker.
    private void MoveWorldCloths()
    {
        clothsMoving.Clear();
        foreach (var (_, _, held) in worldCopies)
            if (held is WorldClothCopy { Drawn.Listed: true } listed)
                clothsMoving.Add(listed);
        float seconds = FrameSeconds;
        if (clothsMoving.Count == 0 || seconds <= 0)
            return;
        double time = clothTime;
        var wind = new ClothWind(WorldWind);
        QuietWait.For(clothsMoving.Count, i =>
        {
            WorldClothCopy copy = clothsMoving[i];
            WorldCloth cloth = copy.Cloth;
            float more = Math.Clamp(Math.Min(copy.Begun, ClothCaughtUp - seconds), 0, ClothCaughtUp);
            copy.Begun -= more;
            Matrix4x4 placement = Matrix4x4.CreateTranslation(cloth.Origin) * copy.Drawn.Sources.Matrices[copy.Row * 2];
            copy.Changed = copy.Motion.Advance(seconds + more, time, placement, copy.Sheltered ? default : wind);
            if (!copy.Changed)
                return;
            for (int s = 0; s < copy.Written.Length; s++)
            {
                ClothSurface surface = cloth.Sheet.Surfaces[s];
                WorldVertex[] into = copy.Written[s];
                for (int v = 0; v < into.Length; v++)
                {
                    copy.Motion.Pose(surface.Follows[v], out Vector3 position, out Vector3 normal, out Vector3 tangent);
                    into[v] = cloth.Vertices[surface.FirstVertex + v].Moved(position + cloth.Origin, normal, tangent);
                }
            }
        });
        foreach (WorldClothCopy copy in clothsMoving)
            if (copy.Changed)
                for (int s = 0; s < copy.Written.Length; s++)
                    queue.WriteBuffer(copy.Drawn.Vertices!.Value.Buffer,
                        copy.Drawn.Vertices.Value.Offset + (ulong)copy.Cloth.Sheet.Surfaces[s].FirstVertex * WorldVertex.Size, (ReadOnlySpan<WorldVertex>)copy.Written[s]);
    }
}
