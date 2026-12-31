using System.Numerics;
using HikariHopper.Rendering;

namespace HikariHopper.Tests;

// The world's GPU side, without a game: every game's pipelines and a frame of it, with its shadow, raise no GPU errors.
public sealed class WorldRenderingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_worlds_pipelines_compile_and_its_frames_raise_no_GPU_errors(bool direct)
    {
        ViewportRenderer.DirectWorldDraws = direct;
        GpuDevice gpu = GpuDevice.Shared;
        lock (gpu.Gate)
        {
            var renderer = new ViewportRenderer(gpu);
            HikariHopper.Gpu.Texture target = gpu.Device.CreateTexture(new HikariHopper.Gpu.TextureDescriptor
            {
                Usage = HikariHopper.Gpu.TextureUsage.RenderAttachment,
                Dimension = HikariHopper.Gpu.TextureDimension.D2,
                Size = new HikariHopper.Gpu.Extent3D(64, 32, 1),
                Format = renderer.PresentFormat,
                MipLevelCount = 1,
                SampleCount = 1,
            });
            gpu.Device.PushErrorScope(HikariHopper.Gpu.ErrorFilter.Validation);
            renderer.CreateWorldPipelines();
            renderer.CreatePickPipelines();
            // Each game's: RDR2's material, and GTA V's surfaces and terrain, drawn, cast and picked.
            foreach (MaterialFamily family in renderer.Families)
            {
                family.CreateWorld();
                family.CreatePick();
            }
            renderer.Resize(64, 32);
            renderer.WorldShown = true;
            renderer.Shadows = true;
            renderer.Camera.Frame(new Vector3(-300, 740, 132), 20);
            renderer.Camera.Free = true;
            renderer.Camera.Place(new Vector3(-300, 740, 132), -MathF.PI / 2, .18f);
            renderer.SetTime(14);
            renderer.RenderTo(target.CreateView());
            // Nothing streamed: nothing under the pointer.
            Assert.Null(renderer.PickWorldAt(32, 16));
            var (type, message) = gpu.Device.PopErrorScopeSync(5_000_000_000);
            Assert.True(type == HikariHopper.Gpu.ErrorType.NoError, message);
            Assert.Equal(WorldShadowCount, renderer.CascadesCast);
            renderer.Dispose();
            target.Destroy();
        }
        ViewportRenderer.DirectWorldDraws = false;
    }

    [Fact]
    public void A_texture_read_again_for_another_asset_is_the_one_on_the_GPU_and_its_pixels_go()
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            var renderer = new ViewportRenderer(gpu);
            gpu.Device.PushErrorScope(HikariHopper.Gpu.ErrorFilter.Validation);
            var weak = new List<WeakReference>();
            // Two assets reading the same dictionary's texture, each its own read of it: different objects, one texture.
            void Add(uint hash)
            {
                var dictionary = new FiveFury.Textures.TextureDictionary();
                var texture = new FiveFury.Textures.Texture("road_d", 4, 4, CommonFury.Textures.TextureFormat.BC1Unorm, 1, new byte[8]);
                dictionary.Textures.Add(texture);
                weak.Add(new WeakReference(texture));
                FiveFury.Drawables.Drawable drawable = FiveFury.Ydr.Ydr.Read(TestDrawables.Triangle(diffuseName: "road_d")).Drawable;
                DrawableScene scene = GtaScene.Build(drawable, [dictionary]);
                Assert.Same(Gta5Textures.Of(texture), scene.Materials.Single().Gta().Diffuse);
                var asset = GtaWorldAssets.From(new HikariHopper.Rendering.World.WorldAssetKey(hash, 2), scene, [drawable],
                    read => new Rendering.World.WorldTextureId(7, 9));
                Assert.True(renderer.AddWorldAsset(asset, new HashSet<HikariHopper.Rendering.World.WorldAssetKey>(), long.MaxValue));
                while (renderer.HasPendingWorldUpload)
                    renderer.ProcessWorldUploads();
            }
            Add(1);
            Add(2);
            Assert.True(renderer.IsWorldReady(new HikariHopper.Rendering.World.WorldAssetKey(1, 2)) && renderer.IsWorldReady(new HikariHopper.Rendering.World.WorldAssetKey(2, 2)));
            Assert.Equal(1, renderer.WorldTextureCount);
            // Up, nothing holds the textures read (nor their pixels).
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.All(weak, reference => Assert.False(reference.IsAlive));
            var (type, message) = gpu.Device.PopErrorScopeSync(5_000_000_000);
            Assert.True(type == HikariHopper.Gpu.ErrorType.NoError, message);
            renderer.ClearWorld();
            Assert.Equal(0, renderer.WorldTextureCount);
            renderer.Dispose();
        }
    }

    [Fact]
    public void A_model_s_own_texture_read_again_is_the_one_on_the_GPU_and_its_pixels_go()
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            var renderer = new ViewportRenderer(gpu);
            gpu.Device.PushErrorScope(HikariHopper.Gpu.ErrorFilter.Validation);
            var weak = new List<WeakReference>();
            byte[] ydr = TestDrawables.Triangle(diffuse: Textures.TextureTestKit.Bgra("own_d", 4, 4, [10, 20, 30, 255]));
            // Two assets with the same texture of their own, which no dictionary names, each its own read of it: different
            // objects, the same pixels, one texture.
            void Add(uint hash)
            {
                FiveFury.Drawables.Drawable drawable = FiveFury.Ydr.Ydr.Read(ydr).Drawable;
                DrawableScene scene = GtaScene.Build(drawable, []);
                weak.Add(new WeakReference(scene.Materials.Single().Gta().Diffuse ?? throw new InvalidOperationException("no texture")));
                var asset = GtaWorldAssets.From(new HikariHopper.Rendering.World.WorldAssetKey(hash, 2), scene, [drawable]);
                Assert.True(renderer.AddWorldAsset(asset, new HashSet<HikariHopper.Rendering.World.WorldAssetKey>(), long.MaxValue));
                while (renderer.HasPendingWorldUpload)
                    renderer.ProcessWorldUploads();
            }
            Add(1);
            Add(2);
            Assert.True(renderer.IsWorldReady(new HikariHopper.Rendering.World.WorldAssetKey(1, 2)) && renderer.IsWorldReady(new HikariHopper.Rendering.World.WorldAssetKey(2, 2)));
            Assert.Equal(1, renderer.WorldTextureCount);
            // Up, nothing holds the textures read (nor their pixels).
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.All(weak, reference => Assert.False(reference.IsAlive));
            var (type, message) = gpu.Device.PopErrorScopeSync(5_000_000_000);
            Assert.True(type == HikariHopper.Gpu.ErrorType.NoError, message);
            renderer.ClearWorld();
            Assert.Equal(0, renderer.WorldTextureCount);
            renderer.Dispose();
        }
    }

    [Fact]
    public void An_asset_is_charged_what_it_keeps_on_the_GPU_and_a_texture_two_bind_once()
    {
        byte[] ydr = TestDrawables.Triangle(diffuse: Textures.TextureTestKit.Bgra("own_d", 16, 16, [10, 20, 30, 255]));
        Rendering.World.WorldAsset Read(uint hash)
        {
            FiveFury.Drawables.Drawable drawable = FiveFury.Ydr.Ydr.Read(ydr).Drawable;
            return GtaWorldAssets.From(new HikariHopper.Rendering.World.WorldAssetKey(hash, 2), GtaScene.Build(drawable, []), [drawable]);
        }
        Rendering.World.WorldAsset first = Read(1), second = Read(2);
        long pixels = first.Scene.Materials.Single().Gta().Diffuse!.Data.Length;
        // Its vertices and indexes once, its material's values, and its texture's pixels once: not what reading it took.
        long geometry = (long)first.Layout.Vertices.Length * Rendering.World.WorldVertex.Size + first.Layout.Indices.Length * sizeof(uint);
        Assert.Equal(geometry + Math.Max(Rdr2Material.UniformBytes, SurfaceMaterial.UniformBytes) + 1024 + first.LightBones.Bytes, first.MemoryCost.OwnedBytes);
        Assert.Equal([pixels], first.MemoryCost.Shared.Select(shared => shared.Bytes));
        Assert.Equal(first.MemoryCost.OwnedBytes + pixels, first.Bytes);
        // The two read the same texture: it's one allocation, counted once between them.
        Assert.Equal(first.MemoryCost.Shared.Single().Identity, second.MemoryCost.Shared.Single().Identity);
        Assert.Equal(first.MemoryCost.OwnedBytes + second.MemoryCost.OwnedBytes + pixels,
            HikariHopper.Rendering.World.WorldMemoryCost.Total([first.MemoryCost, second.MemoryCost]));
        // One of the same name and shape but other pixels is another allocation.
        byte[] other = TestDrawables.Triangle(diffuse: Textures.TextureTestKit.Bgra("own_d", 16, 16, [30, 20, 10, 255]));
        FiveFury.Drawables.Drawable otherDrawable = FiveFury.Ydr.Ydr.Read(other).Drawable;
        Rendering.World.WorldAsset third = GtaWorldAssets.From(new HikariHopper.Rendering.World.WorldAssetKey(3, 2),
            GtaScene.Build(otherDrawable, []), [otherDrawable]);
        Assert.NotEqual(first.MemoryCost.Shared.Single().Identity, third.MemoryCost.Shared.Single().Identity);
    }

    [Fact]
    public void A_model_whose_shadow_proxy_is_only_in_its_first_level_casts_it_past_that_level_s_reach()
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            var renderer = new ViewportRenderer(gpu);
            HikariHopper.Gpu.Texture target = gpu.Device.CreateTexture(new HikariHopper.Gpu.TextureDescriptor
            {
                Usage = HikariHopper.Gpu.TextureUsage.RenderAttachment,
                Dimension = HikariHopper.Gpu.TextureDimension.D2,
                Size = new HikariHopper.Gpu.Extent3D(64, 32, 1),
                Format = renderer.PresentFormat,
                MipLevelCount = 1,
                SampleCount = 1,
            });
            HikariHopper.Gpu.TextureView view = target.CreateView();
            renderer.Resize(64, 32);
            renderer.WorldShown = true;
            renderer.Shadows = true;
            renderer.SetTime(14);
            renderer.Camera.Frame(new Vector3(0, -50, 1), 20);
            renderer.Camera.Free = true;
            renderer.Camera.Place(new Vector3(0, -50, 1), -MathF.PI / 2, 0);
            gpu.Device.PushErrorScope(HikariHopper.Gpu.ErrorFilter.Validation);
            // A tree as the game's are made: its first level, to 10 m, drawn and cast; its second drawn only.
            var builder = new FiveFury.Drawables.DrawableBuilder { Name = "tree" };
            builder.Materials.Add(new FiveFury.Drawables.DrawableMaterialInput { Name = "surface", Shader = "default" });
            foreach (var (lod, mask) in new[]
            {
                (CommonFury.Assets.DrawableLod.High, FiveFury.Drawables.DrawableRenderMask.Default | FiveFury.Drawables.DrawableRenderMask.Shadow),
                (CommonFury.Assets.DrawableLod.Medium, FiveFury.Drawables.DrawableRenderMask.Default),
            })
            {
                var model = new FiveFury.Drawables.DrawableModelInput { Lod = lod, RenderMask = mask };
                model.Meshes.Add(new FiveFury.Drawables.DrawableMeshInput([new(0, 0, 0), new(1, 0, 0), new(0, 0, 1)], [0, 1, 2], "surface"));
                builder.Models.Add(model);
            }
            builder.LodDistances[CommonFury.Assets.DrawableLod.High] = 10;
            FiveFury.Drawables.Drawable drawable = FiveFury.Ydr.Ydr.Read(
                new FiveFury.Ydr.Ydr(builder.Build(FiveFury.GameTarget.Legacy), FiveFury.GameTarget.Legacy).Write()).Drawable;
            var key = new HikariHopper.Rendering.World.WorldAssetKey(1, 2);
            var asset = GtaWorldAssets.From(key, GtaScene.Build(drawable, []), [drawable]);
            Assert.Equal((0b11, 0b01), (asset.LodMask, asset.CasterLods));
            Assert.True(renderer.AddWorldAsset(asset, new HashSet<HikariHopper.Rendering.World.WorldAssetKey>(), long.MaxValue));
            while (renderer.HasPendingWorldUpload)
                renderer.ProcessWorldUploads();
            // 50 m from the camera: in view at its second level, which casts nothing.
            var node = new HikariHopper.Rendering.World.WorldLodNode(new HikariHopper.Rendering.World.WorldEntityId(1, 0), null, key, Matrix4x4.Identity, new Vector3(.5f, 0, .5f), 1, 1000, 0, 0);
            renderer.SetWorldSelection(new HikariHopper.Rendering.World.WorldSelection([node], [key]));
            renderer.RenderTo(view);
            Assert.Equal(WorldShadowCount, renderer.CascadesCast);
            Assert.Equal((0, 1), (renderer.WorldPlacementsAt(key, 0).View, renderer.WorldPlacementsAt(key, 1).View));
            // Its shadow is its first level's, in every cascade it reaches; nothing is cast of the level in view.
            Assert.True(renderer.WorldPlacementsAt(key, 0).Cast > 0, "The model cast no shadow past its first level's reach.");
            Assert.Equal(0, renderer.WorldPlacementsAt(key, 1).Cast);
            var (type, message) = gpu.Device.PopErrorScopeSync(5_000_000_000);
            Assert.True(type == HikariHopper.Gpu.ErrorType.NoError, message);
            renderer.Dispose();
            target.Destroy();
        }
    }

    [Fact]
    public void A_placement_moved_has_the_cascades_it_touches_cast_in_the_frame_it_moves_not_in_their_turn()
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            var renderer = new ViewportRenderer(gpu);
            HikariHopper.Gpu.Texture target = gpu.Device.CreateTexture(new HikariHopper.Gpu.TextureDescriptor
            {
                Usage = HikariHopper.Gpu.TextureUsage.RenderAttachment,
                Dimension = HikariHopper.Gpu.TextureDimension.D2,
                Size = new HikariHopper.Gpu.Extent3D(64, 32, 1),
                Format = renderer.PresentFormat,
                MipLevelCount = 1,
                SampleCount = 1,
            });
            HikariHopper.Gpu.TextureView view = target.CreateView();
            renderer.Resize(64, 32);
            renderer.WorldShown = true;
            renderer.Shadows = true;
            renderer.SetTime(14);
            renderer.Camera.Frame(new Vector3(0, -50, 1), 20);
            renderer.Camera.Free = true;
            renderer.Camera.Place(new Vector3(0, -50, 1), -MathF.PI / 2, 0);
            gpu.Device.PushErrorScope(HikariHopper.Gpu.ErrorFilter.Validation);
            var builder = new FiveFury.Drawables.DrawableBuilder { Name = "shed" };
            builder.Materials.Add(new FiveFury.Drawables.DrawableMaterialInput { Name = "surface", Shader = "default" });
            var model = new FiveFury.Drawables.DrawableModelInput
            {
                Lod = CommonFury.Assets.DrawableLod.High,
                RenderMask = FiveFury.Drawables.DrawableRenderMask.Default | FiveFury.Drawables.DrawableRenderMask.Shadow,
            };
            model.Meshes.Add(new FiveFury.Drawables.DrawableMeshInput([new(0, 0, 0), new(4, 0, 0), new(0, 0, 4)], [0, 1, 2], "surface"));
            builder.Models.Add(model);
            FiveFury.Drawables.Drawable drawable = FiveFury.Ydr.Ydr.Read(
                new FiveFury.Ydr.Ydr(builder.Build(FiveFury.GameTarget.Legacy), FiveFury.GameTarget.Legacy).Write()).Drawable;
            var key = new HikariHopper.Rendering.World.WorldAssetKey(1, 2);
            Assert.True(renderer.AddWorldAsset(GtaWorldAssets.From(key, GtaScene.Build(drawable, []), [drawable]),
                new HashSet<HikariHopper.Rendering.World.WorldAssetKey>(), long.MaxValue));
            while (renderer.HasPendingWorldUpload)
                renderer.ProcessWorldUploads();
            var node = new HikariHopper.Rendering.World.WorldLodNode(new HikariHopper.Rendering.World.WorldEntityId(1, 0), null, key, Matrix4x4.Identity, new Vector3(2, 0, 2), 3, 1000, 0, 0);
            renderer.SetWorldSelection(new HikariHopper.Rendering.World.WorldSelection([node], [key]));
            for (int i = 0; i < 6; i++)
                renderer.RenderTo(view);
            // Still: nothing is cast again.
            long settled = renderer.CascadesCast;
            renderer.RenderTo(view);
            Assert.Equal(settled, renderer.CascadesCast);
            // Dragged a frame at a time: every frame casts the cascades it's in, rather than the nearest every frame and
            // the others in turn, which shadowed it by itself where it had stood.
            var cast = new List<long>();
            for (int step = 1; step <= 8; step++)
            {
                long before = renderer.CascadesCast;
                renderer.MoveWorldPlacement(node, -1, Matrix4x4.CreateTranslation(0, 0, step * 2f));
                renderer.RenderTo(view);
                cast.Add(renderer.CascadesCast - before);
            }
            // Here it's in reach of all four: before, two a frame were cast, the nearest and one of the others in turn.
            Assert.All(cast, count => Assert.Equal(WorldShadowCount, count));
            var (type, message) = gpu.Device.PopErrorScopeSync(5_000_000_000);
            Assert.True(type == HikariHopper.Gpu.ErrorType.NoError, message);
            renderer.Dispose();
            target.Destroy();
        }
    }

    [Theory]
    [InlineData(60, 2, 2)]
    [InlineData(250, .2, .7)]
    public void Shadows_are_cast_no_more_often_a_second_the_faster_frames_are(int rate, double least, double most)
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            var renderer = new ViewportRenderer(gpu);
            HikariHopper.Gpu.Texture target = gpu.Device.CreateTexture(new HikariHopper.Gpu.TextureDescriptor
            {
                Usage = HikariHopper.Gpu.TextureUsage.RenderAttachment,
                Dimension = HikariHopper.Gpu.TextureDimension.D2,
                Size = new HikariHopper.Gpu.Extent3D(64, 32, 1),
                Format = renderer.PresentFormat,
                MipLevelCount = 1,
                SampleCount = 1,
            });
            HikariHopper.Gpu.TextureView view = target.CreateView();
            renderer.Resize(64, 32);
            renderer.WorldShown = renderer.Shadows = true;
            renderer.SetTime(14);
            renderer.Camera.Frame(new Vector3(0, -50, 1), 20);
            renderer.Camera.Free = true;
            void Frame(int i, float yaw)
            {
                renderer.Camera.Place(new Vector3(MathF.Sin(i * .02f), -50, 1), yaw, 0);
                renderer.FrameSeconds = 1f / rate;
                renderer.RenderTo(view);
            }
            for (int i = 0; i < 8; i++)
                Frame(i, -1.5f);
            // Moving a little: two a frame at 60 frames a second; at 250, only once each has had its time.
            long before = renderer.CascadesCast;
            for (int i = 0; i < 100; i++)
                Frame(i, -1.5f);
            Assert.InRange((renderer.CascadesCast - before) / 100.0, least, most);
            // Turned right round, the nearest is cast in that very frame.
            before = renderer.CascadesCast;
            Frame(100, 1.6f);
            Assert.True(renderer.CascadesCast > before);
            // Still, each is cast a last time and then none.
            for (int i = 0; i < rate / 10; i++)
                Frame(100, 1.6f);
            before = renderer.CascadesCast;
            Frame(100, 1.6f);
            Assert.Equal(before, renderer.CascadesCast);
            renderer.Dispose();
            target.Destroy();
        }
    }

    [Fact]
    public void A_moving_camera_s_frame_is_drawn_from_where_the_camera_is_now()
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            var renderer = new ViewportRenderer(gpu);
            HikariHopper.Gpu.Texture target = gpu.Device.CreateTexture(new HikariHopper.Gpu.TextureDescriptor
            {
                Usage = HikariHopper.Gpu.TextureUsage.RenderAttachment,
                Dimension = HikariHopper.Gpu.TextureDimension.D2,
                Size = new HikariHopper.Gpu.Extent3D(64, 32, 1),
                Format = renderer.PresentFormat,
                MipLevelCount = 1,
                SampleCount = 1,
            });
            HikariHopper.Gpu.TextureView view = target.CreateView();
            renderer.Resize(64, 32);
            renderer.WorldShown = true;
            renderer.Camera.Frame(new Vector3(195, -1030, 62), 20);
            renderer.Camera.Free = true;
            renderer.Camera.Place(new Vector3(195, -1030, 62), -MathF.PI / 2, .2f);
            renderer.RenderTo(view);
            // Flown 30 m sideways between frames: the point 10 m ahead of the camera now is in the middle of this frame, its
            // origin the camera, not where it was the frame before.
            renderer.Camera.Fly(0, 1, 0, 1);
            renderer.RenderTo(view);
            var (matrix, origin) = renderer.SceneView;
            Assert.Equal(renderer.Camera.Eye, origin);
            Vector4 ahead = Vector4.Transform(new Vector4(renderer.Camera.Eye + renderer.Camera.Forward * 10 - origin, 1), matrix);
            Assert.Equal(0, ahead.X / ahead.W, 3);
            Assert.Equal(0, ahead.Y / ahead.W, 3);
            renderer.Dispose();
            target.Destroy();
        }
    }

    [Fact]
    public void A_placement_leaving_the_coverage_fades_out_while_the_one_replacing_it_fades_in()
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            var renderer = new ViewportRenderer(gpu);
            HikariHopper.Gpu.Texture target = gpu.Device.CreateTexture(new HikariHopper.Gpu.TextureDescriptor
            {
                Usage = HikariHopper.Gpu.TextureUsage.RenderAttachment,
                Dimension = HikariHopper.Gpu.TextureDimension.D2,
                Size = new HikariHopper.Gpu.Extent3D(64, 32, 1),
                Format = renderer.PresentFormat,
                MipLevelCount = 1,
                SampleCount = 1,
            });
            HikariHopper.Gpu.TextureView view = target.CreateView();
            renderer.Resize(64, 32);
            renderer.WorldShown = true;
            renderer.Camera.Frame(new Vector3(0, -5, 1), 20);
            renderer.Camera.Free = true;
            renderer.Camera.Place(new Vector3(0, -5, 1), -MathF.PI / 2, 0);
            gpu.Device.PushErrorScope(HikariHopper.Gpu.ErrorFilter.Validation);
            // A low-detail model and the one replacing it, both up.
            HikariHopper.Rendering.World.WorldLodNode Place(uint hash, int index)
            {
                FiveFury.Drawables.Drawable drawable = FiveFury.Ydr.Ydr.Read(TestDrawables.Triangle()).Drawable;
                var key = new HikariHopper.Rendering.World.WorldAssetKey(hash, 2);
                Assert.True(renderer.AddWorldAsset(GtaWorldAssets.From(key, GtaScene.Build(drawable, []), [drawable]),
                    new HashSet<HikariHopper.Rendering.World.WorldAssetKey>(), long.MaxValue));
                while (renderer.HasPendingWorldUpload)
                    renderer.ProcessWorldUploads();
                return new HikariHopper.Rendering.World.WorldLodNode(new HikariHopper.Rendering.World.WorldEntityId(1, index), null, key, Matrix4x4.Identity, new Vector3(.5f, .5f, 0), 1, 100, 0, 0);
            }
            HikariHopper.Rendering.World.WorldLodNode low = Place(1, 0), high = Place(2, 1);
            renderer.SetWorldSelection(new HikariHopper.Rendering.World.WorldSelection([low], [low.Asset]));
            renderer.RenderTo(view);
            Assert.Equal(0, renderer.WorldFadingOut);
            // Replaced: it stays drawn, fading out, as long as the fade lasts, then goes.
            renderer.SetWorldSelection(new HikariHopper.Rendering.World.WorldSelection([high], [high.Asset]));
            renderer.RenderTo(view);
            Assert.Equal(1, renderer.WorldFadingOut);
            Thread.Sleep(TimeSpan.FromSeconds(ViewportRenderer.LodFadeSeconds + .15));
            renderer.RenderTo(view);
            Assert.Equal(0, renderer.WorldFadingOut);
            var (type, message) = gpu.Device.PopErrorScopeSync(5_000_000_000);
            Assert.True(type == HikariHopper.Gpu.ErrorType.NoError, message);
            renderer.Dispose();
            target.Destroy();
        }
    }

    [Fact]
    public void A_placement_joining_or_leaving_an_asset_moves_none_of_its_others_and_takes_the_gap_one_left()
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            var renderer = new ViewportRenderer(gpu);
            HikariHopper.Gpu.Texture target = gpu.Device.CreateTexture(new HikariHopper.Gpu.TextureDescriptor
            {
                Usage = HikariHopper.Gpu.TextureUsage.RenderAttachment,
                Dimension = HikariHopper.Gpu.TextureDimension.D2,
                Size = new HikariHopper.Gpu.Extent3D(64, 32, 1),
                Format = renderer.PresentFormat,
                MipLevelCount = 1,
                SampleCount = 1,
            });
            HikariHopper.Gpu.TextureView view = target.CreateView();
            renderer.Resize(64, 32);
            renderer.WorldShown = true;
            renderer.Camera.Frame(new Vector3(0, -5, 1), 20);
            renderer.Camera.Free = true;
            renderer.Camera.Place(new Vector3(0, -5, 1), -MathF.PI / 2, 0);
            gpu.Device.PushErrorScope(HikariHopper.Gpu.ErrorFilter.Validation);
            FiveFury.Drawables.Drawable drawable = FiveFury.Ydr.Ydr.Read(TestDrawables.Triangle()).Drawable;
            var key = new HikariHopper.Rendering.World.WorldAssetKey(1, 2);
            Assert.True(renderer.AddWorldAsset(GtaWorldAssets.From(key, GtaScene.Build(drawable, []), [drawable]),
                new HashSet<HikariHopper.Rendering.World.WorldAssetKey>(), long.MaxValue));
            while (renderer.HasPendingWorldUpload)
                renderer.ProcessWorldUploads();
            // Placements of the one asset, a metre apart.
            HikariHopper.Rendering.World.WorldLodNode[] nodes = [.. Enumerable.Range(0, 80).Select(i => new HikariHopper.Rendering.World.WorldLodNode(new HikariHopper.Rendering.World.WorldEntityId(1, i), null, key,
                Matrix4x4.CreateTranslation(i, 0, 0), new Vector3(i + .5f, .5f, 0), 1, 100, 0, 0))];
            void Cover(params HikariHopper.Rendering.World.WorldLodNode[] covered)
            {
                renderer.SetWorldSelection(new HikariHopper.Rendering.World.WorldSelection(covered, [key]));
                renderer.RenderTo(view);
                Assert.True(renderer.WorldSourcesMatchCoverage());
            }
            void FadesEnd()
            {
                Thread.Sleep(TimeSpan.FromSeconds(ViewportRenderer.LodFadeSeconds + .15));
                renderer.RenderTo(view);
                Assert.Equal(0, renderer.WorldFadingOut);
                Assert.True(renderer.WorldSourcesMatchCoverage());
            }
            var (a, b, c, d, e) = (nodes[0], nodes[1], nodes[2], nodes[3], nodes[4]);
            Cover(a, b, c);
            Assert.Equal((3, 3), renderer.WorldSourceRows(key));
            // One leaves, fading out where it was; one comes in, fading in after them; the others stay put.
            Cover(a, c, d);
            Assert.Equal((4, 4), renderer.WorldSourceRows(key));
            Assert.Equal((0, 2, 3), (renderer.WorldSourceRow(a).Row, renderer.WorldSourceRow(c).Row, renderer.WorldSourceRow(d).Row));
            Assert.Equal(-1f, renderer.WorldSourceRow(b).Normal.M24);
            Assert.Equal(1f, renderer.WorldSourceRow(d).Normal.M24);
            Assert.Equal(0f, renderer.WorldSourceRow(a).Normal.M24);
            // Faded out, it leaves its row as a gap, which the next to come in takes.
            FadesEnd();
            Assert.Equal((4, 3), renderer.WorldSourceRows(key));
            Cover(a, c, d, e);
            Assert.Equal(1, renderer.WorldSourceRow(e).Row);
            Assert.Equal((4, 4), renderer.WorldSourceRows(key));
            // Once gaps are half the storage, it's laid out again without them.
            FadesEnd();
            Cover(nodes);
            Assert.Equal((80, 80), renderer.WorldSourceRows(key));
            FadesEnd();
            Cover(a);
            FadesEnd();
            Assert.Equal((80, 1), renderer.WorldSourceRows(key));
            Cover(a, b);
            Assert.Equal((2, 2), renderer.WorldSourceRows(key));
            var (type, message) = gpu.Device.PopErrorScopeSync(5_000_000_000);
            Assert.True(type == HikariHopper.Gpu.ErrorType.NoError, message);
            renderer.Dispose();
            target.Destroy();
        }
    }

    [Fact]
    public void A_camera_at_rest_sees_more_as_its_field_of_view_widens_and_less_as_it_narrows()
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            using var renderer = new ViewportRenderer(gpu);
            HikariHopper.Gpu.Texture target = gpu.Device.CreateTexture(new HikariHopper.Gpu.TextureDescriptor
            {
                Usage = HikariHopper.Gpu.TextureUsage.RenderAttachment,
                Dimension = HikariHopper.Gpu.TextureDimension.D2,
                Size = new HikariHopper.Gpu.Extent3D(64, 32, 1),
                Format = renderer.PresentFormat,
                MipLevelCount = 1,
                SampleCount = 1,
            });
            HikariHopper.Gpu.TextureView view = target.CreateView();
            renderer.Resize(64, 32);
            renderer.WorldShown = true;
            renderer.Camera.Frame(new Vector3(0, -5, 1), 20);
            renderer.Camera.Free = true;
            renderer.Camera.Place(new Vector3(0, -5, 1), -MathF.PI / 2, 0);
            var key = new HikariHopper.Rendering.World.WorldAssetKey(1, 2);
            Assert.True(renderer.AddWorldAsset(Square(key, 1, 0, "default"), new HashSet<HikariHopper.Rendering.World.WorldAssetKey>(), long.MaxValue));
            while (renderer.HasPendingWorldUpload)
                renderer.ProcessWorldUploads();
            renderer.SetWorldSelection(new HikariHopper.Rendering.World.WorldSelection([.. Enumerable.Range(0, 40).Select(i => new HikariHopper.Rendering.World.WorldLodNode(
                new HikariHopper.Rendering.World.WorldEntityId(1, i), null, key, Matrix4x4.CreateTranslation(i, 0, 0), new Vector3(i, 0, 0), .5f, 100, 0, 0))], [key]));
            int Seen(float fieldOfView)
            {
                renderer.Camera.FieldOfView = fieldOfView;
                renderer.RenderTo(view);
                return renderer.WorldDrawnCount;
            }
            int usual = Seen(OrbitCamera.UsualFieldOfView), wide = Seen(110), narrow = Seen(20);
            Assert.True(narrow < usual && usual < wide, $"{narrow}, {usual}, {wide}");
            Assert.Equal(usual, Seen(OrbitCamera.UsualFieldOfView));
            target.Destroy();
        }
    }

    [Fact]
    public void An_asset_is_drawn_in_the_passes_it_has_surfaces_for_and_leaves_with_its_draws()
    {
        GpuDevice gpu = TestGpu.Device();
        if (!gpu.Device.GroupsByDraw)
            Assert.Skip("This GPU draws the world one draw at a time.");
        lock (gpu.Gate)
        {
            ViewportRenderer.DirectWorldDraws = false;
            var renderer = new ViewportRenderer(gpu);
            HikariHopper.Gpu.Texture target = gpu.Device.CreateTexture(new HikariHopper.Gpu.TextureDescriptor
            {
                Usage = HikariHopper.Gpu.TextureUsage.RenderAttachment,
                Dimension = HikariHopper.Gpu.TextureDimension.D2,
                Size = new HikariHopper.Gpu.Extent3D(64, 32, 1),
                Format = renderer.PresentFormat,
                MipLevelCount = 1,
                SampleCount = 1,
            });
            HikariHopper.Gpu.TextureView view = target.CreateView();
            renderer.Resize(64, 32);
            renderer.WorldShown = true;
            renderer.Shadows = true;
            renderer.Camera.Frame(new Vector3(0, -5, 1), 20);
            renderer.Camera.Free = true;
            renderer.Camera.Place(new Vector3(0, -5, 1), -MathF.PI / 2, 0);
            gpu.Device.PushErrorScope(HikariHopper.Gpu.ErrorFilter.Validation);
            FiveFury.Drawables.Drawable drawable = FiveFury.Ydr.Ydr.Read(TestDrawables.Triangle()).Drawable;
            var key = new HikariHopper.Rendering.World.WorldAssetKey(1, 2);
            Assert.True(renderer.AddWorldAsset(GtaWorldAssets.From(key, GtaScene.Build(drawable, []), [drawable]),
                new HashSet<HikariHopper.Rendering.World.WorldAssetKey>(), long.MaxValue));
            while (renderer.HasPendingWorldUpload)
                renderer.ProcessWorldUploads();
            var node = new HikariHopper.Rendering.World.WorldLodNode(new HikariHopper.Rendering.World.WorldEntityId(1, 0), null, key, Matrix4x4.Identity, new Vector3(.5f, .5f, 0), 1, 100, 0, 0);
            renderer.SetWorldSelection(new HikariHopper.Rendering.World.WorldSelection([node], [key]));
            renderer.RenderTo(view);
            renderer.RenderTo(view);
            // Its solid surface; none of its decals, as it has none.
            Assert.Equal(1, renderer.WorldDraws.View);
            // The materials and buffers its draws used are let go of while the GPU may still be drawing them.
            renderer.ClearWorld();
            renderer.RenderTo(view);
            Assert.Equal((0, 0), renderer.WorldDraws);
            var (type, message) = gpu.Device.PopErrorScopeSync(5_000_000_000);
            Assert.True(type == HikariHopper.Gpu.ErrorType.NoError, message);
            renderer.Dispose();
            target.Destroy();
        }
    }

    [Fact]
    public void A_change_of_texture_filtering_reaches_the_assets_already_up()
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            var renderer = new ViewportRenderer(gpu);
            HikariHopper.Gpu.Texture target = gpu.Device.CreateTexture(new HikariHopper.Gpu.TextureDescriptor
            {
                Usage = HikariHopper.Gpu.TextureUsage.RenderAttachment,
                Dimension = HikariHopper.Gpu.TextureDimension.D2,
                Size = new HikariHopper.Gpu.Extent3D(64, 32, 1),
                Format = renderer.PresentFormat,
                MipLevelCount = 1,
                SampleCount = 1,
            });
            HikariHopper.Gpu.TextureView view = target.CreateView();
            renderer.Resize(64, 32);
            renderer.WorldShown = true;
            renderer.Anisotropy = 16;
            renderer.Camera.Frame(new Vector3(0, -5, 1), 20);
            renderer.Camera.Free = true;
            renderer.Camera.Place(new Vector3(0, -5, 1), -MathF.PI / 2, 0);
            gpu.Device.PushErrorScope(HikariHopper.Gpu.ErrorFilter.Validation);
            var key = new HikariHopper.Rendering.World.WorldAssetKey(1, 2);
            Assert.True(renderer.AddWorldAsset(Square(key, 1, 0, "default"), new HashSet<HikariHopper.Rendering.World.WorldAssetKey>(), long.MaxValue));
            while (renderer.HasPendingWorldUpload)
                renderer.ProcessWorldUploads();
            var node = new HikariHopper.Rendering.World.WorldLodNode(new HikariHopper.Rendering.World.WorldEntityId(1, 0), null, key, Matrix4x4.Identity, Vector3.Zero, 1, 100, 0, 0);
            renderer.SetWorldSelection(new HikariHopper.Rendering.World.WorldSelection([node], [key]));
            renderer.RenderTo(view);
            HikariHopper.Gpu.BindGroup[] before = [.. renderer.WorldMaterialGroups(key).Select(made => made.Group)];
            Assert.NotEmpty(before);
            Assert.All(renderer.WorldMaterialGroups(key), made => Assert.True(made.Current));
            // Its textures' pixels are long gone: its groups are made again from what they bound, with the new sampler.
            renderer.Anisotropy = 1;
            Assert.All(renderer.WorldMaterialGroups(key), made => Assert.True(made.Current));
            Assert.DoesNotContain(renderer.WorldMaterialGroups(key), made => before.Contains(made.Group));
            renderer.RenderTo(view);
            var (type, message) = gpu.Device.PopErrorScopeSync(5_000_000_000);
            Assert.True(type == HikariHopper.Gpu.ErrorType.NoError, message);
            renderer.Dispose();
            target.Destroy();
        }
    }

    [Fact]
    public void What_is_under_the_ground_is_left_out_once_a_frame_has_shown_the_ground_and_drawn_again_as_it_comes_into_sight()
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            var renderer = new ViewportRenderer(gpu);
            HikariHopper.Gpu.Texture target = gpu.Device.CreateTexture(new HikariHopper.Gpu.TextureDescriptor
            {
                Usage = HikariHopper.Gpu.TextureUsage.RenderAttachment,
                Dimension = HikariHopper.Gpu.TextureDimension.D2,
                Size = new HikariHopper.Gpu.Extent3D(320, 160, 1),
                Format = renderer.PresentFormat,
                MipLevelCount = 1,
                SampleCount = 1,
            });
            HikariHopper.Gpu.TextureView view = target.CreateView();
            gpu.Device.PushErrorScope(HikariHopper.Gpu.ErrorFilter.Validation);
            renderer.Resize(320, 160);
            renderer.WorldShown = true;
            renderer.SetTime(14);
            // Looking straight down from 10 m at a 40 m square of ground, a 4 m square five metres under it.
            renderer.Camera.Frame(new Vector3(0, 0, 10), 20);
            renderer.Camera.Free = true;
            renderer.Camera.Place(new Vector3(0, 0, 10), 0, MathF.PI / 2);
            HikariHopper.Rendering.World.WorldLodNode Place(uint hash, float size, float height)
            {
                var key = new HikariHopper.Rendering.World.WorldAssetKey(hash, 2);
                Assert.True(renderer.AddWorldAsset(Square(key, size, height, "default"), new HashSet<HikariHopper.Rendering.World.WorldAssetKey>(), long.MaxValue));
                while (renderer.HasPendingWorldUpload)
                    renderer.ProcessWorldUploads();
                return new HikariHopper.Rendering.World.WorldLodNode(new HikariHopper.Rendering.World.WorldEntityId(1, (int)hash), null, key, Matrix4x4.Identity,
                    new Vector3(0, 0, height), size * 1.42f, 100, 0, 0);
            }
            HikariHopper.Rendering.World.WorldLodNode ground = Place(1, 20, 0), under = Place(2, 2, -5);
            renderer.SetWorldSelection(new HikariHopper.Rendering.World.WorldSelection([ground, under], [ground.Asset, under.Asset]));
            void Frames(int count)
            {
                for (int i = 0; i < count; i++)
                {
                    renderer.RenderTo(view);
                    gpu.Device.WaitIdle();
                }
            }
            // A picture's or a test's view draws all there is.
            Frames(4);
            Assert.Equal(2, renderer.WorldDrawnCount);
            renderer.OcclusionCulling = true;
            renderer.Camera.Place(new Vector3(.1f, 0, 10), 0, MathF.PI / 2);
            Frames(1);
            Assert.Equal(2, renderer.WorldDrawnCount);
            // The view at rest, once its own depth is back.
            Frames(4);
            Assert.Equal(1, renderer.WorldDrawnCount);
            // From under the ground, looking up: at once.
            renderer.Camera.Place(new Vector3(0, 0, -12), 0, -MathF.PI / 2);
            Frames(1);
            Assert.Equal(2, renderer.WorldDrawnCount);
            var (type, message) = gpu.Device.PopErrorScopeSync(5_000_000_000);
            Assert.True(type == HikariHopper.Gpu.ErrorType.NoError, message);
            renderer.Dispose();
            target.Destroy();
        }
    }

    // A flat square of a GTA V model, facing up, at a height, drawn by a shader in a render bucket (1, alpha, is blended).
    private static Rendering.World.WorldAsset Square(HikariHopper.Rendering.World.WorldAssetKey key, float size, float height, string shader, byte? bucket = null,
        float vertexAlpha = 1)
    {
        Vector3[] positions = [new(-size, -size, height), new(size, -size, height), new(size, size, height), new(-size, size, height)];
        var mesh = new FiveFury.Drawables.DrawableMeshInput(positions, [0, 1, 2, 0, 2, 3], "surface");
        mesh.SetChannel(CommonFury.Vertices.VertexSemantic.Normal, [.. Enumerable.Repeat(Vector4.UnitZ, 4)]);
        mesh.SetChannel(CommonFury.Vertices.VertexSemantic.Color0, [.. Enumerable.Repeat(new Vector4(1, 1, 1, vertexAlpha), 4)]);
        mesh.SetChannel(CommonFury.Vertices.VertexSemantic.TexCoord0, [.. Enumerable.Repeat(Vector4.Zero, 4)]);
        var builder = new FiveFury.Drawables.DrawableBuilder { Name = "square" };
        builder.Materials.Add(new FiveFury.Drawables.DrawableMaterialInput { Name = "surface", Shader = shader, RenderBucket = bucket });
        var model = new FiveFury.Drawables.DrawableModelInput();
        model.Meshes.Add(mesh);
        builder.Models.Add(model);
        FiveFury.Drawables.Drawable drawable = FiveFury.Ydr.Ydr.Read(
            new FiveFury.Ydr.Ydr(builder.Build(FiveFury.GameTarget.Legacy), FiveFury.GameTarget.Legacy).Write()).Drawable;
        DrawableScene scene = GtaScene.Build(drawable, []);
        return GtaWorldAssets.From(key, scene, [drawable]);
    }

    [Theory]
    // A decal a centimetre over the ground, and a pane of glass (blended, as the map's glass is) two metres over it; and
    // a decal its vertex alpha leaves undrawn, which isn't picked: the ground under it is; nor is a night-only square by
    // day, drawn as nothing.
    [InlineData("decal", .01f, null, 1f, true)]
    [InlineData("default", 2f, (byte)1, 1f, true)]
    [InlineData("decal", .01f, null, 0f, false)]
    [InlineData("emissivenight_geomnightonly", 2f, null, 1f, false)]
    public void A_decal_or_a_pane_of_glass_is_picked_over_what_s_behind_it_where_it_shows(string shader, float height, byte? bucket,
        float vertexAlpha, bool shows)
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            var renderer = new ViewportRenderer(gpu);
            HikariHopper.Gpu.Texture target = gpu.Device.CreateTexture(new HikariHopper.Gpu.TextureDescriptor
            {
                Usage = HikariHopper.Gpu.TextureUsage.RenderAttachment,
                Dimension = HikariHopper.Gpu.TextureDimension.D2,
                Size = new HikariHopper.Gpu.Extent3D(64, 32, 1),
                Format = renderer.PresentFormat,
                MipLevelCount = 1,
                SampleCount = 1,
            });
            gpu.Device.PushErrorScope(HikariHopper.Gpu.ErrorFilter.Validation);
            renderer.Resize(64, 32);
            renderer.WorldShown = true;
            renderer.SetTime(14);
            // Looking straight down from 10 m at a 40 m square of ground, a 4 m square over it.
            var eye = new Vector3(0, 0, 10);
            renderer.Camera.Frame(eye, 20);
            renderer.Camera.Free = true;
            renderer.Camera.Place(eye, -MathF.PI / 2, 1.5f);
            HikariHopper.Rendering.World.WorldAssetKey ground = new(1, 2), square = new(2, 2);
            // One at a time: each goes up before the next.
            foreach (var (key, size, at, drawn, inBucket) in new[] { (ground, 20f, 0f, "default", (byte?)null), (square, 2f, height, shader, bucket) })
            {
                Assert.True(renderer.AddWorldAsset(Square(key, size, at, drawn, inBucket, key == square ? vertexAlpha : 1),
                    new HashSet<HikariHopper.Rendering.World.WorldAssetKey>(), long.MaxValue));
                while (renderer.HasPendingWorldUpload)
                    renderer.ProcessWorldUploads();
            }
            HikariHopper.Rendering.World.WorldLodNode Node(HikariHopper.Rendering.World.WorldAssetKey key, int index) =>
                new(new HikariHopper.Rendering.World.WorldEntityId(1, index), null, key, Matrix4x4.Identity, Vector3.Zero, 30, 1000, 0, 0);
            renderer.SetWorldSelection(new HikariHopper.Rendering.World.WorldSelection([Node(ground, 0), Node(square, 1)], [ground, square]));
            renderer.RenderTo(target.CreateView());
            // The middle is the square's; the edge, past it, the ground's.
            Assert.Equal(shows ? square : ground, renderer.PickWorldAt(32, 16)?.Asset);
            Assert.Equal(ground, renderer.PickWorldAt(2, 2)?.Asset);
            var (type, message) = gpu.Device.PopErrorScopeSync(5_000_000_000);
            Assert.True(type == HikariHopper.Gpu.ErrorType.NoError, message);
            renderer.Dispose();
            target.Destroy();
        }
    }

    [Fact]
    public void Draws_in_a_list_are_each_with_their_own_material_as_they_are_one_by_one()
    {
        GpuDevice gpu = TestGpu.Device();
        if (!gpu.Device.GroupsByDraw)
            Assert.Skip("This GPU draws the world one draw at a time.");
        const uint Width = 128, Height = 64;
        lock (gpu.Gate)
        {
            byte[] listed = Picture(direct: false), direct = Picture(direct: true);
            Assert.Equal(direct, listed);
            // Both triangles are there, each in its texture's colour.
            PresentedColours colours = Colours(listed);
            Assert.True(colours.Red > 50 && colours.Blue > 50, $"{colours}");
        }

        byte[] Picture(bool direct)
        {
            ViewportRenderer.DirectWorldDraws = direct;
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
            gpu.Device.PushErrorScope(HikariHopper.Gpu.ErrorFilter.Validation);
            renderer.Resize((int)Width, (int)Height);
            renderer.WorldShown = true;
            renderer.SetTime(14);
            renderer.Camera.Frame(new Vector3(0, 0, 3), 20);
            renderer.Camera.Free = true;
            renderer.Camera.Place(new Vector3(0, 0, 3), 0, MathF.PI / 2);
            var nodes = new List<HikariHopper.Rendering.World.WorldLodNode>();
            foreach (var (hash, colour, at) in new[] { (1u, (ushort)0xF800, new Vector3(-1.2f, -.5f, 0)), (2u, (ushort)0x001F, new Vector3(.2f, -.5f, 0)) })
            {
                var dictionary = new FiveFury.Textures.TextureDictionary();
                byte low = (byte)colour, high = (byte)(colour >> 8);
                dictionary.Textures.Add(new FiveFury.Textures.Texture("road_d", 4, 4, CommonFury.Textures.TextureFormat.BC1Unorm, 1, new byte[] { low, high, low, high, 0, 0, 0, 0 }));
                FiveFury.Drawables.Drawable drawable = FiveFury.Ydr.Ydr.Read(TestDrawables.Triangle(diffuseName: "road_d")).Drawable;
                var key = new HikariHopper.Rendering.World.WorldAssetKey(hash, 2);
                Assert.True(renderer.AddWorldAsset(GtaWorldAssets.From(key, GtaScene.Build(drawable, [dictionary]), [drawable]),
                    new HashSet<HikariHopper.Rendering.World.WorldAssetKey>(), long.MaxValue));
                while (renderer.HasPendingWorldUpload)
                    renderer.ProcessWorldUploads();
                nodes.Add(new HikariHopper.Rendering.World.WorldLodNode(new HikariHopper.Rendering.World.WorldEntityId(1, (int)hash), null, key,
                    Matrix4x4.CreateTranslation(at), at, 3, 100, 0, 0));
            }
            renderer.SetWorldSelection(new HikariHopper.Rendering.World.WorldSelection([.. nodes], [.. nodes.Select(node => node.Asset)]));
            renderer.RenderTo(target.CreateView());
            Assert.Equal(2, renderer.WorldDraws.View);
            const uint Row = Width * 4;
            HikariHopper.Gpu.Buffer readback = gpu.Device.CreateBuffer(new HikariHopper.Gpu.BufferDescriptor
            {
                Size = Row * Height,
                Usage = HikariHopper.Gpu.BufferUsage.CopyDst | HikariHopper.Gpu.BufferUsage.MapRead,
            });
            HikariHopper.Gpu.CommandEncoder encoder = gpu.Device.CreateCommandEncoder();
            encoder.CopyTextureToBuffer(new HikariHopper.Gpu.TexelCopyTextureInfo { Texture = target }, new HikariHopper.Gpu.TexelCopyBufferInfo
            {
                Buffer = readback,
                Layout = new HikariHopper.Gpu.TexelCopyBufferLayout { BytesPerRow = Row, RowsPerImage = Height },
            }, new HikariHopper.Gpu.Extent3D(Width, Height, 1));
            gpu.Queue.Submit(encoder.Finish());
            readback.MapSync(HikariHopper.Gpu.MapMode.Read);
            byte[] pixels = readback.GetConstMappedRange<byte[], byte>(0, (nuint)(Row * Height), bytes => bytes.ToArray());
            readback.Unmap();
            readback.Destroy();
            var (type, message) = gpu.Device.PopErrorScopeSync(5_000_000_000);
            Assert.True(type == HikariHopper.Gpu.ErrorType.NoError, message);
            renderer.Dispose();
            target.Destroy();
            ViewportRenderer.DirectWorldDraws = false;
            return pixels;
        }

        PresentedColours Colours(byte[] pixels)
        {
            int red = 0, blue = 0;
            for (int i = 0; i < pixels.Length; i += 4)
            {
                // Its first and third channels, whichever is red.
                red += pixels[i] > pixels[i + 2] + 60 ? 1 : 0;
                blue += pixels[i + 2] > pixels[i] + 60 ? 1 : 0;
            }
            return new PresentedColours(red, blue);
        }
    }

    private readonly record struct PresentedColours(int Red, int Blue);

    [Fact]
    public void What_a_list_of_draws_uses_outlives_the_lists_recorded_before_it_was_let_go_of()
    {
        GpuDevice gpu = TestGpu.Device();
        if (!gpu.Device.GroupsByDraw)
            Assert.Skip("This GPU draws the world one draw at a time.");
        lock (gpu.Gate)
        {
            HikariHopper.Gpu.Device device = gpu.Device;
            var renderer = new ViewportRenderer(gpu);
            MaterialFamily family = renderer.Families.First();
            family.CreateWorld();
            HikariHopper.Gpu.Buffer storage = device.CreateBuffer(new HikariHopper.Gpu.BufferDescriptor { Size = 256, Usage = HikariHopper.Gpu.BufferUsage.Storage | HikariHopper.Gpu.BufferUsage.Indirect });
            HikariHopper.Gpu.BindGroupLayout layout = device.CreateBindGroupLayout(new HikariHopper.Gpu.BindGroupLayoutDescriptor
            {
                Entries = [new HikariHopper.Gpu.BindGroupLayoutEntry
                {
                    Binding = 0,
                    Visibility = HikariHopper.Gpu.ShaderStage.Vertex,
                    Buffer = new HikariHopper.Gpu.BufferBindingLayout { Type = HikariHopper.Gpu.BufferBindingType.ReadOnlyStorage },
                }],
            });
            HikariHopper.Gpu.BindGroup Group() => device.CreateBindGroup(new HikariHopper.Gpu.BindGroupDescriptor
            {
                Layout = layout,
                Entries = [new HikariHopper.Gpu.BindGroupEntry { Binding = 0, Buffer = storage }],
            });
            HikariHopper.Gpu.BindGroup placements = Group(), material = Group();
            var range = new HikariHopper.Gpu.BufferRange(storage, 0, 256);
            _ = new HikariHopper.Gpu.DrawCommand(material, placements, range, 4, range, 4, range);
            HikariHopper.Gpu.CommandEncoder encoder = device.CreateCommandEncoder();
            HikariHopper.Gpu.RenderPassEncoder pass = encoder.BeginRenderPass(new HikariHopper.Gpu.RenderPassDescriptor { ColorAttachments = [] });
            pass.SetPipeline(family.Solid!);
            pass.DrawList(storage, 0, 1);
            pass.End();
            // What the tests before left goes first, or it would while these are counted.
            GC.Collect();
            GC.WaitForPendingFinalizers();
            device.Poll(wait: true);
            device.WaitForFrees();
            int taken = device.Heaps.RangesTaken;
            // The list may draw with it, though it was never told so.
            material.Dispose();
            device.Poll(wait: true);
            device.WaitForFrees();
            Assert.Equal(taken, device.Heaps.RangesTaken);
            // The list gone, unsubmitted, nothing can.
            encoder.Finish().Dispose();
            device.Poll(wait: true);
            device.WaitForFrees();
            Assert.Equal(taken - 1, device.Heaps.RangesTaken);
            placements.Dispose();
            storage.Destroy();
            renderer.Dispose();
        }
    }

    private const long WorldShadowCount = Rendering.World.WorldShadowCascades.Count;
}
