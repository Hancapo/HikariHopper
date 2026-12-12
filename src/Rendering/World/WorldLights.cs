using System.Numerics;
using System.Runtime.InteropServices;
using HikariHopper.Textures;
using RedFury.World;
using TransformMath = CommonFury.Numerics.TransformMath;
using VectorMath = CommonFury.Numerics.VectorMath;

namespace HikariHopper.Rendering.World;

/// <summary>The local lights' shapes.</summary>
internal enum LocalLightType
{
    Point,
    Spot,
    /// <summary>A segment of light (GTA V's capsule lights): its middle at the position, along the direction.</summary>
    Capsule,
}

/// <summary>How a light is drawn beyond its shape, as Scene/light.wgsl reads its flags (GTA V's rules, DrawableLightRules).</summary>
internal static class LocalLightFlags
{
    /// <summary>It lights only what's inside an interior, or only what's outside.</summary>
    public const uint InteriorOnly = 1, ExteriorOnly = 2;

    /// <summary>No specular highlight.</summary>
    public const uint NoSpecular = 4;

    /// <summary>Not on see-through surfaces (the forward glass).</summary>
    public const uint NoAlpha = 8;

    /// <summary>Its colour times the directional light's (the sun's or the moon's).</summary>
    public const uint FromSun = 16;
}

/// <summary>
/// A finite light without a shadow, in the world's Z-up coordinates (RedFury's LocalLight, copied): distances in the
/// geometry's units.
/// </summary>
internal readonly record struct LocalLight
{
    public LocalLightType Type { get; }

    public Vector3 Position { get; }

    /// <summary>A linear RGB multiplier, never negative.</summary>
    public Vector3 Colour { get; }

    /// <summary>Its peak direct irradiance, before its falloff and cone.</summary>
    public float Intensity { get; }

    /// <summary>How far it reaches, in world units.</summary>
    public float Radius { get; }

    /// <summary>Into its cone, normalised, for a spot; zero for a point light.</summary>
    public Vector3 Direction { get; }

    /// <summary>The cosine of the spot's inner half-angle, where its cone reaches full strength.</summary>
    public float InnerCos { get; }

    /// <summary>The cosine of its outer half-angle, where the cone reaches nothing.</summary>
    public float OuterCos { get; }

    /// <summary>The exponent max(1 - distance / radius, 0) is raised to.</summary>
    public float FalloffExponent { get; }

    /// <summary>A capsule's length along its direction; nought for the others.</summary>
    public float Extent { get; }

    /// <summary>How it's drawn beyond its shape (<see cref="LocalLightFlags"/>); none by default.</summary>
    public uint Flags { get; init; }

    /// <summary>The hours it's on, a bit each (GTA V's, <see cref="TimeFade"/>); every hour by default.</summary>
    public uint TimeFlags { get; init; } = (1u << 24) - 1;

    /// <summary>How far off it fades out, over its last 10 m, in metres; nought for never.</summary>
    public float FadeDistance { get; init; }

    /// <summary>How far off its specular fades out, over its last 10 m, in metres; nought for never.</summary>
    public float SpecularFadeDistance { get; init; }

    /// <summary>A plane, in the world, it lights only the front of (its normal and offset); none at zero.</summary>
    public Vector4 CullPlane { get; init; }

    /// <summary>How it flashes (GTA V's flashiness, <see cref="LightFlash"/>); steady by default.</summary>
    public byte Flashiness { get; init; }

    /// <summary>The texture it projects across its light (GTA V's); none by default.</summary>
    public DictionaryTexture? ProjectedTexture { get; init; }

    /// <summary>The way up its projected texture, a unit across <see cref="Direction"/>; none without one.</summary>
    public Vector3 Tangent { get; init; }

    /// <summary>
    /// How much of the light the hours <paramref name="hours"/> (0 to 24, fractional) show: on or off by its hour's bit,
    /// ramping over the last minute before an hour where it changes.
    /// </summary>
    public static float TimeFade(uint timeFlags, float hours)
    {
        float wrapped = hours - MathF.Floor(hours / 24) * 24;
        int hour = Math.Min((int)wrapped, 23);
        int next = (hour + 1) % 24;
        // Minutes and seconds into the hour, as minutes.
        float minutes = (wrapped - hour) * 60;
        bool now = (timeFlags & 1u << hour) != 0, then = (timeFlags & 1u << next) != 0;
        if (!now && then)
            return Math.Clamp(minutes - 59, 0, 1);
        if (now && !then)
            return 1 - Math.Clamp(minutes - 59, 0, 1);
        return now ? 1 : 0;
    }

    /// <summary>How much of a light <paramref name="distance"/> m away a fade distance shows: all of it at nought.</summary>
    public static float DistanceFade(float fadeDistance, float distance) =>
        fadeDistance <= 0 ? 1 : Math.Clamp((fadeDistance - distance) / 10, 0, 1);

    /// <exception cref="ArgumentOutOfRangeException">A value that isn't finite or is out of its range.</exception>
    public LocalLight(LocalLightType type, Vector3 position, Vector3 colour, float intensity, float radius,
        Vector3 direction = default, float innerCos = 1, float outerCos = 0, float falloffExponent = 2, float extent = 0)
    {
        if (type is not (LocalLightType.Point or LocalLightType.Spot or LocalLightType.Capsule))
            throw new ArgumentOutOfRangeException(nameof(type));
        if (!VectorMath.IsFinite(position))
            throw new ArgumentOutOfRangeException(nameof(position));
        if (!VectorMath.IsFinite(colour) || Vector3.Min(colour, Vector3.Zero) != Vector3.Zero)
            throw new ArgumentOutOfRangeException(nameof(colour));
        if (!float.IsFinite(intensity) || intensity < 0 || !VectorMath.IsFinite(colour * intensity))
            throw new ArgumentOutOfRangeException(nameof(intensity));
        if (!float.IsFinite(radius) || radius <= 0)
            throw new ArgumentOutOfRangeException(nameof(radius));
        if (!float.IsFinite(falloffExponent) || falloffExponent <= 0)
            throw new ArgumentOutOfRangeException(nameof(falloffExponent));
        if (!float.IsFinite(innerCos) || innerCos is < -1 or > 1)
            throw new ArgumentOutOfRangeException(nameof(innerCos));
        if (!float.IsFinite(outerCos) || outerCos < -1 || outerCos > innerCos)
            throw new ArgumentOutOfRangeException(nameof(outerCos));
        if (type != LocalLightType.Point && (!VectorMath.IsFinite(direction) || !float.IsFinite(direction.LengthSquared()) || direction.LengthSquared() < 1e-12f))
            throw new ArgumentOutOfRangeException(nameof(direction));
        if (!float.IsFinite(extent) || extent < 0)
            throw new ArgumentOutOfRangeException(nameof(extent));
        Type = type;
        Position = position;
        Colour = colour;
        Intensity = intensity;
        Radius = radius;
        Direction = type == LocalLightType.Point ? Vector3.Zero : Vector3.Normalize(direction);
        InnerCos = innerCos;
        OuterCos = outerCos;
        FalloffExponent = falloffExponent;
        Extent = type == LocalLightType.Capsule ? extent : 0;
    }
}

/// <summary>
/// The local lights a frame draws (RedFury's LocalLightFrame, copied): the 512 nearest the camera that reach the screen,
/// each in the clusters it reaches (<see cref="LightClusters"/>): the screen in 32 by 18 tiles, each cut along the view
/// into 24 slices, the first to 1 m and the rest each further by the same factor to 2 km. A pixel loops only over the
/// lights near it in depth too, so an interior's lights behind its walls cost the pixels in front of them nothing.
/// Spheres overestimate spots on purpose.
/// </summary>
internal sealed class LocalLightFrame
{
    // Each light 112 bytes (28 floats), as Scene/light.wgsl's LocalLight.
    internal const int Floats = 28, Bytes = Floats * 4;
    internal const int Capacity = 512, Columns = 32, Rows = 18, Slices = 24, Clusters = Columns * Rows * Slices, IndexCapacity = 1 << 17,
        LightBytes = Capacity * Bytes, TileWords = Clusters * 2 + IndexCapacity, TileBytes = TileWords * 4;

    /// <summary>The first slice's far depth, and the last's (light.wgsl's local_light_cluster has both).</summary>
    internal const float FirstSlice = 1, LastSlice = 2000;

    private readonly byte[] lightData = new byte[LightBytes];
    private readonly LightClusters clusters = new(Columns, Rows, Slices, FirstSlice, LastSlice, IndexCapacity, Capacity);
    private readonly LocalLight[] selected = new LocalLight[Capacity];
    private readonly double[] scores = new double[Capacity];
    // Each kept light's fades this frame: its hours' and its distance's, and its specular's.
    private readonly (float Light, float Specular)[] fades = new (float, float)[Capacity];

    internal readonly record struct TileBounds(int Left, int Top, int Right, int Bottom);

    internal int Count { get; private set; }

    internal ReadOnlySpan<byte> LightData => lightData;

    /// <summary>Each cluster's start and count in the first words, then the lights' places (light.wgsl's local_light_tiles).</summary>
    internal ReadOnlySpan<uint> TileData => clusters.TileData;

    /// <summary>The lights of a cluster (by slice, row and column), as the shader walks them.</summary>
    internal ReadOnlySpan<uint> LightsIn(int slice, int row, int column) => clusters.LightsIn(slice, row, column);

    /// <summary>The slice a depth along the view falls in.</summary>
    internal int Slice(double depth) => clusters.Slice(depth);

    /// <summary>The lights the frame draws.</summary>
    internal ReadOnlySpan<LocalLight> Selected => selected.AsSpan(0, Count);

    /// <summary>
    /// The lights for a camera at <paramref name="eye"/>, positions relative to <paramref name="relativeTo"/>, where the
    /// scene is drawn from (the camera in a world, the model's middle in the viewer).
    /// </summary>
    /// <param name="hours">The time of day (0 to 24), which a light's hours fade it by.</param>
    /// <param name="milliseconds">The clock a light flashes by (LightFlash).</param>
    /// <param name="textureLayer">
    /// Where a kept light's projected texture is for the shader this frame: its layer of the light textures, or below
    /// nought for none (the light lit plain).
    /// </param>
    internal void Update(IReadOnlyList<LocalLight> lights, Vector3 eye, Vector3 forward, float near, float aspect, Vector3 relativeTo, float hours = 12,
        uint milliseconds = 0, Func<DictionaryTexture, int>? textureLayer = null)
    {
        Count = 0;
        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitZ)), up = Vector3.Cross(right, forward);
        foreach (LocalLight light in lights)
        {
            // A default light is off; positions out of float range from the camera can't reach the shader.
            if (light.Radius <= 0 || light.Intensity <= 0 || light.Colour == Vector3.Zero || !VectorMath.IsFinite(light.Position - eye))
                continue;
            float away = Vector3.Distance(light.Position, eye);
            float fade = LocalLight.TimeFade(light.TimeFlags, hours) * LocalLight.DistanceFade(light.FadeDistance, away);
            if (fade > 0 && light.Flashiness != LightFlash.Constant)
                fade *= LightFlash.Multiplier(light.Flashiness, milliseconds, light.Position);
            if (fade <= 0)
                continue;
            if (!Project(light, eye, forward, right, up, near, aspect, out _, out double distance))
                continue;
            int insertion = Count;
            while (insertion > 0 && distance < scores[insertion - 1])
                insertion--;
            if (insertion == Capacity)
                continue;
            int end = Math.Min(Count, Capacity - 1);
            for (int i = end; i > insertion; i--)
            {
                selected[i] = selected[i - 1];
                scores[i] = scores[i - 1];
                fades[i] = fades[i - 1];
            }
            selected[insertion] = light;
            scores[insertion] = distance;
            fades[insertion] = (fade, LocalLight.DistanceFade(light.SpecularFadeDistance, away));
            Count = Math.Min(Count + 1, Capacity);
        }
        Span<float> data = MemoryMarshal.Cast<byte, float>(lightData.AsSpan());
        clusters.Begin(OrbitCamera.TanHalf, aspect);
        for (int i = 0; i < Count; i++)
        {
            LocalLight light = selected[i];
            int layer = light.ProjectedTexture is { } texture && textureLayer is not null ? textureLayer(texture) : -1;
            Write(light, relativeTo, data.Slice(i * Floats, Floats), fades[i].Light, fades[i].Specular, layer);
            clusters.Add(light, eye, forward, right, up, near);
        }
        clusters.Finish(near);
    }

    // A light as Scene/light.wgsl's LocalLight lays it out, relative to where the scene is drawn from: faded by
    // <paramref name="fade"/>, its specular by <paramref name="specular"/>, its projected texture at
    // <paramref name="textureLayer"/> of the light textures (none below nought).
    internal static void Write(in LocalLight light, Vector3 relativeTo, Span<float> target, float fade = 1, float specular = 1, int textureLayer = -1)
    {
        target.Clear();
        (light.Position - relativeTo).CopyTo(target);
        target[3] = light.Radius;
        (light.Colour * (light.Intensity * fade)).CopyTo(target[4..]);
        target[7] = (float)light.Type;
        light.Direction.CopyTo(target[8..]);
        target[11] = light.InnerCos;
        target[12] = light.OuterCos;
        target[13] = light.FalloffExponent;
        target[14] = light.Extent;
        // The plane, as the scene's coordinates from where it's drawn have it.
        if (light.CullPlane != Vector4.Zero)
        {
            var normal = new Vector3(light.CullPlane.X, light.CullPlane.Y, light.CullPlane.Z);
            normal.CopyTo(target[16..]);
            target[19] = light.CullPlane.W + Vector3.Dot(normal, relativeTo);
        }
        target[20] = light.Flags;
        target[21] = specular;
        // Its projected texture's way up, and its layer counted from one (none at nought).
        if (textureLayer >= 0)
        {
            light.Tangent.CopyTo(target[24..]);
            target[27] = textureLayer + 1;
        }
    }

    internal static bool Project(in LocalLight light, Vector3 eye, Vector3 forward, Vector3 right, Vector3 up, float near, float aspect,
        out TileBounds bounds, out double distance)
    {
        bounds = default;
        // In double precision, so far authored bounds can't overflow choosing and projecting them.
        double dx = (double)light.Position.X - eye.X, dy = (double)light.Position.Y - eye.Y, dz = (double)light.Position.Z - eye.Z;
        // A capsule's sphere holds its whole length.
        double radius = light.Radius + light.Extent * .5;
        distance = Math.Max(0, Math.Sqrt(dx * dx + dy * dy + dz * dz) - radius);
        double z = dx * forward.X + dy * forward.Y + dz * forward.Z;
        if (z + radius < near)
            return false;
        if (z - radius <= near)
        {
            bounds = new TileBounds(0, 0, Columns - 1, Rows - 1);
            return true;
        }
        double x = dx * right.X + dy * right.Y + dz * right.Z, y = dx * up.X + dy * up.Y + dz * up.Z;
        // The box round it in the view, at both depths, projected; the denominators are positive here.
        double tangent = OrbitCamera.TanHalf;
        double left = Math.Min((x - radius) / (z - radius), (x - radius) / (z + radius)) / (tangent * aspect);
        double rightEdge = Math.Max((x + radius) / (z - radius), (x + radius) / (z + radius)) / (tangent * aspect);
        double bottom = Math.Min((y - radius) / (z - radius), (y - radius) / (z + radius)) / tangent;
        double top = Math.Max((y + radius) / (z - radius), (y + radius) / (z + radius)) / tangent;
        if (left > 1 || rightEdge < -1 || bottom > 1 || top < -1)
            return false;
        static int Tile(double value, int count) => Math.Clamp((int)Math.Floor(Math.Clamp(value, 0, 1) * count), 0, count - 1);
        bounds = new TileBounds(Tile(left * .5 + .5, Columns), Tile(.5 - top * .5, Rows), Tile(rightEdge * .5 + .5, Columns), Tile(.5 - bottom * .5, Rows));
        return true;
    }
}

/// <summary>
/// The LOD lights a frame draws (GTA V's, GtaLodLightSelection): of those in view, in the order chosen, up to the game's
/// caps (6144, of them 512 points and 384 capsules), less those whose model's light the frame draws (as the game hides
/// a LOD light whose high-detail light it added to the scene: here matched by where it is). Each in the clusters it
/// reaches: the screen in 64 by 36 tiles, each cut along the view into 20 slices, the first to 2 m and the rest each
/// further by the same factor to 12 km; the light's sphere within a slice projected for its tiles there. As a list of
/// each cluster's lights (their start and count in the first words, the lights' places after), so a pixel loops only
/// over those near it in depth too: the game draws them as volumes, which cost only the pixels inside them.
/// </summary>
internal sealed class LodLightFrame
{
    internal const int Capacity = GtaLodLightSelection.Capacity, Columns = 64, Rows = 36, Slices = 20,
        Clusters = Columns * Rows * Slices, IndexCapacity = 1 << 19,
        LightBytes = Capacity * LocalLightFrame.Bytes, TileWords = Clusters * 2 + IndexCapacity, TileBytes = TileWords * 4;

    /// <summary>The first slice's far depth, and the last's (light.wgsl's lod_light_cluster has both).</summary>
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
    internal void Update(IReadOnlyList<LocalLight> lights, Vector3 eye, Vector3 forward, float near, float aspect, Vector3 relativeTo,
        ReadOnlySpan<LocalLight> drawn = default)
    {
        Count = 0;
        taken.Clear();
        // Round them, the box past which no LOD light is where one of them is: most are, so few are looked up.
        Vector3 takenMin = new(float.MaxValue), takenMax = new(float.MinValue), margin = new(2 * Rendering.GtaCoronas.SameLight);
        foreach (LocalLight light in drawn)
        {
            taken.Add(Rendering.GtaCoronas.SameLightKey(light.Position));
            takenMin = Vector3.Min(takenMin, light.Position - margin);
            takenMax = Vector3.Max(takenMax, light.Position + margin);
        }
        clusters.Begin(OrbitCamera.TanHalf, aspect);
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
                || !LocalLightFrame.Project(light, eye, forward, right, up, near, aspect, out _, out _)
                || Vector3.Clamp(light.Position, takenMin, takenMax) == light.Position && Rendering.GtaCoronas.IsSceneLight(taken, light.Position))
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

/// <summary>
/// Lights binned into the clusters of a camera's view: the screen in tiles, each cut along the view into slices, the
/// first to a depth and the rest each further by the same factor to the last's; a light's sphere within a slice
/// projected for its tiles there. As a list of each cluster's lights: its start and count in the first words, the
/// lights' places after, at most an index capacity of them, each cluster given its share when they want more.
/// </summary>
internal sealed class LightClusters
{
    private readonly int columns, rows, slices, clusterCount, indexCapacity;
    private readonly double firstSlice, lastSlice, sliceScale;
    private readonly uint[] tiles;
    // Each light's centre in the view (right, up, along) and radius.
    private readonly (double X, double Y, double Z, double Radius)[] views;
    private readonly int[] counts;
    private double tangent, aspect;
    private int count;

    internal LightClusters(int columns, int rows, int slices, double firstSlice, double lastSlice, int indexCapacity, int capacity)
    {
        (this.columns, this.rows, this.slices, this.firstSlice, this.lastSlice, this.indexCapacity) = (columns, rows, slices, firstSlice, lastSlice, indexCapacity);
        clusterCount = columns * rows * slices;
        // Slices per e-fold of depth past the first.
        sliceScale = (slices - 1) / Math.Log(lastSlice / firstSlice);
        tiles = capacity == 0 ? [] : new uint[clusterCount * 2 + indexCapacity];
        views = new (double, double, double, double)[capacity];
        counts = capacity == 0 ? [] : new int[clusterCount];
    }

    /// <summary>How many places in the clusters' lists the lights asked for.</summary>
    internal long Wanted { get; private set; }

    /// <summary>How many of the lights' places in the lists were used.</summary>
    internal int IndexCount { get; private set; }

    internal ReadOnlySpan<uint> TileData => tiles.AsSpan(0, clusterCount * 2 + IndexCount);

    /// <summary>The lights of a cluster.</summary>
    internal ReadOnlySpan<uint> LightsIn(int slice, int row, int column)
    {
        int cluster = (slice * rows + row) * columns + column;
        return tiles.AsSpan((int)tiles[cluster * 2], (int)tiles[cluster * 2 + 1]);
    }

    /// <summary>The slice a depth along the view falls in.</summary>
    internal int Slice(double depth) =>
        depth < firstSlice ? 0 : Math.Min(slices - 1, 1 + (int)Math.Floor(Math.Log(depth / firstSlice) * sliceScale));

    private double SliceStart(int slice) => slice == 0 ? 0 : firstSlice * Math.Exp((slice - 1) / sliceScale);

    private double SliceEnd(int slice) => slice == slices - 1 ? double.MaxValue : firstSlice * Math.Exp(slice / sliceScale);

    /// <summary>A new frame's lights, for a view <paramref name="tangent"/> (tan of half its height's angle) and <paramref name="aspect"/>.</summary>
    internal void Begin(double tangent, double aspect)
    {
        (this.tangent, this.aspect) = (tangent, aspect);
        count = 0;
        Array.Clear(counts);
    }

    /// <summary>The next light, the frame's lights in the order the shader has them; its sphere holds a capsule's length.</summary>
    internal void Add(in LocalLight light, Vector3 eye, Vector3 forward, Vector3 right, Vector3 up, float near)
    {
        double dx = (double)light.Position.X - eye.X, dy = (double)light.Position.Y - eye.Y, dz = (double)light.Position.Z - eye.Z;
        views[count] = (dx * right.X + dy * right.Y + dz * right.Z, dx * up.X + dy * up.Y + dz * up.Z,
            dx * forward.X + dy * forward.Y + dz * forward.Z, light.Radius + light.Extent * .5);
        Visit(count++, near, fill: false);
    }

    /// <summary>The lists, from the lights added.</summary>
    internal void Finish(float near)
    {
        long wanted = 0;
        for (int cluster = 0; cluster < clusterCount; cluster++)
            wanted += counts[cluster];
        Wanted = wanted;
        // Each cluster's start in the list: all it asks for, or its share of the room when there's too little.
        double share = wanted > indexCapacity ? (double)indexCapacity / wanted : 1;
        int start = 0;
        for (int cluster = 0; cluster < clusterCount; cluster++)
        {
            int places = Math.Min((int)(counts[cluster] * share), indexCapacity - start);
            tiles[cluster * 2] = (uint)(clusterCount * 2 + start);
            tiles[cluster * 2 + 1] = 0;
            counts[cluster] = places;
            start += places;
        }
        IndexCount = start;
        for (int i = 0; i < count; i++)
            Visit(i, near, fill: true);
    }

    // Each cluster light i reaches: counted, or its place written in the cluster's list while there's room.
    private void Visit(int i, float near, bool fill)
    {
        (double x, double y, double z, double radius) = views[i];
        double from = Math.Max(z - radius, near), to = z + radius;
        if (from > to)
            return;
        for (int slice = Slice(from), last = Slice(to); slice <= last; slice++)
        {
            // The sphere within the slice: as wide as it is where it's nearest the centre.
            double a = Math.Max(from, SliceStart(slice)), b = Math.Min(to, SliceEnd(slice));
            if (a > b)
                continue;
            double off = z < a ? a - z : z > b ? z - b : 0, half = Math.Sqrt(Math.Max(radius * radius - off * off, 0));
            double left = Math.Min((x - half) / a, (x - half) / b) / (tangent * aspect);
            double rightEdge = Math.Max((x + half) / a, (x + half) / b) / (tangent * aspect);
            double bottom = Math.Min((y - half) / a, (y - half) / b) / tangent;
            double top = Math.Max((y + half) / a, (y + half) / b) / tangent;
            if (left > 1 || rightEdge < -1 || bottom > 1 || top < -1)
                continue;
            int x0 = Tile(left * .5 + .5, columns), x1 = Tile(rightEdge * .5 + .5, columns);
            int y0 = Tile(.5 - top * .5, rows), y1 = Tile(.5 - bottom * .5, rows);
            for (int row = y0; row <= y1; row++)
                for (int column = x0; column <= x1; column++)
                {
                    int cluster = (slice * rows + row) * columns + column;
                    if (!fill)
                    {
                        counts[cluster]++;
                        continue;
                    }
                    uint filled = tiles[cluster * 2 + 1];
                    if (filled < counts[cluster])
                    {
                        tiles[tiles[cluster * 2] + filled] = (uint)i;
                        tiles[cluster * 2 + 1] = filled + 1;
                    }
                }
        }
    }

    private static int Tile(double value, int count) => Math.Clamp((int)Math.Floor(Math.Clamp(value, 0, 1) * count), 0, count - 1);
}

/// <summary>
/// An asset's bones by tag, in its bind pose, in its own coordinates (RedFury's WorldLightBones, copied): where its
/// lights are attached.
/// </summary>
internal sealed class WorldLightBones
{
    /// <summary>No skeleton: lights use the placement's frame.</summary>
    public static WorldLightBones Empty { get; } = new(false, []);

    private readonly Dictionary<ushort, Matrix4x4?> transforms;

    private WorldLightBones(bool hasSkeleton, Dictionary<ushort, Matrix4x4?> transforms)
    {
        HasSkeleton = hasSkeleton;
        this.transforms = transforms;
    }

    /// <summary>
    /// The lights an asset carries itself (GTA V's drawables and fragments have theirs), in its own coordinates, at its
    /// bones already; each placement of it has them, beside any its archetype names.
    /// </summary>
    public IReadOnlyList<WorldLightDefinition> Own { get; private init; } = [];

    /// <summary>The corona values of <see cref="Own"/>'s lights, in their order (GTA V's); empty where they have none.</summary>
    public IReadOnlyList<DrawableLightCorona> OwnCoronas { get; private init; } = [];

    /// <summary>The game's rules on <see cref="Own"/>'s lights (GTA V's); none for lights shown as their definitions say.</summary>
    public DrawableLightRules? OwnRules { get; private init; }

    /// <summary>
    /// An asset without bones to attach lights to, carrying these lights itself, and their coronas' values and the
    /// game's rules on them if it has them.
    /// </summary>
    public static WorldLightBones Carrying(IReadOnlyList<WorldLightDefinition> lights, IReadOnlyList<DrawableLightCorona>? coronas = null,
        DrawableLightRules? rules = null) =>
        lights.Count == 0 ? Empty : new WorldLightBones(false, [])
        {
            Own = lights,
            OwnCoronas = coronas is { } c && c.Count == lights.Count ? c : [],
            OwnRules = rules is { } r && r.Count == lights.Count ? r : null,
        };

    /// <summary>Whether any drawable had a skeleton, even an incomplete one.</summary>
    public bool HasSkeleton { get; }

    internal long Bytes => transforms.Count * 96L + Own.Count * 160L + OwnCoronas.Count * 12L + (OwnRules?.Bytes ?? 0);

    /// <summary>Each bone's bind matrix, then its model's placement; a tag bound two ways stays unresolved.</summary>
    public static WorldLightBones From(IReadOnlyList<Rdr2Scene.Placed> models)
    {
        bool hasSkeleton = false;
        var transforms = new Dictionary<ushort, Matrix4x4?>();
        foreach (Rdr2Scene.Placed model in models)
        {
            if (model.Drawable.Skeleton is not { } skeleton)
                continue;
            hasSkeleton = true;
            if (!skeleton.HasBindPose || !VectorMath.IsFinite(model.Transform))
                continue;
            Matrix4x4[] pose = skeleton.BindPoseMatrices();
            for (int i = 0; i < skeleton.Bones.Count; i++)
            {
                ushort tag = skeleton.Bones[i].Tag;
                Matrix4x4 matrix = pose[i] * model.Transform;
                if (!VectorMath.IsFinite(matrix))
                    continue;
                if (!transforms.TryGetValue(tag, out Matrix4x4? previous))
                    transforms.Add(tag, matrix);
                else if (previous != matrix)
                    transforms[tag] = null;
            }
        }
        return hasSkeleton ? new WorldLightBones(true, transforms) : Empty;
    }

    /// <summary>A tag's bone; -1, and an asset without a skeleton, are the identity. False for a tag missing or bound two ways.</summary>
    public bool TryResolve(short tag, out Matrix4x4 transform)
    {
        transform = Matrix4x4.Identity;
        if (tag == -1 || !HasSkeleton)
            return true;
        if (!transforms.TryGetValue(unchecked((ushort)tag), out Matrix4x4? found) || found is null)
            return false;
        transform = found.Value;
        return true;
    }
}

/// <summary>
/// The world's static lights, bound to the placements that hold them (RedFury's WorldLightBinding, copied): entity
/// overrides applied to their archetype's primary lights, then the entity's secondary ones, at the bones' bind pose, at
/// most <see cref="DefaultMaximumCandidates"/> nearest the camera.
/// </summary>
internal sealed record WorldLightBinding(IReadOnlyList<LocalLight> Lights, IReadOnlyList<string> Diagnostics)
{
    public const int DefaultMaximumCandidates = 4096;

    /// <summary>The emitting lights visited, kept or not.</summary>
    public long TotalLightCount { get; private init; }

    /// <summary>Whether the limit left lights out: they're bound again as the camera moves.</summary>
    public bool IsTruncated => TotalLightCount > Lights.Count;

    /// <summary>
    /// With coronas asked for, every light of the cut that carries corona values, wherever the camera is (the game
    /// registers a corona for each it shows); otherwise none.
    /// </summary>
    public IReadOnlyList<WorldCoronaLight> Coronas { get; private init; } = [];

    /// <summary>With coronas asked for, where each light of the cut on at the hour is, whatever it carries.</summary>
    public IReadOnlyList<Vector3> Positions { get; private init; } = [];

    /// <summary>
    /// Every light of the cut, off screen too. An asset without its bones yet (null) has none yet. A non-null
    /// <paramref name="hour"/> (0 to 23) leaves out lights whose hours don't include it.
    /// </summary>
    /// <param name="interior">Whether a placement is in an interior: where its GTA V lights light, and its coronas.</param>
    /// <param name="coronas">Whether to gather the coronas too (<see cref="Coronas"/>, <see cref="Positions"/>).</param>
    public static WorldLightBinding Resolve(WorldSelection selection, Func<WorldAssetKey, WorldLightBones?> residentBones,
        Vector3 eye = default, int maximumCandidates = DefaultMaximumCandidates, int? hour = null, Func<WorldLodNode, bool>? interior = null,
        bool coronas = false)
    {
        CheckHour(hour);
        ArgumentNullException.ThrowIfNull(selection);
        ArgumentNullException.ThrowIfNull(residentBones);
        var candidates = new Candidates(eye, maximumCandidates) { Interior = interior, WithCoronas = coronas && interior is not null };
        foreach (WorldLodNode node in selection.Coverage)
        {
            bool named = node.ArchetypeLights.Primary.Count != 0 || node.ArchetypeLights.Secondary.Count != 0 || node.EntityLights.Secondary.Count != 0;
            if (residentBones(node.Asset) is not { } bones || !named && bones.Own.Count == 0)
                continue;
            Bind(node, bones, candidates, $"{node.Asset}: ", hour);
        }
        return candidates.Result();
    }

    private static void CheckHour(int? hour)
    {
        if (hour is < 0 or > 23)
            throw new ArgumentOutOfRangeException(nameof(hour));
    }

    private static void Bind(WorldLodNode node, WorldLightBones bones, Candidates candidates, string prefix, int? hour)
    {
        bool coronas = candidates.WithCoronas;
        bool inside = candidates.Interior?.Invoke(node) == true;
        foreach (WorldLightDefinition original in node.ArchetypeLights.Primary)
        {
            WorldLightDefinition effective = original;
            // The base's identity at +8 matches the entity override's at +12, not the byte LightHash.
            foreach (WorldLightDefinition replacement in node.EntityLights.Primary)
                if (original.Value66657D69 == replacement.ValueCED22A4C)
                {
                    effective = replacement;
                    break;
                }
            BindDefinition(effective);
        }
        foreach (WorldLightDefinition definition in node.EntityLights.Secondary)
            BindDefinition(definition);
        for (int i = 0; i < bones.Own.Count; i++)
            BindDefinition(bones.Own[i], coronas && i < bones.OwnCoronas.Count ? bones.OwnCoronas[i] : null, bones.OwnRules, i);
        if (node.ArchetypeLights.Secondary.Count != 0)
            candidates.Diagnose(prefix, "Archetype secondary light activation is not implemented.");

        void BindDefinition(WorldLightDefinition definition, DrawableLightCorona? corona = null, DrawableLightRules? rules = null, int index = 0)
        {
            // An override replaces the whole definition, its hours included. A light with the game's rules is on by them
            // (GTA V's kept through the last minute before an hour it comes on at, which it fades in over).
            if (hour is { } h && !(rules is null ? ActiveAt(definition, h) : rules.OnDuring(index, definition, h)))
                return;
            // Where it is hides a LOD light's corona only in an hour it's on; its own corona fades in with it.
            bool coronaOn = hour is not { } now || ActiveAt(definition, now);
            if (definition.LightType is not (1 or 2 or 4))
            {
                candidates.Diagnose(prefix, $"Unsupported local light type {definition.LightType}.");
                return;
            }
            if (!bones.TryResolve(definition.BoneTag, out Matrix4x4 bone))
            {
                candidates.Diagnose(prefix, $"Local light bone tag {unchecked((ushort)definition.BoneTag)} is missing or ambiguous; light omitted.");
                return;
            }
            // The game reads each light's position as it is, not its extension's offset.
            if (node.Instances.Count == 0)
                Add(node.Transform);
            else
                foreach (WorldInstance instance in node.Instances)
                    Add(instance.Transform);

            void Add(Matrix4x4 placement)
            {
                Matrix4x4 transform = bone * placement;
                // One the game's rules have light nothing itself (GTA V's corona-only and far LOD lights) doesn't.
                if (rules is null || rules.LightsScene(index, definition))
                {
                    if (ToLocal(definition, transform, rules, index, inside) is { } light)
                        candidates.Add(light);
                    else
                        candidates.Diagnose(prefix, "Local light contains invalid geometry, cone or photometric values; light omitted.");
                }
                if (coronas)
                {
                    Vector3 position = Vector3.Transform(definition.Position, transform);
                    if (!VectorMath.IsFinite(position))
                        return;
                    if (coronaOn)
                        candidates.Positions.Add(position);
                    if (corona is { } values)
                        candidates.Coronas.Add(new WorldCoronaLight(position, Vector3.TransformNormal(definition.Direction, transform), definition, values, inside));
                }
            }
        }
    }

    /// <summary>Whether a light is on at <paramref name="hour"/> (0 to 23), by its hours.</summary>
    public static bool ActiveAt(in WorldLightDefinition definition, int hour) => RedFury.Ytyp.TimeArchetype.ActiveAt(definition.TimeFlags, hour);

    /// <summary>
    /// A point, spot or capsule light (types 1, 2 and 4) placed by <paramref name="transform"/>, from its own coordinates;
    /// null for another type, or values it can't be drawn with. A capsule's length is its extents' x. With the game's
    /// rules (<paramref name="rules"/>, on the light at <paramref name="index"/>), as the game shows it,
    /// <paramref name="inside"/> saying whether its placement is in an interior.
    /// </summary>
    public static LocalLight? ToLocal(in WorldLightDefinition definition, Matrix4x4 transform, DrawableLightRules? rules = null, int index = 0,
        bool inside = false)
    {
        if (definition.LightType is not (1 or 2 or 4))
            return null;
        bool capsule = definition.LightType == 4;
        float inner = definition.ConeInnerAngle, outer = definition.ConeOuterAngle;
        bool spot = definition.LightType == 2;
        if (spot && rules is not null)
            (inner, outer) = rules.Cone(index, inner, outer);
        else if (spot && (!float.IsFinite(inner) || !float.IsFinite(outer) || inner < 0 || outer < inner || outer >= 180))
            return null;
        try
        {
            float scale = TransformMath.RadiusScale(transform);
            var light = new LocalLight(spot ? LocalLightType.Spot : capsule ? LocalLightType.Capsule : LocalLightType.Point,
                Vector3.Transform(definition.Position, transform), definition.Color, definition.Intensity,
                definition.Falloff * scale,
                Vector3.TransformNormal(definition.Direction, transform),
                spot ? MathF.Cos(inner * MathF.PI / 180) : 1, spot ? MathF.Cos(outer * MathF.PI / 180) : 0, definition.FalloffExponent,
                capsule ? Math.Max(0, definition.Extents.X) * scale : 0);
            return rules is not null ? rules.Apply(index, light, definition, transform, inside) : light;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private sealed class Candidates
    {
        private readonly Vector3 eye;
        private readonly int maximum;

        // The distance and order negated, so the queue's least is the worst kept.
        private readonly PriorityQueue<(LocalLight Light, long Order), (double Distance, long Order)> nearest = new();
        private readonly HashSet<string> diagnostics = [];
        private long count;

        internal Func<WorldLodNode, bool>? Interior { get; init; }

        internal bool WithCoronas { get; init; }

        internal readonly List<WorldCoronaLight> Coronas = [];
        internal readonly List<Vector3> Positions = [];

        internal Candidates(Vector3 eye, int maximum)
        {
            if (!VectorMath.IsFinite(eye))
                throw new ArgumentOutOfRangeException(nameof(eye));
            if (maximum <= 0)
                throw new ArgumentOutOfRangeException(nameof(maximum), "Candidate limit must be positive.");
            this.eye = eye;
            this.maximum = maximum;
        }

        internal void Add(LocalLight light)
        {
            if (light.Intensity <= 0 || light.Colour == Vector3.Zero)
                return;
            long order = count++;
            double x = (double)light.Position.X - eye.X, y = (double)light.Position.Y - eye.Y, z = (double)light.Position.Z - eye.Z;
            double distance = Math.Max(0, Math.Sqrt(x * x + y * y + z * z) - light.Radius);
            var priority = (-distance, -order);
            if (nearest.Count < maximum)
                nearest.Enqueue((light, order), priority);
            else if (nearest.TryPeek(out _, out var worst) && priority.CompareTo(worst) > 0)
                nearest.DequeueEnqueue((light, order), priority);
        }

        internal void Diagnose(string prefix, string message)
        {
            if (diagnostics.Count < 64)
                diagnostics.Add(prefix + message);
        }

        internal WorldLightBinding Result()
        {
            LocalLight[] lights = [.. nearest.UnorderedItems.OrderBy(item => item.Element.Order).Select(item => item.Element.Light)];
            return new WorldLightBinding(Array.AsReadOnly(lights), [.. diagnostics])
            {
                TotalLightCount = count,
                Coronas = Coronas.AsReadOnly(),
                Positions = Positions.AsReadOnly(),
            };
        }
    }
}
