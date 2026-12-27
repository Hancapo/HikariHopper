using System.Numerics;
using CommonFury.Textures;
using HikariHopper.Gpu;
using HikariHopper.Rendering;
using Witfury.Textures;
using Witfury.Worlds;
using Buffer = HikariHopper.Gpu.Buffer;
using GpuFormat = HikariHopper.Gpu.TextureFormat;
using GpuDimension = HikariHopper.Gpu.TextureDimension;
using GpuTexture = HikariHopper.Gpu.Texture;

namespace HikariHopper.Games.Witness;

/// <summary>
/// Every lightmap of the island in one state of its doors and lights, packed into the layers of two atlases: the
/// compressed ones, about 300 MB, and the few kept plain. One mesh is placed many times, each with a lightmap of its own,
/// so a placement names its record here instead of its material binding a texture.
/// </summary>
internal sealed class WitnessLightmaps
{
    internal const int RecordBytes = 48;
    private const int CompressedSize = 4096, PlainSize = 1024;

    // One map in the atlas: its record, its layer and its place, in texels.
    private readonly record struct Place(int Record, LightmapAsset Map, int Layer, int X, int Y);

    private readonly List<Place> compressed, plain;
    private readonly Vector4[] records;
    private readonly int compressedLayers, plainLayers;
    private int nextLayer;

    private WitnessLightmaps(Vector4[] records, List<Place> compressed, int compressedLayers, List<Place> plain, int plainLayers)
    {
        this.records = records;
        this.compressed = compressed;
        this.compressedLayers = compressedLayers;
        this.plain = plain;
        this.plainLayers = plainLayers;
    }

    /// <summary>Reads the lightmap of each placement and finds each a place.</summary>
    public static WitnessLightmaps Read(WitnessFiles files, IReadOnlyList<WitnessPlacement> placements)
    {
        var maps = new LightmapAsset?[placements.Count];
        Parallel.For(0, placements.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 12) }, i =>
        {
            try
            {
                if (placements[i].Lightmap is { } name && files.Read(name) is { } data && LightmapAsset.Read(data) is { Pixels.IsEmpty: false } map)
                    maps[i] = map;
            }
            catch (Exception error) when (error is InvalidDataException or NotSupportedException or IOException)
            {
                // Lit as what has none.
            }
        });
        // The first record is no placement's: what has no lightmap.
        var records = new Vector4[(placements.Count + 1) * 3];
        records[2] = Vector4.One;
        for (int i = 0; i < placements.Count; i++)
            (records[3 * i + 3], records[3 * i + 4], records[3 * i + 5]) = (placements[i].Values.First, placements[i].Values.Second, placements[i].Colour ?? Vector4.One);
        var compressed = Pack(maps, map => map.Format == CommonFury.Textures.TextureFormat.BC3Unorm, CompressedSize, out int compressedLayers);
        var plain = Pack(maps, map => map.Format == CommonFury.Textures.TextureFormat.B8G8R8A8Unorm, PlainSize, out int plainLayers);
        for (int i = 0; i < placements.Count; i++)
            if (placements[i].Colour is not null)
                records[3 * i + 4].W = 1;
        foreach (var (list, kind) in new[] { (compressed, 1), (plain, 2) })
            foreach (Place place in list)
            {
                records[3 * place.Record] = new(place.X, place.Y, place.Map.Width, place.Map.Height);
                records[3 * place.Record + 1] = new(place.Layer, place.Map.Scale, kind, records[3 * place.Record + 1].W);
            }
        return new WitnessLightmaps(records, compressed, compressedLayers, plain, plainLayers);
    }

    // Rows as tall as their tallest map, tallest first.
    private static List<Place> Pack(LightmapAsset?[] maps, Func<LightmapAsset, bool> takes, int size, out int layers)
    {
        var places = new List<Place>();
        int layer = 0, x = 0, y = 0, row = 0;
        foreach (int i in Enumerable.Range(0, maps.Length).Where(i => maps[i] is { } map && takes(map) && map.Width <= size && map.Height <= size)
            .OrderByDescending(i => maps[i]!.Height).ThenByDescending(i => maps[i]!.Width))
        {
            LightmapAsset map = maps[i]!;
            if (x + map.Width > size)
                (x, y, row) = (0, y + row, 0);
            if (y + map.Height > size)
                (x, y, row, layer) = (0, 0, 0, layer + 1);
            places.Add(new Place(i + 1, map, layer, x, y));
            x += map.Width;
            row = Math.Max(row, map.Height);
        }
        layers = places.Count == 0 ? 0 : layer + 1;
        return places;
    }

    internal GpuTexture? Compressed { get; private set; }

    internal GpuTexture? Plain { get; private set; }

    internal Buffer? Records { get; private set; }

    internal ReadOnlySpan<Vector4> Values => records;

    internal ulong RecordsSize => (ulong)records.Length * 16;

    /// <summary>Puts up another layer; true once all are, and what draws with them can.</summary>
    public bool Upload(ViewportRenderer renderer)
    {
        if (Records is not null)
            return true;
        Compressed ??= Create(renderer, CompressedSize, Math.Max(1, compressedLayers), GpuFormat.BC3RGBAUnorm);
        if (nextLayer < compressedLayers)
        {
            Write(renderer, Compressed, compressed, nextLayer++, CompressedSize, 4, 16);
            return false;
        }
        Plain = Create(renderer, PlainSize, Math.Max(1, plainLayers), GpuFormat.BGRA8Unorm);
        for (int layer = 0; layer < plainLayers; layer++)
            Write(renderer, Plain, plain, layer, PlainSize, 1, 4);
        Records = renderer.Device.CreateBuffer(new BufferDescriptor { Size = RecordsSize, Usage = BufferUsage.Storage | BufferUsage.CopyDst });
        renderer.Queue.WriteBuffer(Records, 0, (ReadOnlySpan<Vector4>)records);
        // The pixels read go: the GPU has them.
        compressed.Clear();
        plain.Clear();
        return true;
    }

    private static GpuTexture Create(ViewportRenderer renderer, int size, int layers, GpuFormat format) => renderer.Device.CreateTexture(new TextureDescriptor
    {
        Usage = TextureUsage.TextureBinding | TextureUsage.CopyDst,
        Dimension = GpuDimension.D2,
        Size = new Extent3D((uint)size, (uint)size, (uint)layers),
        Format = format,
        MipLevelCount = 1,
        SampleCount = 1,
    });

    // A layer put together, then written as one.
    private static void Write(ViewportRenderer renderer, GpuTexture texture, List<Place> places, int layer, int size, int block, int blockBytes)
    {
        int pitch = size / block * blockBytes;
        byte[] pixels = System.Buffers.ArrayPool<byte>.Shared.Rent(pitch * (size / block));
        try
        {
            Array.Clear(pixels);
            foreach (Place place in places)
            {
                if (place.Layer != layer)
                    continue;
                int width = place.Map.Width / block * blockBytes, x = place.X / block * blockBytes;
                ReadOnlySpan<byte> source = place.Map.Pixels.Span;
                for (int row = 0; row < place.Map.Height / block; row++)
                    source.Slice(row * width, width).CopyTo(pixels.AsSpan((place.Y / block + row) * pitch + x));
            }
            renderer.Queue.WriteTexture(new TexelCopyTextureInfo { Texture = texture, Origin = new Origin3D(0, 0, (uint)layer), Aspect = TextureAspect.All },
                (ReadOnlySpan<byte>)pixels.AsSpan(0, pitch * (size / block)),
                new TexelCopyBufferLayout { BytesPerRow = (uint)pitch, RowsPerImage = (uint)(size / block) }, new Extent3D((uint)size, (uint)size, 1));
        }
        finally
        {
            System.Buffers.ArrayPool<byte>.Shared.Return(pixels);
        }
    }

    public void Destroy()
    {
        Compressed?.Destroy();
        Plain?.Destroy();
        Records?.Destroy();
    }

    /// <summary>
    /// The state of an entity's light for the doors and lights as they are in <paramref name="world"/>: the closest there
    /// is a lightmap of, the ones that matter most counting eight times. The first controller is the highest bit.
    /// </summary>
    public static uint StateOf(LightmapTable table, WorldFile world)
    {
        if (table.States.Count == 1)
            return table.States[0];
        const uint Important = 0x04000000;
        int count = table.Controllers.Count;
        uint important = 0, wanted = 0;
        for (int i = 0; i < count; i++)
        {
            WorldEntity? controller = world.Find(table.Controllers[i]);
            bool on = controller?.Type switch
            {
                "Door" => controller.Number("open_t") == 1 != controller.Flag("editor_state_toggled"),
                "Light" => controller.Number("on_t") == 1,
                _ => false,
            };
            if (controller is not null && (controller.Flags & Important) != 0)
                important |= 1u << i;
            wanted = (wanted << 1 | (on ? 1u : 0)) & 0xFFFF;
        }
        uint best = 0;
        int least = int.MaxValue;
        foreach (uint state in table.States)
        {
            int cost = 0;
            for (int i = 0; i < count; i++)
                if (((state ^ wanted) >> i & 1) != 0)
                    cost += (important >> i & 1) != 0 ? 8 : 1;
            if (cost < least)
                (least, best) = (cost, state);
        }
        return best;
    }
}

/// <summary>What one entity adds to its mesh: its lightmap's file, and the colour it's given (its own light in W); null for none.</summary>
internal readonly record struct WitnessPlacement(string? Lightmap, Vector4? Colour)
{
    /// <summary>For a record without a lightmap that follows another, a pool's: what its shader reads in the lightmap's place.</summary>
    public (Vector4 First, Vector4 Second) Values { get; init; }
}
