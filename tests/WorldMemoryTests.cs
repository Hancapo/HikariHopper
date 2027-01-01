using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using HikariHopper.Core;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;

namespace HikariHopper.Tests;

// What a world gives back once the camera has left: the assets its cut no longer asks for, the buffer pages they leave
// half empty, and their memory to the system. On their own: that memory is the process's, which other tests take of too.
[Collection(WorldMemoryCollection.Name)]
public sealed class WorldMemoryTests
{
    private const int Width = 64, Height = 32;

    // A view of the origin from a few metres south, with nothing in it that changes from one frame to the next.
    private static (ViewportRenderer Renderer, HikariHopper.Gpu.Texture Target, HikariHopper.Gpu.TextureView View) Scene(GpuDevice gpu)
    {
        var renderer = new ViewportRenderer(gpu);
        HikariHopper.Gpu.Texture target = gpu.Device.CreateTexture(new HikariHopper.Gpu.TextureDescriptor
        {
            Usage = HikariHopper.Gpu.TextureUsage.RenderAttachment | HikariHopper.Gpu.TextureUsage.CopySrc,
            Dimension = HikariHopper.Gpu.TextureDimension.D2,
            Size = new HikariHopper.Gpu.Extent3D(Width, Height, 1),
            Format = renderer.PresentFormat,
            MipLevelCount = 1,
            SampleCount = 1,
        });
        renderer.Resize(Width, Height);
        renderer.Antialiasing = false;
        renderer.Bloom = false;
        renderer.AmbientOcclusion = false;
        renderer.WorldShown = true;
        renderer.Camera.Frame(new Vector3(0, -5, 1), 20);
        renderer.Camera.Free = true;
        renderer.Camera.Place(new Vector3(0, -5, 1), -MathF.PI / 2, 0);
        renderer.SetTime(13);
        return (renderer, target, target.CreateView());
    }

    // A triangle uploaded as an asset, with a texture of its own colour when it's given one, and a placement of it.
    private static WorldLodNode Place(ViewportRenderer renderer, uint hash, Vector3 at, byte[]? colour = null)
    {
        byte[] ydr = colour is null ? TestDrawables.Triangle() : TestDrawables.Triangle(diffuse: Textures.TextureTestKit.Bgra($"own_{hash}", 4, 4, colour));
        FiveFury.Drawables.Drawable drawable = FiveFury.Ydr.Ydr.Read(ydr).Drawable;
        var key = new WorldAssetKey(hash, 2);
        Assert.True(renderer.AddWorldAsset(GtaWorldAssets.From(key, GtaScene.Build(drawable, []), [drawable]), new HashSet<WorldAssetKey>(), long.MaxValue));
        while (renderer.HasPendingWorldUpload)
            renderer.ProcessWorldUploads();
        return new WorldLodNode(new WorldEntityId(1, (int)hash), null, key, Matrix4x4.CreateTranslation(at), at + new Vector3(.5f, .5f, 0), 1, 100, 0, 0);
    }

    private static void FadesEnd(ViewportRenderer renderer, HikariHopper.Gpu.TextureView view)
    {
        Thread.Sleep(TimeSpan.FromSeconds(ViewportRenderer.LodFadeSeconds + .15));
        renderer.RenderTo(view);
        Assert.Equal(0, renderer.WorldFadingOut);
    }

    [Fact]
    public void Assets_let_go_of_give_their_descriptors_back_without_waiting_for_a_collection()
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            var (renderer, target, view) = Scene(gpu);
            int settled = 0;
            for (int round = 0; round < 4; round++)
            {
                WorldLodNode[] nodes = [.. Enumerable.Range(1, 12).Select(i => Place(renderer, (uint)i, new Vector3(i % 4, 0, i / 4), [200, 20, (byte)i, 255]))];
                // More placements the second time: its assets' storage is replaced by a larger one.
                WorldAssetKey[] keys = [.. nodes.Select(node => node.Asset)];
                renderer.SetWorldSelection(new WorldSelection(nodes[..6], keys));
                renderer.RenderTo(view);
                renderer.SetWorldSelection(new WorldSelection([.. nodes, .. Enumerable.Range(1, 40).Select(i => nodes[0] with { Id = new WorldEntityId(2, i) })], keys));
                renderer.RenderTo(view);
                renderer.ClearWorld();
                gpu.Device.Poll(wait: true);
                if (round == 0)
                    settled = gpu.Device.Heaps.RangesTaken;
            }
            Assert.InRange(gpu.Device.Heaps.RangesTaken - settled, -1000, 6);
            renderer.Dispose();
            target.Destroy();
        }
    }

    [Fact]
    public void Assets_the_cut_left_behind_go_once_they_have_waited_and_those_it_asks_for_or_draws_stay()
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            var (renderer, target, view) = Scene(gpu);
            gpu.Device.PushErrorScope(HikariHopper.Gpu.ErrorFilter.Validation);
            WorldLodNode a = Place(renderer, 1, new Vector3(0, 0, 0), [200, 20, 20, 255]), b = Place(renderer, 2, new Vector3(1, 0, 0), [20, 200, 20, 255]),
                c = Place(renderer, 3, new Vector3(2, 0, 0), [20, 20, 200, 255]);
            long second = Stopwatch.Frequency;
            // The cut asks for all three, and covers two.
            renderer.KeepWorldAssets([a.Asset, b.Asset, c.Asset], 0);
            renderer.SetWorldSelection(new WorldSelection([a, b], [a.Asset, b.Asset, c.Asset]));
            renderer.RenderTo(view);
            Assert.Equal(3, renderer.WorldTextureCount);
            long charged = renderer.WorldBytes;
            ulong used = renderer.WorldBufferMemory.Used;
            // Ten seconds on it asks for the first alone. Nothing has waited thirty seconds yet.
            renderer.KeepWorldAssets([a.Asset], 10);
            renderer.SetWorldSelection(new WorldSelection([a], [a.Asset]));
            renderer.RenderTo(view);
            Assert.Equal(0, renderer.QueueWorldReleases(10 - 30));
            Assert.Equal(0, renderer.ReleaseWorldAssets(second));
            // Thirty seconds after it last asked for the other two, they're lined up. The one never drawn goes; the one
            // still fading out of the view stays for now.
            renderer.KeepWorldAssets([a.Asset], 31);
            Assert.Equal(2, renderer.QueueWorldReleases(31 - 30));
            Assert.Equal(1, renderer.ReleaseWorldAssets(second));
            Assert.False(renderer.IsWorldReady(c.Asset));
            Assert.True(renderer.IsWorldReady(b.Asset));
            // Faded out, it goes at the next line-up; the one asked for stays, whatever the time.
            FadesEnd(renderer, view);
            renderer.KeepWorldAssets([a.Asset], 32);
            Assert.Equal(1, renderer.QueueWorldReleases(32 - 30));
            Assert.Equal(1, renderer.ReleaseWorldAssets(second));
            Assert.False(renderer.IsWorldReady(b.Asset));
            renderer.KeepWorldAssets([a.Asset], 1000);
            Assert.Equal(0, renderer.QueueWorldReleases(1000 - 30));
            Assert.True(renderer.IsWorldReady(a.Asset));
            Assert.Equal(2, renderer.WorldReleased);
            // With them went their textures, their ranges of the pages and their charge.
            Assert.Equal(1, renderer.WorldTextureCount);
            Assert.True(renderer.WorldBytes < charged);
            Assert.True(renderer.WorldBufferMemory.Used < used);
            // One lined up that the cut asks for again before its turn stays.
            WorldLodNode d = Place(renderer, 4, new Vector3(3, 0, 0));
            renderer.KeepWorldAssets([a.Asset], 2000);
            Assert.Equal(1, renderer.QueueWorldReleases(1500));
            renderer.KeepWorldAssets([a.Asset, d.Asset], 2001);
            Assert.Equal(0, renderer.ReleaseWorldAssets(second));
            Assert.True(renderer.IsWorldReady(d.Asset));
            renderer.RenderTo(view);
            Assert.True(renderer.WorldSourcesMatchCoverage());
            var (type, message) = gpu.Device.PopErrorScopeSync(5_000_000_000);
            Assert.True(type == HikariHopper.Gpu.ErrorType.NoError, message);
            renderer.Dispose();
            target.Destroy();
        }
    }

    [Fact]
    public void Short_of_descriptors_the_longest_left_behind_go_without_waiting_and_nothing_goes_up_until_there_is_room()
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            var (renderer, target, _) = Scene(gpu);
            WorldAssetKey[] keys = [.. Enumerable.Range(1, 6).Select(i => Place(renderer, (uint)i, new Vector3(i, 0, 0)).Asset)];
            // The device is every test's: what the ones before left to the finalizers goes first, not while this counts.
            GC.Collect();
            GC.WaitForPendingFinalizers();
            gpu.Device.Poll(true);
            uint taken = gpu.Device.Heaps.Taken;
            // The camera passed them one by one, and asks for the last alone.
            for (int i = 0; i < keys.Length; i++)
                renderer.KeepWorldAssets(keys[i..], i);
            Assert.Equal(0, renderer.QueueWorldReleases(5 - 30));
            // With room for all but a descriptor, the one passed first goes; well past it, all but the one asked for.
            renderer.WorldDescriptorsKept = taken - 1;
            Assert.Equal(1, renderer.QueueWorldReleases(5 - 30));
            Assert.Equal(1, renderer.ReleaseWorldAssets(Stopwatch.Frequency));
            Assert.Equal([false, true, true, true, true, true], keys.Select(renderer.IsWorldReady));
            renderer.WorldDescriptorsKept = 0;
            Assert.Equal(4, renderer.QueueWorldReleases(5 - 30));
            // One asked for again before its turn stays.
            renderer.KeepWorldAssets([keys[2], keys[5]], 6);
            Assert.Equal(3, renderer.ReleaseWorldAssets(Stopwatch.Frequency));
            Assert.Equal([false, false, true, false, false, true], keys.Select(renderer.IsWorldReady));
            gpu.Device.Poll(true);
            Assert.True(gpu.Device.Heaps.Taken < taken, $"{gpu.Device.Heaps.Taken} of {taken}");
            // At the most of them, one more waits rather than fails.
            FiveFury.Drawables.Drawable drawable = FiveFury.Ydr.Ydr.Read(TestDrawables.Triangle()).Drawable;
            WorldAsset more = GtaWorldAssets.From(new WorldAssetKey(9, 2), GtaScene.Build(drawable, []), [drawable]);
            renderer.WorldDescriptorsMost = 0;
            Assert.False(renderer.AddWorldAsset(more, new HashSet<WorldAssetKey>(), long.MaxValue));
            renderer.WorldDescriptorsMost = uint.MaxValue;
            Assert.True(renderer.AddWorldAsset(more, new HashSet<WorldAssetKey>(), long.MaxValue));
            renderer.Dispose();
            target.Destroy();
        }
    }

    [Fact]
    public void A_texture_its_last_asset_lets_go_of_stays_for_the_asset_on_its_way_up()
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            var (renderer, target, view) = Scene(gpu);
            gpu.Device.PushErrorScope(HikariHopper.Gpu.ErrorFilter.Validation);
            // Two assets reading the same dictionary's texture, each its own read of it.
            WorldAsset Read(uint hash)
            {
                var dictionary = new FiveFury.Textures.TextureDictionary();
                dictionary.Textures.Add(new FiveFury.Textures.Texture("road_d", 4, 4, CommonFury.Textures.TextureFormat.BC1Unorm, 1, new byte[8]));
                FiveFury.Drawables.Drawable drawable = FiveFury.Ydr.Ydr.Read(TestDrawables.Triangle(diffuseName: "road_d")).Drawable;
                return GtaWorldAssets.From(new WorldAssetKey(hash, 2), GtaScene.Build(drawable, [dictionary]), [drawable], read => new WorldTextureId(7, 9));
            }
            Assert.True(renderer.AddWorldAsset(Read(1), new HashSet<WorldAssetKey>(), long.MaxValue));
            while (renderer.HasPendingWorldUpload)
                renderer.ProcessWorldUploads();
            Assert.Equal(1, renderer.WorldTextureCount);
            // The second starts on its way up, finding the texture there; the first, left behind, goes before it's up.
            Assert.True(renderer.AddWorldAsset(Read(2), new HashSet<WorldAssetKey>(), long.MaxValue));
            Assert.True(renderer.HasPendingWorldUpload);
            renderer.KeepWorldAssets([], 100);
            Assert.Equal(1, renderer.QueueWorldReleases(50));
            Assert.Equal(1, renderer.ReleaseWorldAssets(Stopwatch.Frequency));
            Assert.False(renderer.IsWorldReady(new WorldAssetKey(1, 2)));
            Assert.Equal(1, renderer.WorldTextureCount);
            while (renderer.HasPendingWorldUpload)
                renderer.ProcessWorldUploads();
            // Up, the second binds it; it goes with it.
            Assert.True(renderer.IsWorldReady(new WorldAssetKey(2, 2)));
            Assert.Equal(1, renderer.WorldTextureCount);
            renderer.KeepWorldAssets([], 200);
            Assert.Equal(1, renderer.QueueWorldReleases(150));
            Assert.Equal(1, renderer.ReleaseWorldAssets(Stopwatch.Frequency));
            Assert.Equal(0, renderer.WorldTextureCount);
            renderer.RenderTo(view);
            var (type, message) = gpu.Device.PopErrorScopeSync(5_000_000_000);
            Assert.True(type == HikariHopper.Gpu.ErrorType.NoError, message);
            renderer.Dispose();
            target.Destroy();
        }
    }

    [Fact]
    public void What_is_left_in_half_empty_pages_moves_to_the_fuller_ones_and_the_frame_stays_the_same()
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            var (renderer, target, view) = Scene(gpu);
            // Pages of a few assets each, so two dozen triangles take several.
            renderer.WorldPageBytes = 4096;
            renderer.Shadows = false;
            gpu.Device.PushErrorScope(HikariHopper.Gpu.ErrorFilter.Validation);
            WorldLodNode[] nodes = [.. Enumerable.Range(0, 24).Select(i => Place(renderer, (uint)i + 1, new Vector3(i * .25f - 3, 0, 0), [(byte)(i * 10), 120, 60, 255]))];
            WorldAssetKey[] keys = [.. nodes.Select(node => node.Asset)];
            renderer.KeepWorldAssets(keys, 0);
            renderer.SetWorldSelection(new WorldSelection(nodes, keys));
            renderer.RenderTo(view);
            int pages = renderer.WorldBufferMemory.Buffers;
            // One in four stays; the others are let go, leaving every page mostly empty.
            WorldLodNode[] kept = [.. nodes.Where((_, i) => i % 4 == 0)];
            WorldAssetKey[] keptKeys = [.. kept.Select(node => node.Asset)];
            renderer.KeepWorldAssets(keptKeys, 100);
            renderer.SetWorldSelection(new WorldSelection(kept, keptKeys));
            renderer.RenderTo(view);
            FadesEnd(renderer, view);
            Assert.Equal(18, renderer.QueueWorldReleases(50));
            Assert.Equal(18, renderer.ReleaseWorldAssets(Stopwatch.Frequency));
            renderer.RenderTo(view);
            renderer.RenderTo(view);
            byte[] before = Read(gpu, target);
            var (bytes, used, sparse) = renderer.WorldBufferMemory;
            Assert.True(sparse > 2 && sparse <= pages, $"{sparse} pages of {pages} left");
            // Moved a little a call, as the frames do it, until nothing more moves.
            int calls = 0;
            while (renderer.CompactWorldBuffers(2048, 2) > 0)
            {
                renderer.RenderTo(view);
                Assert.True(++calls < 1000, "The pages never settle.");
            }
            Assert.True(renderer.WorldBytesCompacted > 0);
            Assert.Equal(0, renderer.CompactWorldBuffers(long.MaxValue, int.MaxValue));
            var (packedBytes, packedUsed, packed) = renderer.WorldBufferMemory;
            Assert.Equal(used, packedUsed);
            Assert.True(packed < sparse && packedBytes < bytes, $"{packed} pages ({packedBytes} bytes) from {sparse} ({bytes})");
            // What's drawn reads its vertices, its indexes and its placements where they are now.
            renderer.RenderTo(view);
            renderer.RenderTo(view);
            Assert.True(renderer.WorldSourcesMatchCoverage());
            Assert.Equal(before, Read(gpu, target));
            Assert.Contains(before, value => value != before[0]);
            var (type, message) = gpu.Device.PopErrorScopeSync(5_000_000_000);
            Assert.True(type == HikariHopper.Gpu.ErrorType.NoError, message);
            renderer.Dispose();
            target.Destroy();
        }
    }

    // The frame's pixels.
    private static byte[] Read(GpuDevice gpu, HikariHopper.Gpu.Texture target)
    {
        const uint Row = 256;
        HikariHopper.Gpu.Buffer readback = gpu.Device.CreateBuffer(new HikariHopper.Gpu.BufferDescriptor
        {
            Size = Row * Height,
            Usage = HikariHopper.Gpu.BufferUsage.CopyDst | HikariHopper.Gpu.BufferUsage.MapRead,
        });
        HikariHopper.Gpu.CommandEncoder encoder = gpu.Device.CreateCommandEncoder();
        encoder.CopyTextureToBuffer(new HikariHopper.Gpu.TexelCopyTextureInfo { Texture = target },
            new HikariHopper.Gpu.TexelCopyBufferInfo { Buffer = readback, Layout = new HikariHopper.Gpu.TexelCopyBufferLayout { BytesPerRow = Row, RowsPerImage = Height } },
            new HikariHopper.Gpu.Extent3D(Width, Height, 1));
        gpu.Queue.Submit(encoder.Finish());
        readback.MapSync(HikariHopper.Gpu.MapMode.Read);
        byte[] pixels = readback.GetConstMappedRange<byte[], byte>(0, Row * Height, span => span.ToArray());
        readback.Unmap();
        readback.Destroy();
        return pixels;
    }

    // A longer array on every rent. A double return or a return to another pool fails the test.
    private sealed class Loans<T> : ArrayPool<T>
    {
        private readonly ConcurrentDictionary<T[], byte> outNow = new();
        internal int Count => outNow.Count;

        public override T[] Rent(int minimumLength)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(minimumLength);
            var array = new T[minimumLength + 7];
            Assert.True(outNow.TryAdd(array, 0));
            return array;
        }

        public override void Return(T[] array, bool clearArray = false) => Assert.True(outNow.TryRemove(array, out _));
    }

    private static WorldAsset PreparedTriangle(out Loans<WorldVertex> vertices, out Loans<uint> indices)
    {
        using var resource = new FiveFury.Resources.StreamingResource(TestDrawables.Triangle());
        var drawable = resource.ReadYdr().Drawable;
        var surfaces = new Loans<SurfaceVertex>();
        vertices = new Loans<WorldVertex>();
        indices = new Loans<uint>();
        var layout = new WorldLayout(new WorldGeometryPool { Surfaces = surfaces, Vertices = vertices, Indices = indices });
        var scene = GtaScene.Build([new SceneModel("triangle", drawable, Matrix4x4.Identity)], TextureLookup.None, viewer: false, upload: layout);
        Assert.Equal(0, surfaces.Count);
        Assert.Equal(1, vertices.Count);
        Assert.Equal(1, indices.Count);
        return GtaWorldAssets.From(new WorldAssetKey(1, 2), scene, [drawable], upload: layout);
    }

    [Theory]
    [InlineData("finish")]
    [InlineData("cancel")]
    [InlineData("fail")]
    public void A_streamed_layout_lasts_through_the_last_upload_step(string end)
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            using var renderer = new ViewportRenderer(gpu);
            WorldAsset asset = PreparedTriangle(out var vertices, out var indices);
            var drawable = FiveFury.Ydr.Ydr.Read(TestDrawables.Triangle()).Drawable;
            WorldAsset owned = GtaWorldAssets.From(asset.Key, GtaScene.Build(drawable, []), [drawable]);
            Assert.Equal(owned.Bytes, asset.Bytes);
            Assert.Empty(asset.Scene.Vertices);
            Assert.Empty(asset.Scene.Indices);
            Assert.Null(asset.Scene.Editing);
            Assert.True(renderer.AddWorldAsset(asset, new HashSet<WorldAssetKey>(), long.MaxValue));
            renderer.ProcessWorldUploads(0);
            Assert.True(renderer.HasPendingWorldUpload);
            Assert.True(MemoryMarshal.AsBytes(owned.Layout.Vertices).SequenceEqual(MemoryMarshal.AsBytes(asset.Layout.Vertices)));
            Assert.True(owned.Layout.Indices.SequenceEqual(asset.Layout.Indices));
            if (end == "cancel")
                renderer.CancelWorldUpload();
            else if (end == "fail")
            {
                asset.Layout.Order[0] = -1;
                Assert.Throws<ArgumentOutOfRangeException>(() => renderer.ProcessWorldUploads(long.MaxValue / 2));
            }
            else
                renderer.ProcessWorldUploads(long.MaxValue / 2);
            Assert.Equal(end == "finish", renderer.IsWorldReady(asset.Key));
            Assert.False(renderer.HasPendingWorldUpload);
            Assert.True(asset.Layout.Vertices.IsEmpty);
            Assert.True(asset.Layout.Indices.IsEmpty);
            renderer.CancelWorldUpload();
            Assert.Equal(0, vertices.Count);
            Assert.Equal(0, indices.Count);
        }
    }

    [Fact]
    public void Failure_renting_scene_indices_returns_the_vertices()
    {
        var vertices = new Loans<SurfaceVertex>();
        var pool = new WorldGeometryPool { Surfaces = vertices, Indices = new Loans<uint>() };
        Assert.Throws<ArgumentOutOfRangeException>(() => new SceneGeometry(3, -1, pool));
        Assert.Equal(0, vertices.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_queued_layout_is_returned_on_forget_or_shutdown(bool forget)
    {
        var streamer = new WorldStreamer(new TwoPlaces(new WorldLodGraph([])));
        WorldAsset asset = PreparedTriangle(out var vertices, out var indices);
        Prepared(streamer).Enqueue(asset);
        try
        {
            if (forget)
            {
                streamer.Forget(null, key => key == asset.Key);
                Assert.True(asset.Layout.Vertices.IsEmpty);
                Assert.True(asset.Layout.Indices.IsEmpty);
            }
        }
        finally
        {
            streamer.Dispose();
        }
        Assert.True(SpinWait.SpinUntil(() => vertices.Count == 0 && indices.Count == 0, TimeSpan.FromSeconds(5)));

        [System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "prepared")]
        static extern ref ConcurrentQueue<WorldAsset> Prepared(WorldStreamer owner);
    }

    [Fact]
    public void Animation_and_cloth_keep_their_rest_vertices()
    {
        var drawable = ModelAnimationTests.Signs();
        var scene = GtaScene.Build(drawable, []);
        var moving = GtaWorldAssets.From(new WorldAssetKey(1, 2), scene, [drawable], animation: ModelAnimationTests.Clip());
        var cloth = new DrawableScene
        {
            Box = scene.Box, Origin = scene.Origin, Vertices = scene.Vertices, Indices = scene.Indices,
            Materials = scene.Materials, Parts = scene.Parts,
            Cloth = new Rendering.Cloth.ClothSheet([Vector3.Zero, Vector3.UnitX, Vector3.UnitY], 1, [], [0, 1, 2]),
        };
        var hanging = GtaWorldAssets.From(new WorldAssetKey(2, 2), cloth, [drawable]);
        foreach (WorldAsset asset in new[] { moving, hanging })
        {
            WorldVertex[] rest = asset.Layout.Rest;
            asset.Layout.Release();
            Assert.NotEmpty(rest);
            Assert.Same(rest, asset.Layout.Rest);
        }
        Assert.NotNull(moving.Motion());
        Assert.Throws<ArgumentException>(() => new WorldLayout().Pack(cloth, cloth.Vertices, cloth.Indices, rent: true));
        Assert.Throws<ArgumentException>(() => GtaWorldAssets.From(moving.Key, scene, [drawable], animation: moving.Animation, upload: new WorldLayout()));
    }

    // Two places far apart, each with a model of its own, read as often as it's asked for.
    private sealed class TwoPlaces(WorldLodGraph lod) : WorldIndex(Path.GetTempPath(), 0, lod)
    {
        internal readonly ConcurrentDictionary<WorldAssetKey, int> Reads = new();

        public override GameModule Module => GameCatalog.Modules[0];

        // Map 9 is there by day.
        public override IReadOnlySet<uint> ClosedMaps(int hour, string? weather) => new HashSet<uint>(hour is >= 6 and < 20 ? [] : [9u]);

        public override WorldAsset LoadAsset(WorldAssetKey key)
        {
            Reads.AddOrUpdate(key, 1, (_, count) => count + 1);
            FiveFury.Drawables.Drawable drawable = FiveFury.Ydr.Ydr.Read(TestDrawables.Triangle()).Drawable;
            return GtaWorldAssets.From(key, GtaScene.Build(drawable, []), [drawable]);
        }

        public override Func<WorldLodNode, CancellationToken, WorldLodNode>? CreateGrass() => null;

        public override WorldFile? Locate(uint hash, byte extension) => null;

        public override Rendering.World.WorldEnvironment CreateEnvironment() => Rendering.World.WorldEnvironment.None;

        public override string NameOf(uint hash) => hash.ToString("X8");
    }

    [Fact]
    public void A_model_left_behind_is_let_go_after_the_wait_and_read_again_when_the_camera_comes_back()
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            var (renderer, target, view) = Scene(gpu);
            Vector3 here = new(0, 0, 0), there = new(5000, 0, 0);
            WorldLodNode near = new(new WorldEntityId(1, 0), null, new WorldAssetKey(1, 2), Matrix4x4.CreateTranslation(here), here, 1, 100, 0, 0),
                far = new(new WorldEntityId(1, 1), null, new WorldAssetKey(2, 2), Matrix4x4.CreateTranslation(there), there, 1, 100, 0, 0);
            var index = new TwoPlaces(new WorldLodGraph([near, far]));
            using var streamer = new WorldStreamer(index);
            // A tenth of a second of streaming a frame, until what's waited for is so.
            void Frames(Func<bool> done, string what)
            {
                var clock = Stopwatch.StartNew();
                while (!done())
                {
                    Assert.True(clock.Elapsed < TimeSpan.FromSeconds(60), $"Timed out waiting for {what}.");
                    streamer.Update(renderer, .1f, 13);
                    renderer.RenderTo(view);
                    Thread.Sleep(2);
                }
            }
            void Go(Vector3 at) => renderer.Camera.Place(at + new Vector3(0, -5, 1), -MathF.PI / 2, 0);
            Go(here);
            Frames(() => renderer.IsWorldReady(near.Asset), "the model here");
            Assert.False(renderer.IsWorldReady(far.Asset));
            // The camera goes far away: the model there comes in, and the one left behind stays while it waits.
            streamer.ReleaseAfter = 1e9;
            Go(there);
            Frames(() => renderer.IsWorldReady(far.Asset), "the model there");
            Assert.True(renderer.IsWorldReady(near.Asset));
            Assert.Equal(0, renderer.WorldReleased);
            // Its wait over, it's let go; the one the cut asks for isn't.
            streamer.ReleaseAfter = 3;
            Frames(() => !renderer.IsWorldReady(near.Asset), "the model left behind to go");
            Assert.True(renderer.IsWorldReady(far.Asset));
            Assert.Equal(1, renderer.WorldReleased);
            Assert.Equal(1, index.Reads[near.Asset]);
            // Back where it was, it's read and put up again.
            Go(here);
            Frames(() => renderer.IsWorldReady(near.Asset), "the model here again");
            Assert.Equal(2, index.Reads[near.Asset]);
            renderer.Dispose();
            target.Destroy();
        }
    }

    [Fact]
    public void A_map_there_by_day_is_neither_read_nor_drawn_at_night_unless_the_user_has_it_open()
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            var (renderer, target, view) = Scene(gpu);
            WorldLodNode street = new(new WorldEntityId(1, 0), null, new WorldAssetKey(1, 2), Matrix4x4.Identity, Vector3.Zero, 1, 100, 0, 0),
                stall = new(new WorldEntityId(9, 0), null, new WorldAssetKey(2, 2), Matrix4x4.CreateTranslation(1, 0, 0), Vector3.UnitX, 1, 100, 0, 0);
            var index = new TwoPlaces(new WorldLodGraph([street, stall]));
            using var streamer = new WorldStreamer(index);
            renderer.Camera.Place(new Vector3(0, -5, 1), -MathF.PI / 2, 0);
            void At(float hour, int drawn, string what)
            {
                var clock = Stopwatch.StartNew();
                while (!renderer.IsWorldReady(street.Asset) || renderer.WorldDrawnCount != drawn)
                {
                    Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), $"{renderer.WorldDrawnCount} drawn, not {drawn}: {what}.");
                    streamer.Update(renderer, .1f, hour);
                    renderer.RenderTo(view);
                    Thread.Sleep(2);
                }
            }
            At(23, 1, "the street alone at night");
            Assert.False(index.Reads.ContainsKey(stall.Asset));
            At(13, 2, "the stall too by day");
            At(23, 1, "gone again at night");
            streamer.SetPlaced([], null, open: new HashSet<uint> { 9 });
            At(23, 2, "its map open at night");
            streamer.SetPlaced([], null);
            At(23, 1, "and closed");
            renderer.Dispose();
            target.Destroy();
        }
    }

    // The GPU layer's own count of the memory its device's buffers and textures hold.
    private static ulong DeviceBytes(GpuDevice gpu)
    {
        gpu.Device.Poll(wait: true);
        var (buffers, textures, _) = gpu.Device.MemoryCounters();
        return (ulong)(buffers + textures);
    }

    [Fact]
    public void A_page_emptied_gives_its_memory_back_to_the_system()
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            const ulong Megabyte = 1024 * 1024;
            // What other renderers destroyed, or left to be collected, is gone before counting.
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Submit(gpu);
            ulong before = DeviceBytes(gpu);
            var pages = new WorldBufferPages(gpu.Device, HikariHopper.Gpu.BufferUsage.Vertex | HikariHopper.Gpu.BufferUsage.CopyDst);
            // Four pages' worth of ranges, each written so the memory is there.
            byte[] data = new byte[2 * Megabyte];
            WorldSlice[] slices = [.. Enumerable.Range(0, (int)(4 * WorldBufferPages.DefaultPageBytes / (2 * Megabyte))).Select(_ => pages.Allocate(2 * Megabyte))];
            foreach (WorldSlice slice in slices)
                gpu.Queue.WriteBuffer(slice.Buffer, slice.Offset, (ReadOnlySpan<byte>)data);
            Submit(gpu);
            Assert.Equal(4, pages.Buffers);
            ulong held = DeviceBytes(gpu);
            Assert.True(held >= before + 4 * WorldBufferPages.DefaultPageBytes, $"{before} then {held}");
            // All given back: one page is kept for what comes next, and the system has the others' memory again.
            foreach (WorldSlice slice in slices)
                pages.Free(slice);
            Assert.Equal(1, pages.Buffers);
            Submit(gpu);
            ulong after = DeviceBytes(gpu);
            Assert.True(after <= held - 3 * WorldBufferPages.DefaultPageBytes, $"{held} then {after}");
            pages.Clear();
        }
    }

    // What's destroyed goes once the GPU is done with the commands before it.
    private static void Submit(GpuDevice gpu)
    {
        for (int i = 0; i < 20; i++)
        {
            gpu.Queue.Submit(gpu.Device.CreateCommandEncoder().Finish());
            Thread.Sleep(10);
        }
    }
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class WorldMemoryCollection
{
    public const string Name = "World memory";
}
