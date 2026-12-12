using System.Buffers.Binary;
using System.Numerics;

namespace HikariHopper.Games.Gta5.Rendering;

/// <summary>
/// GTA V's traffic distant lights (its CDistantLights2): the headlights and tail-lights of the traffic it shows far off
/// along its roads at night, from common:/data/levels/gta5/distantlights_hd.dat's road groups, laid out again each frame
/// from the time and the camera as the game lays them out, and drawn by Gta5/distant_lights.wgsl as the distant LOD lights
/// are. Nothing nearer than the cars' level of detail distance (500 m), where the game has real traffic.
/// </summary>
internal sealed class GtaTrafficLights
{
    public static GtaTrafficLights Empty { get; } = new([], [], []);

    /// <summary>A road group: its points, how dense and fast its traffic is, its lanes, where it starts along the road it was cut from, its seed.</summary>
    internal readonly record struct Group(Vector3 Centre, float Radius, int FirstPoint, int PointCount, int Density, int Speed, int Lanes, bool TwoWay,
        float DistanceOffset, int Seed, bool Inland);

    // 32 by 32 blocks of 512 m over the world, each its first group and how many: the coastal ones first, then the inland.
    internal readonly record struct Block(int X, int Y, int First, int Coastal, int Inland);

    public GtaTrafficLights(Vector3[] points, Group[] groups, Block[] blocks)
    {
        (Points, Groups, Blocks) = (points, groups, blocks);
        // Each point's segment to the next of its group, and each group's length: what the layout walks each frame.
        segments = new float[points.Length];
        lengths = new float[groups.Length];
        for (int g = 0; g < groups.Length; g++)
            for (int p = groups[g].FirstPoint; p < groups[g].FirstPoint + groups[g].PointCount - 1; p++)
            {
                segments[p] = Vector3.Distance(points[p], points[p + 1]);
                lengths[g] += segments[p];
            }
    }

    private readonly float[] segments, lengths;

    // What a group's traffic is that doesn't change with the time: each direction's spacing and speed (from its seed),
    // its lanes across, the way against its forward traffic, its lane width across that, and its middle. Worked out
    // again only for other settings.
    private readonly record struct Road(float SpacingForward, float SpacingBackward, float SpeedForward, float SpeedBackward, Vector4 Scalars,
        Vector3 Against, Vector3 Across, Vector2 Middle);

    private Road[] roads = [];
    private GtaCoronaVisuals? roadsFor;

    private Road[] Roads(GtaCoronaVisuals visuals)
    {
        if (ReferenceEquals(roadsFor, visuals))
            return roads;
        var built = new Road[Groups.Length];
        float rs = visuals.TrafficRandomizeSpacing, rv = visuals.TrafficRandomizeSpeed;
        for (int g = 0; g < Groups.Length; g++)
        {
            Group group = Groups[g];
            int perDirection = group.TwoWay ? (group.Lanes + 1) / 2 : group.Lanes;
            int lanes = Math.Max(1, perDirection);
            var random = new MthRandom(group.Seed);
            float u0 = random.Float(), u1 = random.Float(), u2 = random.Float(), u3 = random.Float();
            float baseSpacing = VehicleSpacing[Math.Clamp(group.Density, 0, 15)];
            float speed = visuals.TrafficSpeeds[Math.Clamp(group.Speed, 0, 3)];
            Vector3 first = Points[group.FirstPoint], end = Points[group.FirstPoint + group.PointCount - 1];
            Vector3 against = Vector3.Normalize(first - end);
            built[g] = new Road(
                baseSpacing / (lanes * float.Lerp(.4f * (1 - rs), .4f * (1 + rs), u0)) * visuals.TrafficSpacing,
                baseSpacing / (lanes * float.Lerp(.4f * (1 - rs), .4f * (1 + rs), u1)) * visuals.TrafficSpacing,
                speed * float.Lerp(1 - rv, 1 + rv, u2) * visuals.TrafficSpeed,
                -speed * float.Lerp(1 - rv, 1 + rv, u3) * visuals.TrafficSpeed,
                LaneScalars[Math.Clamp(perDirection, 1, 4) - 1],
                against,
                LaneWidth * new Vector3(-against.Y, against.X, 0),
                new Vector2((first.X + end.X) / 2, (first.Y + end.Y) / 2));
        }
        (roads, roadsFor) = (built, visuals);
        return roads;
    }

    public Vector3[] Points { get; }

    public Group[] Groups { get; }

    public Block[] Blocks { get; }

    private const int BlockCount = 32;
    private const float BlockSize = 512, WorldMin = -8192;

    /// <summary>The road groups of a distantlights_hd.dat: big-endian, but each group's seed, which the game reads as it is.</summary>
    /// <exception cref="InvalidDataException">It isn't one.</exception>
    public static GtaTrafficLights Read(byte[] bytes)
    {
        ReadOnlySpan<byte> data = bytes;
        const int tables = 8, table = BlockCount * BlockCount * 4;
        if (data.Length < tables + 3 * table)
            throw new InvalidDataException("Too short for distant lights.");
        int pointCount = BinaryPrimitives.ReadInt32BigEndian(data), groupCount = BinaryPrimitives.ReadInt32BigEndian(data[4..]);
        // Sized in 64 bits, so counts too large for the file can't wrap round to its size.
        const int pointsAt = tables + 3 * table;
        if (pointCount < 0 || groupCount < 0 || pointsAt + 6L * pointCount + 24L * groupCount != data.Length)
            throw new InvalidDataException("Distant lights' counts don't match its size.");
        int groupsAt = pointsAt + 6 * pointCount;
        int Table(int which, int index) => BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(tables + which * table + index * 4));
        short Short(int at) => BinaryPrimitives.ReadInt16BigEndian(bytes.AsSpan(at));
        var points = new Vector3[pointCount];
        for (int i = 0; i < pointCount; i++)
            points[i] = new Vector3(Short(pointsAt + 6 * i), Short(pointsAt + 6 * i + 2), Short(pointsAt + 6 * i + 4));
        var blocks = new List<Block>();
        var inland = new bool[groupCount];
        for (int x = 0; x < BlockCount; x++)
            for (int y = 0; y < BlockCount; y++)
            {
                int index = x * BlockCount + y, first = Table(0, index), coastal = Table(1, index), inlandCount = Table(2, index);
                if (coastal + inlandCount == 0)
                    continue;
                if (first < 0 || coastal < 0 || inlandCount < 0 || (long)first + coastal + inlandCount > groupCount)
                    throw new InvalidDataException("A distant lights block is out of its groups.");
                for (int g = first + coastal; g < first + coastal + inlandCount; g++)
                    inland[g] = true;
                blocks.Add(new Block(x, y, first, coastal, inlandCount));
            }
        var groups = new Group[groupCount];
        for (int i = 0; i < groupCount; i++)
        {
            int at = groupsAt + 24 * i;
            ushort properties = BinaryPrimitives.ReadUInt16BigEndian(data[(at + 12)..]);
            int first = Short(at + 8), count = Short(at + 10);
            if (first < 0 || count < 2 || first + count > pointCount)
                throw new InvalidDataException("A distant lights group is out of its points.");
            groups[i] = new Group(new Vector3(Short(at), Short(at + 2), Short(at + 4)), Short(at + 6), first, count, properties & 15, (properties >> 4) & 15,
                (properties >> 8) & 15, (properties & 1 << 12) != 0, BinaryPrimitives.ReadSingleBigEndian(data[(at + 16)..]),
                BinaryPrimitives.ReadInt32LittleEndian(data[(at + 20)..]), inland[i]);
        }
        return new GtaTrafficLights(points, [.. groups], [.. blocks]);
    }

    // The metres between cars by a road's density (gameconfig.xml's VehicleSpacing, the same in both editions at every
    // population density setting).
    private static readonly float[] VehicleSpacing = [1, 172, 150, 129, 110, 88, 55, 52, 45, 40, 34, 27, 22, 20, 19, 18];

    // Each lane count's four lanes across, in lane widths; a lane's width; how far from a car's middle its lights are
    // (half prop_distantcar_night's length).
    private static readonly Vector4[] LaneScalars = [new(0, .2f, 0, -.1f), new(1.1f, .2f, .9f, -.2f), new(-.22f, -2.15f, -.47f, 1.62f), new(-3.04f, -.64f, 1.32f, 3.32f)];
    private const float LaneWidth = 3, CarHalfLength = 2.5684f;

    /// <summary>The most lights the game places a frame, and how far the blocks it places them in reach.</summary>
    internal const int Capacity = 6000;
    internal const float BlockReach = 2500, CarLodDistance = 500;

    /// <summary>
    /// The traffic's lights at <paramref name="seconds"/> on the game's timer for a camera at <paramref name="eye"/>, into
    /// <paramref name="into"/> (cleared first), as GtaDistantLights.Light of the traffic's kind: the groups of the blocks
    /// within reach that the view can see (the inland ones only with the camera high enough), each direction's cars spaced
    /// and moving by the road, in their lanes, a light ahead of or behind each, white coming, red going; those nearer than
    /// the cars' level of detail distance left out, though counted, as the game draws them black. None by day.
    /// </summary>
    /// <param name="inView">Whether a sphere (centre, radius) can be seen.</param>
    public void Layout(List<GtaDistantLights.Light> into, GtaCoronaVisuals visuals, Vector3 eye, double seconds, float hours, Func<Vector3, float, bool> inView)
    {
        into.Clear();
        float fade = GtaDistantLights.HourFade(hours, visuals.DistantLightHours.X, visuals.DistantLightHours.Y);
        if (fade <= 0 || Groups.Length == 0)
            return;
        float inlandFade = MathF.Min(1, (eye.Z - visuals.TrafficInlandHeight) / 40);
        uint Colour(Vector3 colour, float scale)
        {
            Vector3 c = Vector3.Clamp(colour * scale, Vector3.Zero, Vector3.One) * 255;
            return 255u << 24 | (uint)c.X << 16 | (uint)c.Y << 8 | (uint)c.Z;
        }
        uint whiteCoastal = Colour(visuals.TrafficHeadlightColour, fade), redCoastal = Colour(visuals.TrafficTaillightColour, fade);
        uint whiteInland = Colour(visuals.TrafficHeadlightColour, fade * inlandFade), redInland = Colour(visuals.TrafficTaillightColour, fade * inlandFade);
        int placed = 0;
        double t = seconds + 10000;
        Road[] roadValues = Roads(visuals);
        foreach (Block block in Blocks)
        {
            if (placed >= Capacity)
                break;
            // The block's box, as the game sizes it in height, within reach.
            var low = new Vector3(WorldMin + BlockSize * block.X, WorldMin + BlockSize * block.Y, 20 - 716.8f);
            Vector3 high = low + new Vector3(BlockSize, BlockSize, 2 * 716.8f);
            if (Vector3.Distance(Vector3.Clamp(eye, low, high), eye) > BlockReach)
                continue;
            int last = block.First + block.Coastal + (inlandFade > 0 ? block.Inland : 0);
            for (int g = block.First; g < last && placed < Capacity; g++)
            {
                Group group = Groups[g];
                if (!inView(group.Centre, group.Radius))
                    continue;
                bool inland = g >= block.First + block.Coastal;
                Place(group, roadValues[g], lengths[g], inland ? whiteInland : whiteCoastal, inland ? redInland : redCoastal);
            }
        }

        void Place(Group group, Road road, float length, uint white, uint red)
        {
            float spacingForward = road.SpacingForward, spacingBackward = road.SpacingBackward;
            var (forwardSet, forwardOffset) = Phase(road.SpeedForward, spacingForward, false);
            var (backwardSet, backwardOffset) = Phase(road.SpeedBackward, spacingBackward, true);
            Vector3 across = road.Across;
            Vector2 middle = road.Middle - new Vector2(eye.X, eye.Y);
            bool away = Vector2.Dot(middle, new Vector2(road.Against.X, road.Against.Y)) < 0;
            Vector4 forwardLanes = Rotate(road.Scalars, forwardSet, false), backwardLanes = Rotate(road.Scalars, backwardSet, true);
            if (group.TwoWay)
            {
                Along(group, length, forwardOffset, spacingForward, away ? red : white, new Vector4(2) + forwardLanes, across, 1, away);
                Along(group, length, backwardOffset, spacingBackward, away ? white : red, -new Vector4(2) - backwardLanes, across, -1, !away);
            }
            else
                Along(group, length, forwardOffset, spacingForward, away ? red : white, forwardLanes, across, 1, away);

            // Which set of four cars it's at, and where its first is: the time since a point the pieces of a cut road agree on.
            (int Set, float Offset) Phase(float velocity, float spacing, bool backward)
            {
                // As far as it went: the game's (t - offset / speed) * speed, which stopped traffic (no speed) can't divide by.
                double travelled = t * velocity - group.DistanceOffset;
                double sets = travelled / (4 * spacing);
                double set = 4 * (sets - Math.Truncate(sets)), into = 4 * sets - Math.Truncate(4 * sets);
                if (backward)
                {
                    set += 4;
                    into += 1;
                }
                return ((int)Math.Floor(set) & 3, (float)(into * spacing));
            }
        }

        // A car keeps its lane as its set of four comes round; the backward lanes' second case as the game has it.
        static Vector4 Rotate(Vector4 k, int set, bool backward) => set switch
        {
            1 => backward ? new Vector4(k.W, k.X, k.Y, k.X) : new Vector4(k.W, k.X, k.Y, k.Z),
            2 => new Vector4(k.Z, k.W, k.X, k.Y),
            3 => new Vector4(k.Y, k.Z, k.W, k.X),
            _ => k,
        };

        // One direction's lights along a group, from its first car's offset, a spacing apart.
        void Along(Group group, float length, float offset, float spacing, uint colour, Vector4 scalars, Vector3 across, float direction, bool travellingAway)
        {
            if (spacing <= 0 || MathF.Ceiling((length - offset) / spacing) <= 0)
                return;
            Vector3 up = new(0, 0, visuals.TrafficZOffset);
            Span<Vector3> lane = [across * scalars.X + up, across * scalars.Y + up, across * scalars.Z + up, across * scalars.W + up];
            int extra = (int)MathF.Truncate(offset / spacing);
            int shift = 4 - extra % 4;
            float s = offset - extra * spacing;
            int segment = 0;
            float segmentStart = 0;
            for (int car = 0; s < length && placed < Capacity; car++, s += spacing)
            {
                float segmentLength = segments[group.FirstPoint + segment];
                while (s >= segmentStart + segmentLength && segment < group.PointCount - 2)
                {
                    segmentStart += segmentLength;
                    segment++;
                    segmentLength = segments[group.FirstPoint + segment];
                }
                Vector3 a = Points[group.FirstPoint + segment], b = Points[group.FirstPoint + segment + 1];
                if (s >= segmentStart + segmentLength)
                    break;
                Vector3 along = segmentLength > 0 ? (b - a) / segmentLength : Vector3.UnitX;
                Vector3 position = a + along * (s - segmentStart) + lane[(car + shift) % 4];
                Vector3 light = position + (travellingAway ? -CarHalfLength : CarHalfLength) * direction * along;
                placed++;
                // Within the cars' level of detail distance it's drawn black: left out.
                if (Vector3.DistanceSquared(light, eye) > CarLodDistance * CarLodDistance)
                    into.Add(new GtaDistantLights.Light(light, colour, GtaDistantLights.KindTraffic));
            }
        }
    }

    /// <summary>RAGE's multiply-with-carry random numbers, as the game seeds them per group.</summary>
    internal struct MthRandom
    {
        private uint s0, s1;

        public MthRandom(int seed)
        {
            uint value = unchecked((uint)seed);
            s0 = value == 0 ? 1 : value;
            s1 = BitOperations.RotateLeft(value, 16) ^ value;
        }

        private int Next()
        {
            ulong x = 1557985959UL * s0 + s1;
            s0 = (uint)x;
            s1 = (uint)(x >> 32);
            return (int)(s0 & 0x7FFFFFFF);
        }

        public float Float() => (Next() & 0x7FFFFF) / (float)(1 << 23);
    }
}
