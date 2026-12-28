using System.Numerics;
using System.Runtime.InteropServices;
using HikariHopper.Rendering.World;
using VectorMath = CommonFury.Numerics.VectorMath;
using HikariHopper.Rendering;

namespace HikariHopper.Games.Gta5.Rendering;

/// <summary>
/// The LOD lights a frame draws (GtaLodLightSelection): of those in view, in the order chosen, up to the game's
/// caps (6144, of them 512 points and 384 capsules), less those whose model's light the frame draws (as the game hides
/// a LOD light whose high-detail light it added to the scene: here matched by where it is). Each in the clusters it
/// reaches: the screen in 64 by 36 tiles, each cut along the view into 20 slices, the first to 2 m and the rest each
/// further by the same factor to 12 km; the light's sphere within a slice projected for its tiles there. As a list of
/// each cluster's lights (their start and count in the first words, the lights' places after), so a pixel loops only
/// over those near it in depth too: the game draws them as volumes, which cost only the pixels inside them.
/// </summary>
internal sealed class GtaLodLightFrame
{
    internal const int Capacity = GtaLodLightSelection.Capacity, Columns = 64, Rows = 36, Slices = 20,
        Clusters = Columns * Rows * Slices, IndexCapacity = 1 << 19,
        LightBytes = Capacity * LocalLightFrame.Bytes, TileWords = Clusters * 2 + IndexCapacity, TileBytes = TileWords * 4;

    /// <summary>The first slice's far depth, and the last's (Gta5/lighting.hlsl's lod_light_cluster has both).</summary>
    internal const float FirstSlice = 2, LastSlice = 12000;

    private static readonly LightClusters Shape = new(Columns, Rows, Slices, FirstSlice, LastSlice, 0, 0);

    private readonly byte[] lightData = new byte[LightBytes];
    private readonly LightClusters clusters = new(Columns, Rows, Slices, FirstSlice, LastSlice, IndexCapacity, Capacity);
    private readonly HashSet<(int, int, int)> taken = [];

    internal int Count { get; private set; }

    /// <summary>How many places in the clusters' lists the frame's lights asked for.</summary>
    internal long Wanted => clusters.Wanted;

    /// <summary>How many of the lights' places in the clusters' lists the frame used (at most <see cref="IndexCapacity"/>).</summary>
    internal int IndexCount => clusters.IndexCount;

    internal ReadOnlySpan<byte> LightData => lightData;

    internal ReadOnlySpan<uint> TileData => clusters.TileData;

    /// <summary>The slice a depth along the view falls in.</summary>
    internal static int Slice(double depth) => Shape.Slice(depth);

    /// <summary>
    /// The lights in view for a camera at <paramref name="eye"/>, relative to <paramref name="relativeTo"/>, but those
    /// where one of <paramref name="drawn"/> (the frame's local lights) is.
    /// </summary>
    internal void Update(IReadOnlyList<LocalLight> lights, Vector3 eye, Vector3 forward, float near, float tanHalf, float aspect, Vector3 relativeTo,
        ReadOnlySpan<LocalLight> drawn = default)
    {
        Count = 0;
        taken.Clear();
        // Round them, the box past which no LOD light is where one of them is: most are, so few are looked up.
        Vector3 takenMin = new(float.MaxValue), takenMax = new(float.MinValue), margin = new(2 * GtaCoronas.SameLight);
        foreach (LocalLight light in drawn)
        {
            taken.Add(GtaCoronas.SameLightKey(light.Position));
            takenMin = Vector3.Min(takenMin, light.Position - margin);
            takenMax = Vector3.Max(takenMax, light.Position + margin);
        }
        clusters.Begin(tanHalf, aspect);
        int points = 0, capsules = 0;
        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitZ)), up = Vector3.Cross(right, forward);
        Span<float> data = MemoryMarshal.Cast<byte, float>(lightData.AsSpan());
        foreach (LocalLight light in lights)
        {
            if (Count == Capacity)
                break;
            if (light.Type == LocalLightType.Point && points == GtaLodLightSelection.PointCapacity
                || light.Type == LocalLightType.Capsule && capsules == GtaLodLightSelection.CapsuleCapacity)
                continue;
            if (light.Radius <= 0 || light.Intensity <= 0 || light.Colour == Vector3.Zero || !VectorMath.IsFinite(light.Position - eye)
                || !LocalLightFrame.Project(light, eye, forward, right, up, near, tanHalf, aspect, out _, out _)
                || Vector3.Clamp(light.Position, takenMin, takenMax) == light.Position && GtaCoronas.IsSceneLight(taken, light.Position))
                continue;
            if (light.Type == LocalLightType.Point)
                points++;
            else if (light.Type == LocalLightType.Capsule)
                capsules++;
            LocalLightFrame.Write(light, relativeTo, data.Slice(Count * LocalLightFrame.Floats, LocalLightFrame.Floats));
            clusters.Add(light, eye, forward, right, up, near);
            Count++;
        }
        clusters.Finish(near);
    }
}
