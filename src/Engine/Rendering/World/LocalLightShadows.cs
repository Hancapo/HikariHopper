using System.Numerics;

namespace HikariHopper.Rendering.World;

/// <summary>What a local light casts shadows of: what stays where the maps put it, what can move, or both.</summary>
[Flags]
internal enum LocalShadowCasters : byte
{
    None = 0,
    Static = 1,
    Dynamic = 2,
}

/// <summary>How a local light casts shadows, by its game's rules (DrawableLightRules); it casts none by default.</summary>
/// <param name="Casters">What it casts shadows of.</param>
/// <param name="Blur">How far its shadows' edges are softened, in texels of a high map; nought for sharp ones.</param>
/// <param name="FadeDistance">How far off its shadows fade out, over the last 10 m, in metres; nought for never.</param>
/// <param name="NearClip">What's nearer the light than this casts none (the lamp's own housing).</param>
/// <param name="Preferred">It's given a high map from twice as far.</param>
/// <param name="LowOnly">It's never given a high map.</param>
internal readonly record struct LocalLightShadow(LocalShadowCasters Casters, float Blur = 0, float FadeDistance = 0, float NearClip = 0,
    bool Preferred = false, bool LowOnly = false);

/// <summary>
/// What a local light's shadow maps are drawn with: two lights with the same share them, and a light moved asks for others.
/// A narrow spot has one map along its cone; a wide one, the faces of a cube turned to it but the one behind; a point
/// light, a whole cube.
/// </summary>
internal readonly record struct LocalShadowView(Vector3 Position, Vector3 Direction, float Radius, float OuterCos, float NearClip, LocalShadowCasters Casters)
{
    /// <summary>Past this angle from its axis, a spot's cone is too wide for one map: the game's.</summary>
    private static readonly float WidestCos = MathF.Cos(61 * MathF.PI / 180);

    // A cube's faces reach this many texels past their edges, so filtering near one stays on it.
    private const float FaceBorder = 6;

    // Nearer than this to the light, depths far from it would be too coarse.
    private const float NearestClip = 0.05f;

    internal static LocalShadowView Of(in LocalLight light) =>
        new(light.Position, light.Direction, light.Radius, light.Type == LocalLightType.Spot ? light.OuterCos : -1, light.Shadow.NearClip, light.Shadow.Casters);

    private bool Point => OuterCos <= -1;

    /// <summary>How many maps it has.</summary>
    internal int Faces => Point ? 6 : OuterCos < WidestCos ? 5 : 1;

    internal float Far => MathF.Max(Radius, 0.1f);

    internal float Near => MathF.Min(MathF.Max(float.IsFinite(NearClip) ? NearClip : 0, NearestClip), MathF.Max(Far - 0.05f, Far * 0.5f));

    /// <summary>The tangent of half a map's angle, for maps of <paramref name="size"/> texels.</summary>
    internal float Tangent(int size) => Faces == 1 ? MathF.Sqrt(MathF.Max(1 - OuterCos * OuterCos, 1e-8f)) / OuterCos : size / (size - 2 * FaceBorder);

    /// <summary>The axes its maps are turned to, as a camera has them: right, up, and along the light.</summary>
    internal (Vector3 Right, Vector3 Up, Vector3 Forward) Axes()
    {
        if (Point)
            return (Vector3.UnitX, Vector3.UnitY, -Vector3.UnitZ);
        Vector3 forward = Direction;
        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, MathF.Abs(forward.Z) > 0.9f ? Vector3.UnitY : Vector3.UnitZ));
        return (right, Vector3.Cross(right, forward), forward);
    }

    /// <summary>The axes of one of its maps, as Scene/light.hlsl's local_shadow_face has them.</summary>
    internal (Vector3 Right, Vector3 Up, Vector3 Forward) FaceAxes(int face)
    {
        var (x, y, z) = Axes();
        return face switch
        {
            0 => (x, y, z),
            1 => (-z, y, x),
            2 => (z, y, -x),
            3 => (x, -z, y),
            4 => (x, z, -y),
            _ => (-x, y, -z),
        };
    }

    /// <summary>From the world to one of its maps' clip space: nearer the light is smaller.</summary>
    internal Matrix4x4 FaceMatrix(int face, int size)
    {
        var (right, up, forward) = FaceAxes(face);
        float tangent = Tangent(size), near = Near, far = Far, range = far / (far - near);
        Vector3 r = right / tangent, u = up / tangent, d = forward * range;
        return new Matrix4x4(r.X, u.X, d.X, forward.X, r.Y, u.Y, d.Y, forward.Y, r.Z, u.Z, d.Z, forward.Z,
            -Vector3.Dot(r, Position), -Vector3.Dot(u, Position), -Vector3.Dot(d, Position) - near * range, -Vector3.Dot(forward, Position));
    }

    /// <summary>Whether a sphere can be in one of its maps.</summary>
    internal bool Reaches(int face, int size, Vector3 center, float radius)
    {
        var (right, up, forward) = FaceAxes(face);
        Vector3 at = center - Position;
        float tangent = Tangent(size), slant = radius * MathF.Sqrt(1 + tangent * tangent);
        float along = Vector3.Dot(at, forward), edge = along * tangent + slant;
        return along > -radius && MathF.Abs(Vector3.Dot(at, right)) <= edge && MathF.Abs(Vector3.Dot(at, up)) <= edge;
    }

    /// <summary>Whether a sphere is within the light's reach, and not wholly behind a spot.</summary>
    internal bool Reaches(Vector3 center, float radius)
    {
        Vector3 at = center - Position;
        float reach = Radius + radius;
        return at.LengthSquared() < reach * reach && (Point || Vector3.Dot(at, Direction) > -radius);
    }
}

/// <summary>
/// Which local lights have shadow maps, and which layers they're in. Maps are kept while their lights stay as they are,
/// on screen or not, until others need their layers; of the lights a frame draws, those largest in the view come first,
/// the largest with high maps, as the game ranks them.
/// </summary>
internal sealed class LocalShadowMaps(int highLayers = LocalShadowMaps.HighLayers, int lowLayers = LocalShadowMaps.LowLayers)
{
    /// <summary>The maps' texels across: the game's at its high quality.</summary>
    internal const int HighSize = 512, LowSize = 256;

    /// <summary>How many of each there are: 72 MB together.</summary>
    internal const int HighLayers = 32, LowLayers = 160;

    /// <summary>The most lights with shadows in a frame (Scene/light.hlsl's local_shadows).</summary>
    internal const int Capacity = 160;

    /// <summary>How long a light's shadow takes to come in, or go, while the light is seen, in seconds.</summary>
    private const float FadeSeconds = 0.3f;

    internal sealed class Map(LocalShadowView view)
    {
        internal readonly LocalShadowView View = view;

        /// <summary>The layers it was drawn into; none until it is.</summary>
        internal int[] Layers = [];

        internal bool High;

        internal bool Drawn => Layers.Length > 0;

        internal int Size => High ? HighSize : LowSize;

        /// <summary>What was cast into it (a hash of the casters and where they stand), and the coverage that was checked against.</summary>
        internal ulong Casters;
        internal long Checked = -1;

        /// <summary>Whether something cast into it moves, and when it was drawn, on the animations' clock.</summary>
        internal bool Moves;
        internal double DrawnAt;

        /// <summary>How much of its shadow shows.</summary>
        internal float Strength;

        // The frame it was last wanted in, seen in, and the last its strength was stepped in, and whether it's
        // wanted with a high map.
        internal long Wanted = -1, Seen = -1, Faded = -1;
        internal bool WantsHigh;
    }

    private readonly Dictionary<LocalShadowView, Map> maps = [];
    private readonly Stack<int> freeHigh = new(Enumerable.Range(0, highLayers).Reverse()), freeLow = new(Enumerable.Range(0, lowLayers).Reverse());
    private readonly List<(float Priority, int Light, LocalShadowView View)> ranked = [];
    private readonly List<Map> wanted = [];
    // The lights the last frame drew without a shadow, which one given a map fades in over; and this frame's.
    private HashSet<LocalShadowView> plain = [], plainNow = [];
    private long frame;

    /// <summary>The lights to have shadows this frame, the first to be drawn first.</summary>
    internal IReadOnlyList<Map> Wanted => wanted;

    internal int Count => maps.Count;

    /// <summary>How large a light is in the view, as the game ranks it: past a half, it's given a high map.</summary>
    internal static float Priority(in LocalLight light, Vector3 eye, float tangent) =>
        MathF.Min(light.Radius / MathF.Max(tangent * Vector3.Distance(light.Position, eye), 1e-4f), 10000) * (light.Shadow.Preferred ? 2 : 1);

    /// <summary>Whether a light casts shadows as far from the camera as it is.</summary>
    internal static bool Casts(in LocalLight light, Vector3 eye) => light.Shadow.Casters != LocalShadowCasters.None
        && light.Type != LocalLightType.Capsule
        && LocalLight.DistanceFade(light.Shadow.FadeDistance, Vector3.Distance(light.Position, eye)) > 0;

    /// <summary>
    /// Picks the lights with shadows of those a frame draws, for a camera at <paramref name="eye"/> whose view is
    /// <paramref name="tangent"/> wide (the tangent of half its angle), as far as the layers go.
    /// </summary>
    internal void Pick(ReadOnlySpan<LocalLight> lights, Vector3 eye, float tangent)
    {
        frame++;
        ranked.Clear();
        wanted.Clear();
        for (int i = 0; i < lights.Length; i++)
            if (Casts(lights[i], eye))
                ranked.Add((Priority(lights[i], eye, tangent), i, LocalShadowView.Of(lights[i])));
        ranked.Sort(static (a, b) => b.Priority != a.Priority ? b.Priority.CompareTo(a.Priority) : a.Light.CompareTo(b.Light));
        int high = highLayers, low = lowLayers;
        foreach (var (priority, i, view) in ranked)
        {
            Map? map = maps.GetValueOrDefault(view);
            if (map is not null)
                map.Seen = frame;
            if (map?.Wanted == frame || wanted.Count == Capacity)
                continue;
            int faces = view.Faces;
            // One with a high map keeps it a little further, so a light at the edge isn't drawn over and over.
            bool asHigh = !lights[i].Shadow.LowOnly && priority > (map is { Drawn: true, High: true } ? 0.4f : 0.5f) && high >= faces;
            if (!asHigh && low < faces)
                continue;
            if (asHigh)
                high -= faces;
            else
                low -= faces;
            if (map is null)
                maps.Add(view, map = new Map(view) { Seen = frame });
            map.Wanted = frame;
            map.WantsHigh = asHigh;
            wanted.Add(map);
        }
    }

    /// <summary>
    /// Layers to draw a wanted map into, at the size it's wanted at: its own if it has them, or free ones, or those of
    /// the map seen longest ago that this frame doesn't want. False while there are none.
    /// </summary>
    internal bool Take(Map map)
    {
        if (map.Drawn && map.High == map.WantsHigh)
            return true;
        Stack<int> free = map.WantsHigh ? freeHigh : freeLow;
        int faces = map.View.Faces;
        while (free.Count < faces)
        {
            Map? oldest = null;
            foreach (Map other in maps.Values)
                if (other.Wanted != frame && other.Drawn && other.High == map.WantsHigh && (oldest is null || other.Seen < oldest.Seen))
                    oldest = other;
            if (oldest is null)
                return false;
            Remove(oldest);
        }
        Free(map);
        map.High = map.WantsHigh;
        map.Layers = new int[faces];
        for (int i = 0; i < faces; i++)
            map.Layers[i] = free.Pop();
        return true;
    }

    /// <summary>
    /// The frame's maps are drawn: each light's shadow a step further in, or out for one no longer wanted.
    /// <paramref name="seconds"/> since the last frame; nought for one on its own, which has them whole.
    /// </summary>
    internal void Finish(float seconds)
    {
        float step = seconds > 0 ? seconds / FadeSeconds : 1;
        plainNow.Clear();
        foreach (var (_, _, view) in ranked)
        {
            Map? map = maps.GetValueOrDefault(view);
            // Lights that share a map take one step.
            if (map is { Drawn: true } && map.Faded != frame)
            {
                map.Faded = frame;
                // One never seen without its shadow has it at once.
                map.Strength = map.Wanted != frame ? MathF.Max(map.Strength - step, 0)
                    : map.Strength == 0 && !plain.Contains(view) ? 1 : MathF.Min(map.Strength + step, 1);
            }
            if (map is not { Drawn: true, Strength: > 0 })
                plainNow.Add(view);
        }
        (plain, plainNow) = (plainNow, plain);
        // What was wanted and never drawn holds nothing.
        foreach (var (_, map) in maps)
            if (!map.Drawn && map.Wanted != frame)
                maps.Remove(map.View);
    }

    /// <summary>The map a light's shadow is read from this frame; null for one without.</summary>
    internal Map? Of(in LocalLight light, Vector3 eye) =>
        Casts(light, eye) && maps.TryGetValue(LocalShadowView.Of(light), out Map? map) && map is { Drawn: true, Strength: > 0 } ? map : null;

    /// <summary>Lets go of every map.</summary>
    internal void Clear()
    {
        foreach (Map map in maps.Values)
            Free(map);
        maps.Clear();
        wanted.Clear();
        ranked.Clear();
        plain.Clear();
    }

    private void Remove(Map map)
    {
        Free(map);
        maps.Remove(map.View);
    }

    private void Free(Map map)
    {
        foreach (int layer in map.Layers)
            (map.High ? freeHigh : freeLow).Push(layer);
        map.Layers = [];
    }
}
