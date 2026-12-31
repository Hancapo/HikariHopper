using System.Numerics;
using HikariHopper.Core;
using HikariHopper.Gpu;
using SkiaSharp;
using Buffer = HikariHopper.Gpu.Buffer;

namespace HikariHopper.Rendering.World;

/// <summary>An object's picture: <see cref="ObjectPictures.Size"/> pixels a side, as sRGB bytes, blue first; and what its model carries.</summary>
internal sealed record ObjectPicture(byte[] Pixels, ObjectFacts Facts = default);

/// <summary>Models <see cref="ObjectPictures"/> takes pictures of: a world's, or those a file names. Read on its threads.</summary>
internal interface IPictureModels
{
    /// <summary>Holds them open; false once they're closed. Let go of with <see cref="Release"/>.</summary>
    bool Hold();

    void Release();

    string Root { get; }

    /// <summary>What the pictures kept on disk are made again by the change of; empty for none kept.</summary>
    string Fingerprint { get; }

    DrawableScene LoadScene(WorldAssetKey key);

    /// <summary>Whether one's picture isn't to be kept on disk: a mod's, whose files change.</summary>
    bool Passing(WorldAssetKey key);
}

/// <summary>
/// Pictures of a game's objects (<see cref="WorldIndex.Objects"/>), drawn by the 3D view's own renderer as they're
/// wanted and kept, in memory and on disk (<see cref="ObjectPictureStore"/>).
/// </summary>
/// <remarks>
/// Say which are wanted (<see cref="Want"/>), those in sight, each time that changes: the ones no longer asked for are
/// left. The models are read on a few threads and drawn on one of its own, beside the world being shown: the GPU layer
/// takes both at once, and only a few pictures are given to the GPU at a time, so the world's frames don't wait for it.
/// </remarks>
internal sealed class ObjectPictures : IDisposable
{
    /// <summary>A picture's side, in pixels.</summary>
    public const int Size = 192;

    /// <summary>What's behind the object, in linear light.</summary>
    private static readonly Vector3 Background = new(.150f, .157f, .235f);

    // Drawn at twice the size, then halved: finer than anti-aliasing for leaves and wires.
    private const int Drawn = Size * 2;

    // A change to how pictures are taken has those kept made again.
    private const string Version = "hh-object-pictures-2";

    // How many are given to the GPU at once. It lets the CPU be eight submits ahead before a submit waits, the world's
    // too, and a picture takes two.
    private const int Together = 3;

    // What's kept before each picture on disk: how many lights its model has, and whether it has collision.
    private const int FactBytes = 5;

    private const int Readers = 3;

    // Models read and waiting to be drawn: enough to keep the drawing busy, few enough not to hold many textures.
    private const int Ahead = 6;

    // Pictures kept in memory: several screens of them.
    private const int Kept = 256;

    private static readonly Serilog.ILogger Logger = Serilog.Log.ForContext<ObjectPictures>();

    private readonly IPictureModels index;
    private readonly Func<GpuDevice> gpu;
    private readonly ObjectPictureStore? store;
    private readonly bool held;

    // Around everything below; pulsed as any of it changes.
    private readonly object gate = new();
    private readonly LinkedList<WorldAssetKey> wanted = new();
    private readonly HashSet<WorldAssetKey> making = [];
    // Those being made whose files changed meanwhile (Forget): made again.
    private readonly HashSet<WorldAssetKey> outdated = [];
    // Those that can't have a picture, and what their models carry, if they were read.
    private readonly Dictionary<WorldAssetKey, ObjectFacts?> failed = [];
    private readonly Queue<(WorldAssetKey Key, DrawableScene Scene)> models = new();
    private readonly Dictionary<WorldAssetKey, LinkedListNode<(WorldAssetKey Key, ObjectPicture Picture)>> pictures = [];
    // The most recently used first.
    private readonly LinkedList<(WorldAssetKey Key, ObjectPicture Picture)> recent = new();
    private bool closing;
    private int running;

    /// <param name="index">The objects' models: the world's, held open until this is disposed.</param>
    /// <param name="gpu">What they're drawn with, made as the first is; the app's, unless a test says.</param>
    /// <param name="path">Where they're kept; beside the world's own cache unless said, and nowhere for a world without one.</param>
    public ObjectPictures(IPictureModels index, Func<GpuDevice>? gpu = null, string? path = null)
    {
        this.index = index;
        this.gpu = gpu ?? (() => GpuDevice.Shared);
        held = index.Hold();
        if (index.Fingerprint.Length > 0)
            store = new ObjectPictureStore(path ?? GameWorld.CachePath(index.Root, "object-pictures"), $"{Version}|{Size}|{index.Fingerprint}");
        // A closed world has none to give.
        closing = !held;
        if (closing)
            return;
        running = Readers + 1;
        for (int i = 0; i < Readers; i++)
            Start(ReadModels, "Object models");
        Start(DrawPictures, "Object pictures");
    }

    private void Start(Action work, string name) => new Thread(() =>
    {
        try
        {
            work();
        }
        catch (Exception error)
        {
            // On a thread of its own, it would end the app.
            Logger.Error(error, "Object pictures stopped");
            Stop();
        }
        finally
        {
            if (Interlocked.Decrement(ref running) == 0)
                index.Release();
        }
    }) { IsBackground = true, Name = name, Priority = ThreadPriority.BelowNormal }.Start();

    /// <summary>
    /// Raised as a wanted picture is ready, or null for an object that can't have one; on one of this one's threads.
    /// </summary>
    public event Action<WorldAssetKey, ObjectPicture?>? Made;

    /// <summary>The pictures wanted now, the first first, in place of those wanted before. <see cref="Made"/> tells of each that wasn't ready.</summary>
    public void Want(IEnumerable<WorldAssetKey> keys)
    {
        lock (gate)
        {
            wanted.Clear();
            foreach (WorldAssetKey key in keys.Distinct())
                if (!pictures.ContainsKey(key) && !failed.ContainsKey(key) && !making.Contains(key))
                    wanted.AddLast(key);
            Monitor.PulseAll(gate);
        }
    }

    /// <summary>The files of some objects' models are others now: their pictures are made again as they're wanted.</summary>
    public void Forget(Func<WorldAssetKey, bool> changed)
    {
        lock (gate)
        {
            outdated.UnionWith(making.Where(changed));
            foreach (WorldAssetKey key in failed.Keys.Where(changed).ToArray())
                failed.Remove(key);
            foreach (WorldAssetKey key in pictures.Keys.Where(changed).ToArray())
            {
                recent.Remove(pictures[key]);
                pictures.Remove(key);
            }
        }
    }

    // Whether a picture is the game's own, to keep on disk: a mod's files change, and are gone once its folder is closed.
    private bool Keeps(WorldAssetKey key)
    {
        lock (gate)
            return !outdated.Contains(key) && !index.Passing(key);
    }

    /// <summary>A picture that's ready, now; null for one that isn't.</summary>
    public ObjectPicture? Find(WorldAssetKey key)
    {
        lock (gate)
        {
            if (!pictures.TryGetValue(key, out var node))
                return null;
            recent.Remove(node);
            recent.AddFirst(node);
            return node.Value.Picture;
        }
    }

    /// <summary>Whether an object can't have a picture: its model can't be read, or there's nothing of it to see.</summary>
    public bool HasNone(WorldAssetKey key)
    {
        lock (gate)
            return failed.ContainsKey(key);
    }

    /// <summary>What an object's model carries, once it's read, whether or not there's anything of it to see.</summary>
    public ObjectFacts? FactsOf(WorldAssetKey key)
    {
        lock (gate)
            return pictures.TryGetValue(key, out var node) ? node.Value.Picture.Facts : failed.GetValueOrDefault(key);
    }

    // The wanted pictures: taken from the disk, or their models read for the drawing thread.
    private void ReadModels()
    {
        while (true)
        {
            WorldAssetKey key;
            lock (gate)
            {
                while (!closing && (wanted.First is null || models.Count >= Ahead))
                    Monitor.Wait(gate);
                if (closing)
                    return;
                key = wanted.First!.Value;
                wanted.RemoveFirst();
                making.Add(key);
            }
            if (store is not null && Keeps(key) && store.Read(key) is { } kept && Decode(kept) is { } picture)
            {
                Finish(key, picture);
                continue;
            }
            DrawableScene scene;
            try
            {
                scene = index.LoadScene(key);
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                // Whatever is wrong with a game's file, the next object still has its picture.
                Logger.Information(error, "No picture of {Asset}", key);
                Finish(key, null);
                continue;
            }
            lock (gate)
            {
                models.Enqueue((key, scene));
                Monitor.PulseAll(gate);
            }
        }
    }

    private void DrawPictures()
    {
        Studio? studio = null;
        var batch = new List<(WorldAssetKey Key, DrawableScene Scene)>(Together);
        try
        {
            while (true)
            {
                batch.Clear();
                lock (gate)
                {
                    while (!closing && models.Count == 0)
                        Monitor.Wait(gate);
                    if (closing)
                        return;
                    while (batch.Count < Together && models.TryDequeue(out var next))
                        batch.Add(next);
                    // Room for the readers.
                    Monitor.PulseAll(gate);
                }
                byte[]?[] drawn;
                try
                {
                    studio ??= new Studio(gpu());
                    drawn = studio.Take([.. batch.Select(item => item.Scene)]);
                }
                catch (Exception error) when (GpuDevice.IsFailure(error) || error is NotSupportedException or DllNotFoundException or EntryPointNotFoundException)
                {
                    Logger.Error(error, "Objects can't be drawn");
                    Stop();
                    return;
                }
                // Asked before they're told of: one made of files that changed meanwhile isn't kept.
                bool[] keeps = [.. batch.Select(item => Keeps(item.Key))];
                for (int i = 0; i < batch.Count; i++)
                {
                    if (drawn[i] is not { } pixels)
                    {
                        Finish(batch[i].Key, null, batch[i].Scene.Facts);
                        continue;
                    }
                    using SKBitmap small = Halve(pixels);
                    ObjectFacts facts = batch[i].Scene.Facts;
                    Finish(batch[i].Key, new ObjectPicture(small.Bytes, facts));
                    if (store is null || !keeps[i])
                        continue;
                    using SKImage image = SKImage.FromBitmap(small);
                    using SKData data = image.Encode(SKEncodedImageFormat.Webp, 85);
                    var kept = new byte[FactBytes + data.Size];
                    BitConverter.TryWriteBytes(kept, facts.Lights);
                    kept[4] = facts.Collision ? (byte)1 : (byte)0;
                    data.AsSpan().CopyTo(kept.AsSpan(FactBytes));
                    store.Write(batch[i].Key, kept);
                }
            }
        }
        finally
        {
            studio?.Dispose();
        }
    }

    private void Finish(WorldAssetKey key, ObjectPicture? picture, ObjectFacts? facts = null)
    {
        lock (gate)
        {
            making.Remove(key);
            if (outdated.Remove(key))
            {
                if (!closing)
                    wanted.AddFirst(key);
                Monitor.PulseAll(gate);
                return;
            }
            if (picture is null)
                failed[key] = facts;
            else
            {
                pictures[key] = recent.AddFirst((key, picture));
                if (pictures.Count > Kept)
                {
                    pictures.Remove(recent.Last!.Value.Key);
                    recent.RemoveLast();
                }
            }
            if (closing)
                return;
        }
        Made?.Invoke(key, picture);
    }

    private static SKImageInfo Info(int side) => new(side, side, SKColorType.Bgra8888, SKAlphaType.Opaque);

    private static SKBitmap Halve(byte[] pixels)
    {
        using SKImage image = SKImage.FromPixelCopy(Info(Drawn), pixels);
        var small = new SKBitmap(Info(Size));
        using SKPixmap into = small.PeekPixels();
        image.ScalePixels(into, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        return small;
    }

    private static ObjectPicture? Decode(byte[] kept)
    {
        if (kept.Length <= FactBytes)
            return null;
        using var bitmap = new SKBitmap(Info(Size));
        using SKCodec? codec = SKCodec.Create(new MemoryStream(kept, FactBytes, kept.Length - FactBytes));
        return codec is not null && codec.Info.Width == Size && codec.Info.Height == Size
            && codec.GetPixels(bitmap.Info, bitmap.GetPixels()) == SKCodecResult.Success
            ? new ObjectPicture(bitmap.Bytes, new ObjectFacts(BitConverter.ToInt32(kept), kept[4] != 0)) : null;
    }

    private void Stop()
    {
        lock (gate)
        {
            closing = true;
            wanted.Clear();
            models.Clear();
            Monitor.PulseAll(gate);
        }
    }

    /// <summary>Stops, without waiting for the pictures being made; the world is let go of once they are.</summary>
    public void Dispose() => Stop();

    // The renderer the pictures are taken with, on the thread that takes them.
    private sealed class Studio : IDisposable
    {
        private const uint RowBytes = Drawn * 4;

        private readonly GpuDevice gpu;
        private readonly ViewportRenderer renderer;
        private readonly Texture target;
        private readonly TextureView view;
        private readonly Buffer readback;

        public Studio(GpuDevice gpu)
        {
            this.gpu = gpu;
            renderer = new ViewportRenderer(gpu) { Background = Background, Antialiasing = false, Bloom = false, ShadowResolution = 1024 };
            renderer.Resize(Drawn, Drawn);
            renderer.SetTime(DayCycle.DefaultHours);
            target = gpu.Device.CreateTexture(new TextureDescriptor
            {
                Usage = TextureUsage.RenderAttachment | TextureUsage.CopySrc,
                Dimension = TextureDimension.D2,
                Size = new Extent3D(Drawn, Drawn, 1),
                Format = renderer.PresentFormat,
                MipLevelCount = 1,
                SampleCount = 1,
            });
            view = target.CreateView();
            readback = gpu.Device.CreateBuffer(new BufferDescriptor { Size = RowBytes * Drawn * Together, Usage = BufferUsage.CopyDst | BufferUsage.MapRead });
        }

        /// <summary>Each scene's pixels, in order; null for one that can't be drawn, or has nothing to see.</summary>
        public byte[]?[] Take(IReadOnlyList<DrawableScene> scenes)
        {
            var taken = new bool[scenes.Count];
            for (int i = 0; i < scenes.Count; i++)
            {
                renderer.Frame(scenes[i].Box);
                if (!ObjectPictureView.Aim(renderer.Camera, scenes[i]))
                    continue;
                try
                {
                    renderer.Show(scenes[i]);
                }
                catch (Exception error) when (error is NotSupportedException or InvalidDataException or ArgumentException)
                {
                    Logger.Information(error, "An object can't be drawn");
                    continue;
                }
                renderer.ResetExposure();
                renderer.RenderTo(view);
                CommandEncoder encoder = gpu.Device.CreateCommandEncoder();
                encoder.CopyTextureToBuffer(new TexelCopyTextureInfo { Texture = target },
                    new TexelCopyBufferInfo { Buffer = readback, Layout = new TexelCopyBufferLayout { Offset = (ulong)i * RowBytes * Drawn, BytesPerRow = RowBytes, RowsPerImage = Drawn } },
                    new Extent3D(Drawn, Drawn, 1));
                gpu.Queue.Submit(encoder.Finish());
                taken[i] = true;
            }
            // The last one's textures are let go of now, not when the next picture is taken.
            renderer.Show((DrawableScene?)null);
            var pixels = new byte[]?[scenes.Count];
            if (!taken.Contains(true))
                return pixels;
            readback.MapSync(MapMode.Read);
            for (int i = 0; i < scenes.Count; i++)
                if (taken[i])
                    pixels[i] = readback.GetConstMappedRange<byte[], byte>((nuint)i * RowBytes * Drawn, RowBytes * Drawn, span => span.ToArray());
            readback.Unmap();
            return pixels;
        }

        public void Dispose()
        {
            readback.Destroy();
            view.Dispose();
            target.Destroy();
            renderer.Dispose();
        }
    }
}
