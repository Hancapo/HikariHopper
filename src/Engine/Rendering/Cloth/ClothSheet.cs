using System.Numerics;

namespace HikariHopper.Rendering.Cloth;

/// <summary>Two of a cloth's particles kept at a distance from each other.</summary>
/// <param name="Length">How far apart they are at rest.</param>
/// <param name="Share">How much of what sets them right <paramref name="A"/> moves by; <paramref name="B"/> has the rest.</param>
/// <param name="Compression">How much of being too close is set right, where being too far is in full: cloth folds more easily than it stretches.</param>
internal readonly record struct ClothEdge(int A, int B, float Length, float Share = .5f, float Compression = .25f);

/// <summary>What a cloth is besides its particles, as its game's file says.</summary>
/// <param name="Weight">How heavy it is to the wind, one for most.</param>
/// <param name="Force">A pull on it besides its weight, in metres a second squared, in the world's axes.</param>
/// <param name="Rises">Whether its weight pulls it up (an air dancer's).</param>
/// <param name="Sheltered">Whether it hangs indoors, out of the wind.</param>
/// <param name="Tube">Whether it's braced open (a windsock): it catches the wind.</param>
/// <param name="Light">Whether what's stretched over a frame is thin, and flutters with it (a parasol's top), rather than canvas.</param>
/// <param name="Still">Whether it keeps its shape until something hits it, which nothing does here (a cargo net, a fence).</param>
internal readonly record struct ClothTraits(float Weight = 1, Vector3 Force = default, bool Rises = false, bool Sheltered = false, bool Tube = false, bool Light = false, bool Still = false);

/// <summary>
/// A model's cloth, whichever game it's from: its particles as they rest, those pinned to the model first, the edges
/// between them and the triangles they make, and the model's vertices that follow them (<see cref="ClothSurface"/>). It
/// doesn't change; what moves of each copy of it is its <see cref="ClothMotion"/>.
/// </summary>
internal sealed class ClothSheet
{
    /// <param name="rest">The particles where the scene's vertices are, those pinned first.</param>
    /// <param name="edges">Those of particles that aren't there, or that hold nothing apart, are left out.</param>
    /// <param name="triangles">Its triangles' particles, three each.</param>
    /// <param name="blown">How much each particle is pushed out along its normal as the wind fills it (a windsock); none for a flat cloth.</param>
    public ClothSheet(Vector3[] rest, int pins, IEnumerable<ClothEdge> edges, int[] triangles, ClothTraits traits = default, float[]? blown = null)
    {
        Rest = rest;
        Pins = Math.Clamp(pins, 0, rest.Length);
        Triangles = triangles;
        Traits = traits == default ? new ClothTraits(Weight: 1) : traits;
        Blown = blown is not null && blown.Length == rest.Length && blown.Any(value => value > 0) ? blown : null;
        Edges = [.. edges.Where(edge => (uint)edge.A < (uint)rest.Length && (uint)edge.B < (uint)rest.Length && edge.A != edge.B
            && (edge.A >= Pins || edge.B >= Pins))];
        (Anchor, Reach) = Tethers();
        Neighbour = Neighbours();
        Vector3[] normals = new Vector3[rest.Length], along = new Vector3[rest.Length];
        Frames(rest, normals, along);
        (RestNormal, RestAlong) = (normals, along);
        Spread = Reach.DefaultIfEmpty().Max();
    }

    public Vector3[] Rest { get; }

    /// <summary>How many of the first particles are pinned to the model.</summary>
    public int Pins { get; }

    public ClothEdge[] Edges { get; }

    public int[] Triangles { get; }

    public ClothTraits Traits { get; }

    public float[]? Blown { get; }

    /// <summary>
    /// Whether anything moves it: one that waits to be hit keeps its shape, and so does one all pinned, or not pinned
    /// anywhere, which would fall for ever.
    /// </summary>
    public bool Moves => !Traits.Still && Pins > 0 && Pins < Rest.Length;

    /// <summary>Whether it covers a frame it's pinned to all over (an awning, a lorry's canvas) rather than hang by an edge of it.</summary>
    public bool Covers => Pins * 4 > Rest.Length;

    /// <summary>
    /// The pinned particle each one hangs from, the nearest by the edges, and how much cloth there is between them: it
    /// never gets further from it than that, however few times the edges are set right. Itself for one that hangs from none.
    /// </summary>
    public int[] Anchor { get; }

    public float[] Reach { get; }

    /// <summary>How far a particle can get from where it's pinned, at most.</summary>
    public float Spread { get; }

    /// <summary>The particle each one's turn about its normal is told by.</summary>
    public int[] Neighbour { get; }

    /// <summary>Which way each particle faces at rest, by the triangles about it, and the way across it to its neighbour.</summary>
    public Vector3[] RestNormal { get; }

    public Vector3[] RestAlong { get; }

    /// <summary>One when its triangles face the way the model's vertices on them do, minus one when they face the other way.</summary>
    public int Facing { get; private set; } = 1;

    /// <summary>The model's vertices that follow the cloth.</summary>
    public List<ClothSurface> Surfaces { get; } = [];

    /// <summary>
    /// Which way across the ground the cloth goes from where it's pinned, for a wind it streams out in; nothing for one
    /// that hangs straight down, or is pinned all round.
    /// </summary>
    public Vector2 Leeward => new Vector2(Away.X, Away.Y) is var across && across.Length() > .25f * Spread ? Vector2.Normalize(across) : default;

    /// <summary>
    /// Whether it's modelled hanging from what it's pinned by (a banner, a curtain, a flag down from a ceiling): it goes on
    /// hanging, whatever blows, and only sways, where one that streams from a pole goes with the wind, and the edge of one
    /// held out all round (a parasol's top) flutters.
    /// </summary>
    /// <param name="down">Which way is down in the scene, as it's placed: some of the map's flags lie flat in their file.</param>
    public bool Hangs(Vector3 down)
    {
        float drop = 0;
        for (int i = Pins; i < Rest.Length; i++)
        {
            Vector3 from = Rest[i] - Rest[Anchor[i]];
            drop += Vector3.Dot(from, down) / Math.Max(from.Length(), 1e-6f);
        }
        return Pins > 0 && drop > Down * (Rest.Length - Pins);
    }

    // How straight down each particle is from the pin it hangs from, one for straight down, at least for a cloth that hangs.
    private const float Down = .7f;

    // From the middle of what's pinned to the middle of what isn't.
    private Vector3 Away
    {
        get
        {
            if (Pins == 0 || Pins == Rest.Length)
                return default;
            Vector3 pinned = default, loose = default;
            for (int i = 0; i < Rest.Length; i++)
                if (i < Pins)
                    pinned += Rest[i];
                else
                    loose += Rest[i];
            return loose / (Rest.Length - Pins) - pinned / Pins;
        }
    }

    // Dijkstra's from every pinned particle at once.
    private (int[] Anchor, float[] Reach) Tethers()
    {
        var anchor = new int[Rest.Length];
        var reach = new float[Rest.Length];
        var from = new List<(int To, float Length)>[Rest.Length];
        for (int i = 0; i < from.Length; i++)
            from[i] = [];
        foreach (ClothEdge edge in Edges)
        {
            from[edge.A].Add((edge.B, edge.Length));
            from[edge.B].Add((edge.A, edge.Length));
        }
        var next = new PriorityQueue<int, float>();
        for (int i = 0; i < Rest.Length; i++)
        {
            anchor[i] = i;
            reach[i] = i < Pins ? 0 : float.MaxValue;
            if (i < Pins)
                next.Enqueue(i, 0);
        }
        while (next.TryDequeue(out int at, out float far))
        {
            if (far > reach[at])
                continue;
            foreach (var (to, length) in from[at])
                if (far + length < reach[to])
                {
                    reach[to] = far + length;
                    anchor[to] = anchor[at];
                    next.Enqueue(to, reach[to]);
                }
        }
        for (int i = 0; i < reach.Length; i++)
            if (reach[i] == float.MaxValue)
                reach[i] = 0;
        return (anchor, reach);
    }

    // The triangles' corner furthest from each particle, which the least error in turns it.
    private int[] Neighbours()
    {
        var neighbour = new int[Rest.Length];
        var far = new float[Rest.Length];
        for (int i = 0; i < neighbour.Length; i++)
            neighbour[i] = i;
        for (int t = 0; t + 2 < Triangles.Length; t += 3)
            for (int corner = 0; corner < 3; corner++)
            {
                int at = Triangles[t + corner], to = Triangles[t + (corner + 1) % 3];
                float away = Vector3.DistanceSquared(Rest[at], Rest[to]);
                if (away > far[at])
                    (neighbour[at], far[at]) = (to, away);
            }
        return neighbour;
    }

    /// <summary>Which way each particle faces where they are now, and the way across it to its neighbour, both of length one.</summary>
    public void Frames(ReadOnlySpan<Vector3> at, Span<Vector3> normals, Span<Vector3> along)
    {
        normals.Clear();
        for (int t = 0; t + 2 < Triangles.Length; t += 3)
        {
            int a = Triangles[t], b = Triangles[t + 1], c = Triangles[t + 2];
            Vector3 face = Vector3.Cross(at[b] - at[a], at[c] - at[a]);
            normals[a] += face;
            normals[b] += face;
            normals[c] += face;
        }
        for (int i = 0; i < normals.Length; i++)
        {
            Vector3 normal = Direction(normals[i], Vector3.UnitZ);
            Vector3 to = at[Neighbour[i]] - at[i];
            normals[i] = normal;
            along[i] = Direction(to - normal * Vector3.Dot(normal, to), Direction(Vector3.Cross(normal, MathF.Abs(normal.X) < .9f ? Vector3.UnitX : Vector3.UnitY), Vector3.UnitX));
        }
    }

    private static Vector3 Direction(Vector3 value, Vector3 otherwise)
    {
        float length = value.Length();
        return length > 1e-12f ? value / length : otherwise;
    }

    /// <summary>Has a run of the scene's vertices follow the particles they were made from, one each.</summary>
    /// <param name="particles">The particle of each vertex.</param>
    public void Follow(int firstVertex, ReadOnlySpan<SurfaceVertex> vertices, ReadOnlySpan<int> particles)
    {
        var follows = new ClothFollow[vertices.Length];
        for (int i = 0; i < follows.Length; i++)
            follows[i] = Bind(vertices[i], particles[i], particles[i], particles[i], 1, 0);
        if (follows.Sum(follow => follow.Normal.Z) < 0)
            Facing = -1;
        Surfaces.Add(new ClothSurface(firstVertex, follows));
    }

    /// <summary>
    /// Has a run of the scene's vertices follow the nearest of the cloth's triangles, as another level of detail's do;
    /// false, following none, when one of them is further than <paramref name="within"/> from it.
    /// </summary>
    public bool FollowNearest(int firstVertex, ReadOnlySpan<SurfaceVertex> vertices, float within)
    {
        var follows = new ClothFollow[vertices.Length];
        for (int i = 0; i < follows.Length; i++)
        {
            float nearest = float.MaxValue, wa = 0, wb = 0;
            int triangle = -1;
            for (int t = 0; t + 2 < Triangles.Length; t += 3)
            {
                (float a, float b) = Nearest(vertices[i].Position, Rest[Triangles[t]], Rest[Triangles[t + 1]], Rest[Triangles[t + 2]]);
                Vector3 on = Rest[Triangles[t]] * a + Rest[Triangles[t + 1]] * b + Rest[Triangles[t + 2]] * (1 - a - b);
                float away = Vector3.DistanceSquared(on, vertices[i].Position);
                if (away < nearest)
                    (nearest, triangle, wa, wb) = (away, t, a, b);
            }
            if (triangle < 0 || nearest > within * within)
                return false;
            follows[i] = Bind(vertices[i], Triangles[triangle], Triangles[triangle + 1], Triangles[triangle + 2], wa, wb);
        }
        Surfaces.Add(new ClothSurface(firstVertex, follows));
        return true;
    }

    // Where a vertex is and faces in the frame of the particle it follows most, for it to be put back there as that moves.
    private ClothFollow Bind(in SurfaceVertex vertex, int a, int b, int c, float wa, float wb)
    {
        float wc = 1 - wa - wb;
        int by = wa >= wb && wa >= wc ? a : wb >= wc ? b : c;
        Vector3 normal = RestNormal[by], along = RestAlong[by], side = Vector3.Cross(normal, along);
        Vector3 In(Vector3 value) => new(Vector3.Dot(value, along), Vector3.Dot(value, side), Vector3.Dot(value, normal));
        Vector3 on = Rest[a] * wa + Rest[b] * wb + Rest[c] * wc;
        return new ClothFollow(a, b, c, wa, wb, by, In(vertex.Position - on), In(vertex.Normal), In(vertex.Tangent.AsVector3()));
    }

    /// <summary>The weights of a triangle's first two corners at its point nearest to another (Ericson's, by its regions).</summary>
    internal static (float A, float B) Nearest(Vector3 point, Vector3 a, Vector3 b, Vector3 c)
    {
        Vector3 ab = b - a, ac = c - a, ap = point - a;
        float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
        if (d1 <= 0 && d2 <= 0)
            return (1, 0);
        Vector3 bp = point - b;
        float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
        if (d3 >= 0 && d4 <= d3)
            return (0, 1);
        float vc = d1 * d4 - d3 * d2;
        if (vc <= 0 && d1 >= 0 && d3 <= 0)
            return (1 - d1 / (d1 - d3), d1 / (d1 - d3));
        Vector3 cp = point - c;
        float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
        if (d6 >= 0 && d5 <= d6)
            return (0, 0);
        float vb = d5 * d2 - d1 * d6;
        if (vb <= 0 && d2 >= 0 && d6 <= 0)
            return (1 - d2 / (d2 - d6), 0);
        float va = d3 * d6 - d5 * d4;
        if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0)
            return (0, 1 - (d4 - d3) / (d4 - d3 + (d5 - d6)));
        float sum = va + vb + vc;
        return sum > 0 ? (va / sum, vb / sum) : (1, 0);
    }
}

/// <summary>A run of a scene's vertices that follow a cloth.</summary>
internal sealed record ClothSurface(int FirstVertex, ClothFollow[] Follows);

/// <summary>
/// How a vertex follows a cloth: the three particles it's between and the first two's weights, the one whose frame it turns
/// with, and its offset from between them, its normal and its tangent in that frame.
/// </summary>
internal readonly record struct ClothFollow(int A, int B, int C, float WeightA, float WeightB, int By, Vector3 Offset, Vector3 Normal, Vector3 Tangent);
