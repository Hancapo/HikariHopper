using System.Numerics;
using CommonFury.Hashing;
using FiveFury;
using FiveFury.Animations;
using FiveFury.Drawables;
using FiveFury.Ycd;
using HikariHopper.Games.Gta5.World;
using HikariHopper.Gpu;
using HikariHopper.Rendering;
using HikariHopper.Rendering.Animation;
using HikariHopper.Rendering.World;
using static HikariHopper.Tests.ModelAnimationTests;
using GpuBuffer = HikariHopper.Gpu.Buffer;

namespace HikariHopper.Tests;

/// <summary>The world's objects as their games animate them by themselves.</summary>
public sealed class WorldAnimationTests
{
    [Fact]
    public void The_worlds_vertices_move_as_the_viewers_and_say_how_far()
    {
        DrawableScene scene = GtaScene.Build(Signs(), []);
        SceneAnimation animation = Clip(Scroll(arm: true)).For(scene)!;
        WorldVertex[] rest = [.. scene.Vertices.Select(vertex => new WorldVertex(vertex, scene.Origin))];
        var motion = new VertexMotion<WorldVertex>(scene, animation, rest, Vector3.Zero);
        // Its arm goes two metres along, from a metre at most past the middle.
        var (spread, within) = motion.Reach(scene.Origin);
        Assert.InRange(spread, 1, 2);
        // Only the arm's box: the post under it stays still.
        Assert.InRange(within.Size.X, 2, 3.5f);
        Assert.True(motion.Pose(1, .11, alone: true));
        Assert.Equal([(4, 4), (0, 4)], motion.Changed());
        for (int i = 0; i < rest.Length; i++)
        {
            Assert.True(Vector3.Distance(rest[i].Position + (i < 4 ? default : Vector3.UnitX), motion.Vertices[i].Position) < 1e-4f);
            Assert.True(Vector2.Distance(rest[i].Uv0 + (i < 4 ? new Vector2(0, .3f) : default), motion.Vertices[i].Uv0) < 1e-4f, $"{motion.Vertices[i].Uv0}");
            Assert.Equal((rest[i].Normal, rest[i].Tangent), (motion.Vertices[i].Normal, motion.Vertices[i].Tangent));
        }
    }

    /// <summary>What a vertex is placed as, four numbers at once, is what each of them comes to by itself.</summary>
    [Fact]
    public void A_vertex_is_placed_to_the_nearest_half_float()
    {
        Matrix4x4 by = Matrix4x4.CreateScale(1.5f, 1, .5f) * Matrix4x4.CreateFromYawPitchRoll(.4f, -1.2f, 2) * Matrix4x4.CreateTranslation(3, -40, 7);
        foreach (Vector3 normal in new[] { Vector3.UnitZ, -Vector3.UnitX, new Vector3(.6f, -.8f, 0), new Vector3(1e-5f, -3e-6f, 1), new Vector3(120, -.25f, 9) })
        {
            var tangent = new Vector4(normal.Z, normal.X, -normal.Y, -1);
            var rest = new WorldVertex(new SurfaceVertex(new Vector3(1, 2, 3), normal, tangent, new Vector2(.1f, .2f), new Vector2(.3f, .4f), 5, 6, new Vector2(.7f, .8f)), default);
            WorldVertex placed = rest.Placed(rest, by), slowly = rest.Moved(Vector3.Transform(rest.Position, by), Vector3.TransformNormal(rest.Normal, by), Vector3.TransformNormal(rest.Tangent.AsVector3(), by));
            Assert.True(Vector3.Distance(slowly.Position, placed.Position) < 1e-5f);
            Close(new Vector4(slowly.Normal, 0), new Vector4(placed.Normal, 0));
            Close(slowly.Tangent, placed.Tangent);
            Assert.Equal((-1, rest.Uv0), (placed.Tangent.W, placed.Uv0));
        }

        // A step of the half float at most, where the sums end in another order.
        static void Close(Vector4 expected, Vector4 actual)
        {
            for (int i = 0; i < 4; i++)
                Assert.True(MathF.Abs(expected[i] - actual[i]) <= Math.Max(6e-8f, MathF.Abs(expected[i]) / 1000), $"{expected} {actual}");
        }
    }

    /// <summary>Placements of one object move at once from the same vertices, or each at its own pace from its own.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void In_the_world_every_placement_moves_by_itself(bool varies)
    {
        const int size = 128;
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            gpu.Device.PushErrorScope(ErrorFilter.Validation);
            using var renderer = new ViewportRenderer(gpu);
            renderer.Resize(size, size);
            renderer.WorldShown = true;
            renderer.SetTime(13);
            renderer.Camera.Free = true;
            // From above, over both.
            renderer.Camera.Place(new Vector3(1.5f, 2, 9), -MathF.PI / 2, 1.55f);
            Texture target = gpu.Device.CreateTexture(new TextureDescriptor
            {
                Usage = TextureUsage.RenderAttachment,
                Dimension = TextureDimension.D2,
                Size = new Extent3D(size, size, 1),
                Format = renderer.PresentFormat,
                MipLevelCount = 1,
                SampleCount = 1,
            });
            TextureView view = target.CreateView();
            Drawable drawable = Signs();
            var key = new WorldAssetKey(1, 2);
            // Half the pace, for both: what differs is by where each is.
            SceneAnimation animation = Clip() with { Varies = varies ? new ClipVariation(.5f, .5f, 0, 0) : null };
            DrawableScene scene = GtaScene.Build([new SceneModel("post", drawable, Matrix4x4.Identity)], TextureLookup.None, viewer: false, moves: true);
            WorldAsset asset = GtaWorldAssets.From(key, scene, [drawable], animation: animation);
            Assert.NotNull(asset.Animation);
            Assert.InRange(asset.Spread, 1, 2);
            Assert.True(renderer.AddWorldAsset(asset, new HashSet<WorldAssetKey>(), long.MaxValue));
            while (renderer.HasPendingWorldUpload)
                renderer.ProcessWorldUploads();
            WorldLodNode Node(int id, Vector3 at) => new(new WorldEntityId(1, id), null, key, Matrix4x4.CreateTranslation(at), at + new Vector3(.5f, .5f, .5f), 1, 5000, 0, 0);
            WorldLodNode[] nodes = [Node(0, default), Node(1, new Vector3(0, 3, 0))];
            renderer.SetWorldSelection(new WorldSelection(nodes, [key]));
            Draw(0);
            float[] rest = Widths();
            Draw(1);
            Assert.Equal(varies ? (2, 2) : (1, 0), (renderer.WorldAssetsMoving, renderer.WorldMotionCopies));
            // Its arm, a square as wide as the one under it, is a metre along in a second.
            foreach (var (now, before) in Widths().Zip(rest))
                Assert.InRange(now / before, varies ? 1.15f : 1.6f, varies ? 1.5f : 2.3f);
            // Turned away from, nothing's moved, and those with vertices of their own let go of them after a while.
            renderer.Camera.Place(new Vector3(1.5f, -100, .5f), MathF.PI / 2, 0);
            Draw(.1f);
            Assert.Equal(0, renderer.WorldAssetsMoving);
            for (int i = 0; i < 60; i++)
                Draw(.1f);
            Assert.Equal(0, renderer.WorldMotionCopies);
            renderer.ClearWorld();
            Draw(.1f);
            target.Destroy();
            var (type, message) = gpu.Device.PopErrorScopeSync(10_000_000_000);
            Assert.True(type == ErrorType.NoError, message);

            void Draw(float seconds)
            {
                renderer.FrameSeconds = seconds;
                renderer.RenderTo(view);
            }

            // How many pixels wide each placement is, along a few lines.
            float[] Widths()
            {
                var picks = Enumerable.Range(0, size / 8 * size).Select(i => (X: i % size, Y: i / size * 8)).Select(at => (at.X, renderer.PickWorldAt(at.X, at.Y)?.Node)).ToArray();
                return [.. nodes.Select(node => picks.Where(pick => pick.Node == node).Select(pick => pick.X)).Select(at => (float)(at.Max() - at.Min()))];
            }
        }
    }

    /// <summary>What moves is cast over a copy of what doesn't, in the very frame it moves: the same shadow as all of it cast anew.</summary>
    [Fact]
    public void The_shadow_of_what_moves_is_cast_over_what_stays_still_as_it_moves()
    {
        const int size = 256, resolution = 1024;
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            gpu.Device.PushErrorScope(ErrorFilter.Validation);
            using ViewportRenderer first = World(), second = World(), over = World();
            Texture target = gpu.Device.CreateTexture(new TextureDescriptor
            {
                Usage = TextureUsage.RenderAttachment,
                Dimension = TextureDimension.D2,
                Size = new Extent3D(size, size, 1),
                Format = first.PresentFormat,
                MipLevelCount = 1,
                SampleCount = 1,
            });
            TextureView view = target.CreateView();
            // As a renderer's first frame has it, half a second and seven tenths into the clip.
            float[] early = Cast(first, .5f), late = Cast(second, .7f);
            Assert.NotEqual(early, late);
            Cast(over, .1f);
            for (int i = 0; i < 8; i++)
                Cast(over, .05f);
            Assert.Equal([true, true, true, true], Copied(over));
            // Each frame that moves it casts it again where it's seen, however soon after the last, and the cascades as they were.
            long whole = over.CascadesCast, moved = over.CascadesMoved;
            Cast(over, .005f);
            Cast(over, .005f);
            Assert.Equal(whole, over.CascadesCast);
            Assert.InRange(over.CascadesMoved - moved, 2, 8);
            Assert.Equal(late, Cast(over, .19f));
            // The camera going on, too: a cascade waiting its turn has what moves cast into it all the same.
            whole = over.CascadesCast;
            moved = over.CascadesMoved;
            for (int i = 1; i <= 8; i++)
            {
                over.Camera.Place(new Vector3(1.5f + i * .001f, 2, 9), -MathF.PI / 2, 1.55f);
                Cast(over, .005f);
            }
            Assert.InRange(over.CascadesCast - whole + over.CascadesMoved - moved, 8, 32);
            Assert.InRange(over.CascadesMoved - moved, 1, 32);
            target.Destroy();
            var (type, message) = gpu.Device.PopErrorScopeSync(10_000_000_000);
            Assert.True(type == ErrorType.NoError, message);

            // One post that moves, and one that doesn't.
            ViewportRenderer World()
            {
                var renderer = new ViewportRenderer(gpu) { ShadowResolution = resolution };
                renderer.Resize(size, size);
                renderer.WorldShown = renderer.Shadows = true;
                renderer.SetTime(13);
                renderer.Camera.Free = true;
                renderer.Camera.Place(new Vector3(1.5f, 2, 9), -MathF.PI / 2, 1.55f);
                Drawable drawable = Signs();
                WorldAssetKey moves = new(1, 2), still = new(2, 2);
                foreach (var key in new[] { moves, still })
                {
                    Assert.True(renderer.AddWorldAsset(GtaWorldAssets.From(key, GtaScene.Build([new SceneModel("post", drawable, Matrix4x4.Identity)], TextureLookup.None, viewer: false, moves: key == moves),
                        [drawable], animation: key == moves ? Clip() : null), new HashSet<WorldAssetKey>(), long.MaxValue));
                    while (renderer.HasPendingWorldUpload)
                        renderer.ProcessWorldUploads();
                }
                WorldLodNode Node(int id, WorldAssetKey key, Vector3 at) => new(new WorldEntityId(1, id), null, key, Matrix4x4.CreateTranslation(at), at + new Vector3(.5f, .5f, .5f), 1, 5000, 0, 0);
                renderer.SetWorldSelection(new WorldSelection([Node(0, moves, default), Node(1, still, new Vector3(0, 3, 0))], [moves, still]));
                return renderer;
            }

            // The nearest cascade's depths, that long after the last.
            float[] Cast(ViewportRenderer renderer, float seconds)
            {
                renderer.FrameSeconds = seconds;
                renderer.RenderTo(view);
                GpuBuffer read = gpu.Device.CreateBuffer(new BufferDescriptor { Size = resolution * resolution * 4, Usage = BufferUsage.CopyDst | BufferUsage.MapRead });
                CommandEncoder encoder = gpu.Device.CreateCommandEncoder();
                encoder.CopyTextureToBuffer(new TexelCopyTextureInfo { Texture = Field<Texture>(renderer, "shadowMap"), Aspect = TextureAspect.DepthOnly },
                    new TexelCopyBufferInfo { Buffer = read, Layout = new TexelCopyBufferLayout { BytesPerRow = resolution * 4, RowsPerImage = resolution } }, new Extent3D(resolution, resolution, 1));
                gpu.Queue.Submit(encoder.Finish());
                read.MapSync(MapMode.Read);
                float[] depths = read.GetConstMappedRange<float[], float>(0, resolution * resolution, span => span.ToArray());
                read.Unmap();
                read.Destroy();
                return depths;
            }

            static bool[] Copied(ViewportRenderer renderer) => [.. Field<bool[]>(renderer, "shadowStillValid")];

            static T Field<T>(ViewportRenderer renderer, string name) => (T)typeof(ViewportRenderer).GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(renderer)!;
        }
    }

    [Fact]
    public void A_placement_moves_as_what_stands_in_for_it_from_afar()
    {
        WorldLodNode Node(uint map, int id, WorldEntityId? parent, int children) => new(new WorldEntityId(map, id), parent, new WorldAssetKey((uint)id + 1, 2), Matrix4x4.Identity, new Vector3(id), 1, 100, 0, children);
        WorldLodNode far = Node(1, 0, null, 1), middle = Node(2, 5, far.Id, 1), near = Node(3, 7, middle.Id, 0), alone = Node(3, 9, null, 0);
        var graph = new WorldLodGraph([near, alone, far, middle]);
        Assert.Same(far, graph.RootOf(near));
        Assert.Same(alone, graph.RootOf(alone));
        // Placed in the session, it's in no map of the graph's.
        WorldLodNode own = Node(9, 1, null, 0);
        Assert.Same(own, graph.RootOf(own));
        Assert.Equal((.75f, 5f), new ClipVariation(.5f, 1, 0, 1).At(.5f, 10));
    }

    [Fact]
    public void Only_what_its_archetype_starts_moves_in_the_world()
    {
        static GtaMovingObject? Of(FiveFury.Ytyp.ArchetypeFlags flags, string clips = "lib") =>
            GtaMovingObject.Of(new FiveFury.Ytyp.BaseArchetypeDef { Name = new Hash32("post"), ClipDictionary = new Hash32(clips), Flags = flags });
        // Scripts play the clips of those that only have one.
        Assert.Null(Of(FiveFury.Ytyp.ArchetypeFlags.HasAnim));
        Assert.Equal((true, false), Of(FiveFury.Ytyp.ArchetypeFlags.HasAnim | FiveFury.Ytyp.ArchetypeFlags.AutostartAnim) is { } bones ? (bones.Bones, bones.Textures) : default);
        Assert.Equal((false, true), Of(FiveFury.Ytyp.ArchetypeFlags.HasUvAnim) is { } textures ? (textures.Bones, textures.Textures) : default);
        Assert.Null(GtaMovingObject.Of(new FiveFury.Ytyp.BaseArchetypeDef { Name = new Hash32("post"), Flags = FiveFury.Ytyp.ArchetypeFlags.HasUvAnim }));
    }

    [Fact]
    public void A_clips_properties_say_how_its_placements_differ()
    {
        Assert.Null(Clip().Varies);
        Ycd dictionary = Ycd.Read(Slide(), GameTarget.Legacy);
        var rate = new AnimationProperty(new Hash32("RandomiseRate"));
        rate.Attributes.Add(new FloatAnimationAttribute(new Hash32("MinRate"), .6f));
        rate.Attributes.Add(new FloatAnimationAttribute(new Hash32("MaxRate"), 1.2f));
        AnimationClip clip = dictionary.Clips[0].Clip!;
        (clip.PropertySet ??= new AnimationPropertySet()).Properties.Add(rate);
        Assert.Equal(new ClipVariation(.6f, 1.2f, 0, 0), Clip(dictionary.Write()).Varies);
    }
}
