using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using HikariHopper.Gpu;
using HikariHopper.Rendering;
using Buffer = HikariHopper.Gpu.Buffer;
using Texture = HikariHopper.Gpu.Texture;

namespace HikariHopper.Games.Rdr2.Rendering;

/// <summary>
/// The ambient boxes round the camera (<see cref="Rdr2AmbientBox"/>), as the surfaces read them (Rdr2/ambient_boxes.hlsl):
/// their cells side by side in two textures, and a list of them by the ground they stand on. Read and put together in the
/// background, again each time the camera has moved on a little.
/// </summary>
/// <param name="readBoxes">Every box of the game's.</param>
/// <param name="readZone">A zone's cells by their names; null where it can't be read.</param>
internal sealed class Rdr2AmbientBoxes : IDisposable
{
    /// <summary>The textures' size, in cells.</summary>
    internal const int Width = 128, Depth = 64;

    /// <summary>How far off a box is still seen: it fades out over the last 20 m.</summary>
    internal const float Seen = 110;

    // How far the camera moves before they're put together again: what's put together covers that much more.
    private const float Step = 12;
    // The ground's squares, and how many a side.
    private const float Square = 4;
    private const int Squares = 64;
    /// <summary>The list's parts, in bytes: where it's about and how many boxes; each square's; each box's.</summary>
    internal const int HeadBytes = 32, SquareBytes = Squares * Squares * 4, BoxBytes = 12 * 16;

    private const int MostBoxes = 640, MostListed = 32 * 1024;
    /// <summary>The list's size, whatever it holds.</summary>
    internal const int Bytes = HeadBytes + SquareBytes + MostBoxes * BoxBytes + MostListed * 4;

    // The zones read lately, kept for the next time.
    private const int ZonesKept = 24;

    private readonly Queue queue;
    private readonly Func<IReadOnlyList<Rdr2AmbientBox>> readBoxes;
    private readonly Func<int, IReadOnlyDictionary<string, Rdr2AmbientCells>?> readZone;
    private readonly Texture sides, ends;
    // Used by one task at a time.
    private readonly List<(int Zone, IReadOnlyDictionary<string, Rdr2AmbientCells>? Cells)> zones = [];
    private IReadOnlyList<Rdr2AmbientBox>? boxes;
    private Task<Packed?>? packing;
    private Vector2? middle;

    internal Rdr2AmbientBoxes(ViewportRenderer renderer, Func<IReadOnlyList<Rdr2AmbientBox>> readBoxes, Func<int, IReadOnlyDictionary<string, Rdr2AmbientCells>?> readZone)
    {
        (queue, this.readBoxes, this.readZone) = (renderer.Queue, readBoxes, readZone);
        Texture Made() => renderer.Device.CreateTexture(new TextureDescriptor
        {
            Usage = TextureUsage.TextureBinding | TextureUsage.CopyDst,
            Dimension = TextureDimension.D3,
            Size = new Extent3D(Width, Width, Depth),
            Format = TextureFormat.RG11B10Ufloat,
        });
        (sides, ends) = (Made(), Made());
        (Sides, Ends) = (sides.CreateView(), ends.CreateView());
        // Nought until the first are put together: no boxes.
        List = renderer.Device.CreateBuffer(new BufferDescriptor { Size = Bytes, Usage = BufferUsage.Storage | BufferUsage.CopyDst });
    }

    internal Buffer List { get; }

    internal TextureView Sides { get; }

    internal TextureView Ends { get; }

    /// <summary>How many boxes there are round the camera; for tests.</summary>
    internal int Count { get; private set; }

    // Those round the camera that only interiors take.
    private IReadOnlyList<Rdr2AmbientBox> rooms = [];

    /// <summary>How far a place is into an interior: one in its boxes, less as they fade out, nought outside.</summary>
    internal float Indoors(Vector3 place) => rooms.Count == 0 ? 0 : rooms.Max(box => box.Held(place));

    /// <summary>Whether they're being read or put together.</summary>
    internal bool Busy => packing is not null;

    /// <summary>Takes in what's been put together, and starts again once the camera has moved on.</summary>
    internal void Update(Vector3 eye)
    {
        if (packing is { IsCompleted: true })
        {
            if (packing.GetAwaiter().GetResult() is { } packed)
            {
                Count = packed.Count;
                rooms = packed.Rooms;
                queue.WriteBuffer(List, 0, (ReadOnlySpan<byte>)packed.List);
                if (packed.Layers > 0)
                    foreach (var (texture, data) in ((Texture, byte[])[])[(sides, packed.Sides), (ends, packed.Ends)])
                        queue.WriteTexture(new TexelCopyTextureInfo { Texture = texture, Aspect = TextureAspect.All }, data,
                            new TexelCopyBufferLayout { BytesPerRow = Width * 4, RowsPerImage = Width }, new Extent3D(Width, Width, (uint)packed.Layers));
            }
            packing = null;
        }
        var at = new Vector2(eye.X, eye.Y);
        if (packing is not null || middle is { } last && Vector2.Distance(at, last) < Step)
            return;
        middle = at;
        packing = Task.Run(() => PackAt(eye));
    }

    private Packed? PackAt(Vector3 eye)
    {
        try
        {
            boxes ??= readBoxes();
            Rdr2AmbientBox[] near = [.. boxes.Select(box => (Box: box, Away: Vector3.Distance(box.Position, eye)))
                .Where(box => box.Away < Seen + Step * 2).OrderBy(box => box.Away).Select(box => box.Box)];
            return Pack(near, new(eye.X, eye.Y), CellsOf) with { Rooms = [.. near.Where(box => box.Inside && !box.Outside)] };
        }
        // The world may be closed meanwhile.
        catch (Exception error) when (error is IOException or InvalidDataException or NotSupportedException or ArgumentException or ObjectDisposedException)
        {
            return null;
        }
    }

    private Rdr2AmbientCells? CellsOf(Rdr2AmbientBox box, int half)
    {
        int found = zones.FindIndex(zone => zone.Zone == box.Zone);
        var zone = found >= 0 ? zones[found] : (box.Zone, readZone(box.Zone));
        if (found >= 0)
            zones.RemoveAt(found);
        else if (zones.Count >= ZonesKept)
            zones.RemoveAt(0);
        zones.Add(zone);
        return zone.Item2 is { } cells && cells.TryGetValue($"{box.Cells}_{half}", out Rdr2AmbientCells own)
            && (own.X, own.Y, own.Z) == box.Size && own.Data.Length >= own.X * own.Y * own.Z * 4 ? own : null;
    }

    /// <summary>Boxes put together: the list, then the cells of as many layers of the textures as they take.</summary>
    internal sealed record Packed(int Count, byte[] List, byte[] Sides, byte[] Ends, int Layers)
    {
        public IReadOnlyList<Rdr2AmbientBox> Rooms { get; init; } = [];
    }

    /// <summary>Puts boxes together, nearest first, leaving out what there's no room for.</summary>
    internal static Packed Pack(IReadOnlyList<Rdr2AmbientBox> near, Vector2 eye, Func<Rdr2AmbientBox, int, Rdr2AmbientCells?> cellsOf)
    {
        var read = new List<(Rdr2AmbientBox Box, Rdr2AmbientCells Sides, Rdr2AmbientCells Ends)>();
        foreach (Rdr2AmbientBox box in near)
            if (read.Count < MostBoxes && cellsOf(box, 0) is { } first && cellsOf(box, 1) is { } second)
                read.Add((box, first, second));
        (int X, int Y, int Z)[] places = Places([.. read.Select(box => box.Box.Size)], out int layers);
        var (sides, ends) = (new byte[layers * Width * Width * 4], new byte[layers * Width * Width * 4]);
        for (int i = 0; i < places.Length; i++)
        {
            Copy(read[i].Sides, places[i], sides);
            Copy(read[i].Ends, places[i], ends);
        }
        // The later goes over the earlier.
        int[] order = [.. Enumerable.Range(0, places.Length).OrderBy(i => read[i].Box.Upper).ThenBy(i => read[i].Box.Order)];

        var list = new byte[Bytes];
        // About whole metres, which floats hold to the last bit.
        var corner = new Vector2(MathF.Floor(eye.X), MathF.Floor(eye.Y)) - new Vector2(Squares * Square / 2);
        Span<float> head = MemoryMarshal.Cast<byte, float>(list.AsSpan(0, HeadBytes));
        (head[0], head[1], head[2], head[3]) = (corner.X, corner.Y, 1 / Square, order.Length);
        Span<Vector4> values = MemoryMarshal.Cast<byte, Vector4>(list.AsSpan(HeadBytes + SquareBytes, MostBoxes * BoxBytes));
        var standing = new List<int>[Squares * Squares];
        for (int n = 0; n < order.Length; n++)
        {
            Rdr2AmbientBox box = read[order[n]].Box;
            Write(box, places[order[n]], corner, values.Slice(n * (BoxBytes / 16), BoxBytes / 16));
            foreach (int square in Under(box, corner))
                (standing[square] ??= []).Add(n);
        }
        Span<uint> squares = MemoryMarshal.Cast<byte, uint>(list.AsSpan(HeadBytes, SquareBytes)), listed = MemoryMarshal.Cast<byte, uint>(list.AsSpan(Bytes - MostListed * 4));
        int next = 0;
        for (int i = 0; i < standing.Length; i++)
            if (standing[i] is { } those && next + those.Count <= MostListed && those.Count < 256)
            {
                squares[i] = (uint)(next << 8 | those.Count);
                foreach (int box in those)
                    listed[next++] = (uint)box;
            }
        return new Packed(order.Length, list, sides, ends, layers);
    }

    // A box as Rdr2/ambient_boxes.hlsl's Rdr2AmbientBox, its places from the list's corner at sea level.
    private static void Write(Rdr2AmbientBox box, (int X, int Y, int Z) place, Vector2 corner, Span<Vector4> to)
    {
        var from = new Vector3(corner, 0);
        Matrix4x4 turn = box.Rotation;
        Vector3 at = box.Position - from;
        ReadOnlySpan<Vector3> axes = [new(turn.M11, turn.M12, turn.M13), new(turn.M21, turn.M22, turn.M23), new(turn.M31, turn.M32, turn.M33)];
        for (int i = 0; i < 3; i++)
            to[i] = new Vector4(axes[i], -Vector3.Dot(axes[i], at)) / box.Half[i];
        Vector3 fade = Vector3.Max(box.Outer - box.Inner, new(1e-4f));
        to[3] = new(box.Outer, box.Power);
        to[4] = new(Vector3.One / fade, (box.Upper ? 1 : 0) + (box.Inside ? 2 : 0) + (box.Outside ? 4 : 0) + 8 * Math.Min(box.Planes.Count, 4));
        to[5] = new(place.X, place.Y, place.Z, box.Offset);
        to[6] = new(box.Size.X, box.Size.Y, box.Size.Z, 0);
        to[7] = new(at, 0);
        for (int i = 0; i < Math.Min(box.Planes.Count, 4); i++)
        {
            Vector4 plane = box.Planes[i];
            to[8 + i] = plane with { W = plane.W + Vector3.Dot(new(plane.X, plane.Y, plane.Z), from) };
        }
    }

    // How far past an interior's box the air is taken to be in it: between two rooms' boxes there's as much as a wall. As in
    // Rdr2/ambient_boxes.hlsl.
    private const float AirReach = 1.5f;

    // The squares a box stands on, all it fades out over with it.
    private static List<int> Under(Rdr2AmbientBox box, Vector2 corner)
    {
        Vector3 reach = box.Half * box.Outer + (box.Inside && !box.Outside ? new Vector3(AirReach) : default);
        Matrix4x4 turn = box.Rotation;
        var spread = new Vector2(MathF.Abs(turn.M11) * reach.X + MathF.Abs(turn.M21) * reach.Y + MathF.Abs(turn.M31) * reach.Z,
            MathF.Abs(turn.M12) * reach.X + MathF.Abs(turn.M22) * reach.Y + MathF.Abs(turn.M32) * reach.Z);
        Vector2 middle = new Vector2(box.Position.X, box.Position.Y) - corner, least = (middle - spread) / Square, most = (middle + spread) / Square;
        var under = new List<int>();
        // Its axes on the ground, for one turned off the squares'. One that leans is taken by its whole spread.
        bool upright = MathF.Abs(turn.M33) > .9999f;
        var (east, north) = (new Vector2(turn.M11, turn.M12), new Vector2(turn.M21, turn.M22));
        float slack = Square / 2 * (MathF.Abs(east.X) + MathF.Abs(east.Y));
        for (int y = Math.Max((int)MathF.Floor(least.Y), 0); y <= Math.Min((int)MathF.Floor(most.Y), Squares - 1); y++)
            for (int x = Math.Max((int)MathF.Floor(least.X), 0); x <= Math.Min((int)MathF.Floor(most.X), Squares - 1); x++)
            {
                Vector2 away = new Vector2(x + .5f, y + .5f) * Square - middle;
                if (!upright || MathF.Abs(Vector2.Dot(away, east)) <= reach.X + slack && MathF.Abs(Vector2.Dot(away, north)) <= reach.Y + slack)
                    under.Add(y * Squares + x);
            }
        return under;
    }

    /// <summary>
    /// Where boxes of these sizes go in the textures, as many of the first as fit, and how many layers they take: stacked
    /// on those as wide and as deep as them, those in rows, the deepest first; as low as they all fit.
    /// </summary>
    internal static (int X, int Y, int Z)[] Places((int X, int Y, int Z)[] sizes, out int layers)
    {
        for (int count = sizes.Length; ; count = count * 7 / 8)
        {
            int[] order = [.. Enumerable.Range(0, count).OrderByDescending(i => sizes[i].Y).ThenByDescending(i => sizes[i].X)];
            for (int high = 8; high <= Depth; high += 8)
                if (Stack(sizes, order, high) is { } places)
                {
                    layers = count == 0 ? 0 : order.Max(i => places[i].Z + sizes[i].Z);
                    return places;
                }
        }
    }

    // The places as many layers high at most; null where they don't fit.
    private static (int X, int Y, int Z)[]? Stack((int X, int Y, int Z)[] sizes, int[] order, int high)
    {
        var places = new (int X, int Y, int Z)[order.Length];
        var stacks = new List<(int X, int Y, int Wide, int Deep, int Top)>();
        int row = 0, deep = 0, along = 0;
        foreach (int i in order)
        {
            var (x, y, z) = sizes[i];
            int on = stacks.FindIndex(stack => stack.Wide >= x && stack.Deep >= y && stack.Top + z <= high);
            if (on >= 0)
            {
                var stack = stacks[on];
                places[i] = (stack.X, stack.Y, stack.Top);
                stacks[on] = stack with { Top = stack.Top + z };
                continue;
            }
            if (along + x > Width)
                (row, along, deep) = (row + deep, 0, 0);
            deep = Math.Max(deep, y);
            if (x > Width || row + deep > Width || z > high)
                return null;
            places[i] = (along, row, 0);
            stacks.Add((along, row, x, y, z));
            along += x;
        }
        return places;
    }

    private static void Copy(in Rdr2AmbientCells cells, (int X, int Y, int Z) place, byte[] to)
    {
        ReadOnlySpan<byte> from = cells.Data.Span;
        for (int z = 0; z < cells.Z; z++)
            for (int y = 0; y < cells.Y; y++)
            {
                ReadOnlySpan<byte> line = from.Slice((z * cells.Y + y) * cells.X * 4, cells.X * 4);
                Span<byte> own = to.AsSpan((((place.Z + z) * Width + place.Y + y) * Width + place.X) * 4, line.Length);
                if (cells.Floats)
                    line.CopyTo(own);
                else
                    for (int x = 0; x < line.Length; x += 4)
                        BinaryPrimitives.WriteUInt32LittleEndian(own[x..], Six[line[x]] | Six[line[x + 1]] << 11 | Five[line[x + 2]] << 22);
            }
    }

    // What an sRGB byte is as the GPU's small floats, of six and of five bits after the point.
    private static readonly uint[] Six = Small(6), Five = Small(5);

    private static uint[] Small(int bits) => [.. Enumerable.Range(0, 256).Select(value =>
    {
        float coded = value / 255f, light = coded <= .04045f ? coded / 12.92f : MathF.Pow((coded + .055f) / 1.055f, 2.4f);
        // As halves are, with fewer bits, rounded.
        return (uint)(BitConverter.HalfToUInt16Bits((Half)light) + (1 << (9 - bits))) >> (10 - bits);
    })];

    public void Dispose()
    {
        sides.Destroy();
        ends.Destroy();
        List.Destroy();
    }
}
