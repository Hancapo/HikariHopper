using System.Numerics;
using System.Runtime.InteropServices;
using DogsFury.Worlds;
using HikariHopper.Gpu;
using HikariHopper.Rendering;
using Buffer = HikariHopper.Gpu.Buffer;
using Texture = HikariHopper.Gpu.Texture;

namespace HikariHopper.Games.WatchDogs;

/// <summary>
/// The world's light probes round the camera (probes.wgsl): a window of the fine volumes, 128 m each, within a window of
/// the coarse ones, 256 m each, read in the background as the camera moves and relit on the GPU (probes_relight.wgsl) as
/// they arrive and when the hour changes. Interiors' own volumes aren't read.
/// </summary>
internal sealed class WatchDogsLightProbes : IDisposable
{
    private const int GridX = 24, GridY = 24, GridZ = 20;
    private const int VolumeBytes = GridX * GridY * GridZ * LightProbeVolume.ProbeLength;
    private const int FineAcross = 5, CoarseAcross = 9;
    private const int Slots = FineAcross * FineAcross + CoarseAcross * CoarseAcross;
    private const int AtlasAcross = 10, AtlasDown = 11;
    // The volumes read together, nearest first, and so the most uploaded in a frame.
    private const int Batch = 6;
    private const int RelightBytes = 11 * 16;
    internal const int Bytes = (6 + Slots) * 16;

    /// <summary>A volume by its file's place: 64 m steps from the world's middle, which 1000 stands for.</summary>
    internal readonly record struct Place(bool Fine, int X, int Y)
    {
        internal float Size => Fine ? 128 : 256;
        internal Vector2 Corner => new((X - 1000) * 64f, (Y - 1000) * 64f);
        internal string Path => $@"worlds\windy_city\lightprobes\lightprobes_{(Fine ? "hi" : "lo")}_{X:0000}_{Y:0000}.lipr.bin";
    }

    private readonly ViewportRenderer renderer;
    private readonly Func<string, byte[]?> files;
    private readonly Texture[] atlases = new Texture[3];
    private readonly Buffer source, relight, relitSlots;
    private readonly BindGroup relightGroup;
    private readonly ComputePipeline relightPipeline;
    private readonly Dictionary<Place, (int Slot, float Floor, float Depth)> resident = [];
    private readonly HashSet<Place> absent = [];
    private readonly Stack<int> free = new(Enumerable.Range(0, Slots).Reverse());
    private readonly Vector4[] values = new Vector4[Bytes / 16];
    private Task<List<(Place Place, LightProbeVolume? Volume)>>? reading;
    private Place[] window = [];
    private bool stale = true;

    internal WatchDogsLightProbes(ViewportRenderer renderer, Func<string, byte[]?> files)
    {
        this.renderer = renderer;
        this.files = files;
        var device = renderer.Device;
        for (int i = 0; i < atlases.Length; i++)
        {
            atlases[i] = device.CreateTexture(new TextureDescriptor
            {
                // Read back by the tests too.
                Usage = TextureUsage.StorageBinding | TextureUsage.TextureBinding | TextureUsage.CopySrc,
                Dimension = TextureDimension.D3,
                Size = new Extent3D(GridX * AtlasAcross, GridY * AtlasDown, GridZ),
                Format = TextureFormat.RGBA16Float,
                MipLevelCount = 1,
                SampleCount = 1,
            });
            Views[i] = atlases[i].CreateView();
        }
        source = device.CreateBuffer(new BufferDescriptor { Size = (ulong)VolumeBytes * Slots, Usage = BufferUsage.Storage | BufferUsage.CopyDst });
        relight = device.CreateBuffer(new BufferDescriptor { Size = RelightBytes, Usage = BufferUsage.Uniform | BufferUsage.CopyDst });
        relitSlots = device.CreateBuffer(new BufferDescriptor { Size = Slots * sizeof(uint), Usage = BufferUsage.Storage | BufferUsage.CopyDst });
        static BindGroupLayoutEntry Input(uint binding, BufferBindingType type) =>
            new() { Binding = binding, Visibility = ShaderStage.Compute, Buffer = new BufferBindingLayout { Type = type } };
        static BindGroupLayoutEntry Output(uint binding) => new()
        {
            Binding = binding,
            Visibility = ShaderStage.Compute,
            StorageTexture = new StorageTextureBindingLayout
                { Access = StorageTextureAccess.WriteOnly, Format = TextureFormat.RGBA16Float, ViewDimension = TextureViewDimension.D3 },
        };
        var layout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor
        {
            Entries = [Input(0, BufferBindingType.Uniform), Input(1, BufferBindingType.ReadOnlyStorage), Input(2, BufferBindingType.ReadOnlyStorage),
                Output(3), Output(4), Output(5)],
        });
        relightGroup = device.CreateBindGroup(new BindGroupDescriptor
        {
            Layout = layout,
            Entries =
            [
                new BindGroupEntry { Binding = 0, Buffer = relight, Size = RelightBytes },
                new BindGroupEntry { Binding = 1, Buffer = source, Size = source.GetSize() },
                new BindGroupEntry { Binding = 2, Buffer = relitSlots, Size = relitSlots.GetSize() },
                .. Views.Select((view, i) => new BindGroupEntry { Binding = (uint)i + 3, TextureView = view }),
            ],
        });
        var shader = renderer.LazyModule("watchdogs/probes-relight");
        relightPipeline = renderer.Gpu.Compute("watchdogs/probes-relight", () => device.CreateComputePipelineSync(new ComputePipelineDescriptor
        {
            Layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = [layout] }),
            Compute = new ComputeState { Module = shader.Value, EntryPoint = "cs_relight" },
        }));
    }

    /// <summary>The atlases the probes are lit from.</summary>
    internal TextureView[] Views { get; } = new TextureView[3];

    /// <summary>The game's files the volumes are read from.</summary>
    internal Func<string, byte[]?> Files => files;

    /// <summary>Whether volumes round the camera are still to be read or lit.</summary>
    internal bool Busy => reading is not null || window.Any(place => !resident.ContainsKey(place) && !absent.Contains(place));

    /// <summary>The hour's light changed: every volume is relit.</summary>
    internal void Relight() => stale = true;

    /// <summary>
    /// Moves the windows to the camera, takes in what was read and relights what needs it; <paramref name="light"/> as the
    /// hour has it, into <paramref name="shown"/>, probes.wgsl's WdProbes.
    /// </summary>
    internal void Update(CommandEncoder encoder, Vector3 eye, in WatchDogsProbeLight light, Buffer shown)
    {
        Place fine = Corner(eye, true), coarse = Corner(eye, false);
        bool moved = window.Length == 0 || window[0] != fine || window[FineAcross * FineAcross] != coarse;
        if (moved)
        {
            window = [.. Window(fine, FineAcross), .. Window(coarse, CoarseAcross)];
            foreach (Place gone in resident.Keys.Except(window).ToArray())
            {
                free.Push(resident[gone].Slot);
                resident.Remove(gone);
            }
        }
        var relit = new List<uint>();
        if (stale)
            relit.AddRange(resident.Values.Select(volume => (uint)volume.Slot));
        bool arrived = false;
        if (reading is { IsCompleted: true })
        {
            foreach (var (place, volume) in reading.GetAwaiter().GetResult())
            {
                if (volume is null)
                    absent.Add(place);
                else if (window.Contains(place) && !resident.ContainsKey(place))
                {
                    int slot = free.Pop();
                    renderer.Queue.WriteBuffer(source, (ulong)slot * VolumeBytes, volume.Data);
                    resident[place] = (slot, volume.Origin.Z, volume.Size.Z);
                    relit.Add((uint)slot);
                    arrived = true;
                }
            }
            reading = null;
        }
        if (reading is null)
        {
            var at = new Vector2(eye.X, eye.Y);
            Place[] next = [.. window.Where(place => !resident.ContainsKey(place) && !absent.Contains(place))
                .OrderBy(place => place.Fine ? 0 : 1).ThenBy(place => Vector2.DistanceSquared(place.Corner + new Vector2(place.Size / 2), at)).Take(Batch)];
            if (next.Length > 0)
                reading = Task.Run(() => next.Select(place => (place, Read(place))).ToList());
        }
        if (stale || moved || arrived)
        {
            values[0] = new(fine.Corner, coarse.Corner.X, coarse.Corner.Y);
            values[1] = new(1, 0, 0, 0);
            for (int i = 0; i < 4; i++)
                values[2 + i] = new(light.Elsewhere[i], 0);
            for (int i = 0; i < Slots; i++)
                values[6 + i] = resident.TryGetValue(window[i], out var volume) ? new(volume.Slot, volume.Floor, volume.Depth, 0) : new(-1, 0, 0, 0);
            renderer.Queue.WriteBuffer<Vector4>(shown, 0, values);
        }
        if (relit.Count > 0)
        {
            if (stale)
                renderer.Queue.WriteBuffer<Vector4>(relight, 0, light.Relight);
            renderer.Queue.WriteBuffer<uint>(relitSlots, 0, CollectionsMarshal.AsSpan(relit));
            ComputePassEncoder pass = encoder.BeginComputePass();
            pass.SetPipeline(relightPipeline);
            pass.SetBindGroup(0, relightGroup);
            pass.DispatchWorkgroups(GridX / 4, GridY / 4, (uint)relit.Count * GridZ / 4);
            pass.End();
        }
        else if (stale)
            renderer.Queue.WriteBuffer<Vector4>(relight, 0, light.Relight);
        stale = false;
    }

    /// <summary>What an atlas holds at a texel, read back; for tests.</summary>
    internal Vector4 Texel(int atlas, uint x, uint y, uint z)
    {
        var device = renderer.Device;
        Buffer readback = device.CreateBuffer(new BufferDescriptor { Size = 256, Usage = BufferUsage.CopyDst | BufferUsage.MapRead });
        CommandEncoder encoder = device.CreateCommandEncoder();
        encoder.CopyTextureToBuffer(new TexelCopyTextureInfo { Texture = atlases[atlas], Origin = new Origin3D(x, y, z) },
            new TexelCopyBufferInfo { Buffer = readback, Layout = new TexelCopyBufferLayout { BytesPerRow = 256, RowsPerImage = 1 } }, new Extent3D(1, 1, 1));
        renderer.Queue.Submit(encoder.Finish());
        readback.MapSync(MapMode.Read);
        Half[] read = readback.GetConstMappedRange<Half[], Half>(0, 4, span => span.ToArray());
        readback.Unmap();
        readback.Destroy();
        return new((float)read[0], (float)read[1], (float)read[2], (float)read[3]);
    }

    // The window's lowest volume, with the camera's in the middle.
    internal static Place Corner(Vector3 eye, bool fine)
    {
        int steps = fine ? 2 : 4, half = (fine ? FineAcross : CoarseAcross) / 2;
        int At(float metres) => 1000 + ((int)MathF.Floor(metres / (64 * steps)) - half) * steps;
        return new(fine, At(eye.X), At(eye.Y));
    }

    private static IEnumerable<Place> Window(Place corner, int across)
    {
        int steps = corner.Fine ? 2 : 4;
        for (int y = 0; y < across; y++)
            for (int x = 0; x < across; x++)
                yield return corner with { X = corner.X + x * steps, Y = corner.Y + y * steps };
    }

    // A place's exterior volume, or none where the world has none.
    private LightProbeVolume? Read(Place place)
    {
        try
        {
            return files(place.Path) is { } bytes
                ? LightProbeFile.Read(bytes).Volumes.FirstOrDefault(volume => !volume.IsInterior && volume.Data.Length == VolumeBytes) : null;
        }
        // The world may be closed while its volumes are read.
        catch (Exception error) when (error is InvalidDataException or IOException or ObjectDisposedException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        foreach (Texture atlas in atlases)
            atlas.Destroy();
        source.Destroy();
        relight.Destroy();
        relitSlots.Destroy();
    }
}
