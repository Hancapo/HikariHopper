using System.Numerics;
using CommonFury.Vertices;
using FiveFury;
using FiveFury.Drawables;
using FiveFury.Yft;
using HikariHopper.Gpu;
using HikariHopper.Rendering;
using HikariHopper.Rendering.Cloth;
using HikariHopper.Rendering.World;

namespace HikariHopper.Tests;

/// <summary>Cloths as they're read, moved and drawn: flags, awnings and the like.</summary>
public sealed class ClothTests
{
    private const int Side = 9;
    private const float Gap = .15f;

    // A flag in the XZ plane, pinned down its left edge, streaming along X.
    private static ClothSheet Flag(ClothTraits traits = default, bool still = false)
    {
        var rest = new Vector3[Side * Side];
        int At(int across, int down) => across * Side + down;
        for (int across = 0; across < Side; across++)
            for (int down = 0; down < Side; down++)
                rest[At(across, down)] = new Vector3(across * Gap, 0, -down * Gap);
        var edges = new List<ClothEdge>();
        var triangles = new List<int>();
        for (int across = 0; across < Side; across++)
            for (int down = 0; down < Side; down++)
            {
                if (across + 1 < Side)
                    edges.Add(new ClothEdge(At(across, down), At(across + 1, down), Gap));
                if (down + 1 < Side)
                    edges.Add(new ClothEdge(At(across, down), At(across, down + 1), Gap));
                if (across + 1 < Side && down + 1 < Side)
                {
                    edges.Add(new ClothEdge(At(across, down), At(across + 1, down + 1), Gap * MathF.Sqrt(2)));
                    triangles.AddRange([At(across, down), At(across + 1, down), At(across + 1, down + 1), At(across, down), At(across + 1, down + 1), At(across, down + 1)]);
                }
            }
        return new ClothSheet(rest, Side, edges, [.. triangles], traits == default ? new ClothTraits(1, Still: still) : traits);
    }

    private static void Blow(ClothMotion motion, double seconds, Vector2 wind, Matrix4x4 at, int rate = 60)
    {
        for (int i = 1; i <= seconds * rate; i++)
            motion.Advance(1.0 / rate, i / (double)rate, at, new ClothWind(wind));
    }

    private static Vector3 Middle(ClothMotion motion)
    {
        Vector3 sum = default;
        foreach (Vector3 particle in motion.Particles)
            sum += particle;
        return sum / motion.Particles.Length;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(7.5f)]
    [InlineData(40)]
    public void It_keeps_to_its_pins_and_hardly_stretches_however_hard_it_blows(float speed)
    {
        ClothSheet flag = Flag();
        var motion = new ClothMotion(flag);
        for (int second = 0; second < 20; second++)
        {
            for (int i = 1; i <= 60; i++)
                motion.Advance(1 / 60.0, second + i / 60.0, Matrix4x4.Identity, new ClothWind(new Vector2(speed, 0)));
            for (int i = 0; i < flag.Pins; i++)
                Assert.Equal(flag.Rest[i], motion.Particles[i]);
            Assert.All(motion.Particles.ToArray(), particle => Assert.True(float.IsFinite(particle.LengthSquared())));
            for (int i = flag.Pins; i < flag.Rest.Length; i++)
                Assert.True(Vector3.Distance(motion.Particles[i], flag.Rest[flag.Anchor[i]]) <= flag.Reach[i] * 1.03f);
            double stretched = 0;
            foreach (ClothEdge edge in flag.Edges)
                stretched += Vector3.Distance(motion.Particles[edge.A], motion.Particles[edge.B]) / edge.Length;
            Assert.InRange(stretched / flag.Edges.Length, .7, 1.05);
        }
    }

    [Fact]
    public void Without_wind_it_comes_to_hang_and_is_left_alone_until_it_blows()
    {
        var motion = new ClothMotion(Flag());
        Blow(motion, 60, default, Matrix4x4.Identity);
        Assert.True(motion.Settled);
        // Down from its pole, not out to the side it's modelled on.
        Assert.InRange(Middle(motion).X, 0, .35f * Side * Gap);
        Assert.False(motion.Advance(1 / 60.0, 61, Matrix4x4.Identity, default));
        Assert.True(motion.Advance(1 / 60.0, 62, Matrix4x4.Identity, new ClothWind(new Vector2(8, 0))));
    }

    [Fact]
    public void It_moves_the_same_however_often_its_drawn()
    {
        Vector3[] At(int rate)
        {
            var motion = new ClothMotion(Flag());
            Blow(motion, 2, new Vector2(6, 2), Matrix4x4.Identity, rate);
            return motion.Particles.ToArray();
        }
        Vector3[] sixty = At(60);
        foreach (int rate in (int[])[30, 144, 1000])
            Assert.All(At(rate).Zip(sixty), pair => Assert.True(Vector3.Distance(pair.First, pair.Second) < .08f, $"{rate}: {Vector3.Distance(pair.First, pair.Second)}"));
    }

    [Fact]
    public void Two_flags_turned_apart_stream_the_same_way_in_the_world()
    {
        foreach (float turn in (float[])[0, 1.2f, MathF.PI])
        {
            Matrix4x4 placed = Matrix4x4.CreateRotationZ(turn) * Matrix4x4.CreateTranslation(100, 50, 20);
            var motion = new ClothMotion(Flag());
            Vector3 mean = default;
            for (int i = 1; i <= 480; i++)
            {
                motion.Advance(1 / 60.0, i / 60.0, placed, new ClothWind(new Vector2(0, 9)));
                if (i > 240)
                    mean += Vector3.TransformNormal(Middle(motion), placed) / 240;
            }
            Assert.True(mean.Y > .3f && mean.Y > 3 * MathF.Abs(mean.X), $"{turn}: {mean}");
        }
    }

    [Fact]
    public void What_hangs_where_its_placed_stays_hanging_and_only_sways()
    {
        // The flag turned to hang from its pinned edge, as one down from a ceiling, in its model or by its placement.
        Matrix4x4 hung = Matrix4x4.CreateRotationY(MathF.PI / 2);
        ClothSheet flag = Flag(), banner = new([.. flag.Rest.Select(at => new Vector3(0, at.Z, -at.X))], flag.Pins, flag.Edges, flag.Triangles);
        Assert.True(banner.Hangs(-Vector3.UnitZ));
        Assert.False(flag.Hangs(-Vector3.UnitZ));
        float length = (Side - 1) * Gap;
        foreach (var (sheet, placed) in new[] { (banner, Matrix4x4.Identity), (flag, hung) })
        foreach (Vector2 wind in (Vector2[])[new(3, 0), new(0, 3), new(-4, 2)])
        {
            var motion = new ClothMotion(sheet);
            float moved = 0;
            for (int i = 1; i <= 1200; i++)
            {
                motion.Advance(1 / 60.0, i / 60.0, placed, new ClothWind(wind));
                float lowest = float.MaxValue;
                foreach (Vector3 particle in motion.Particles)
                    lowest = Math.Min(lowest, Vector3.Transform(particle, placed).Z);
                Assert.True(lowest < -.8f * length, $"{wind} at {i}: {lowest} of {length}");
                moved = Math.Max(moved, Vector3.Distance(motion.Particles[^1], sheet.Rest[^1]));
            }
            Assert.True(moved > .02f, $"{wind}: {moved}");
        }
    }

    [Fact]
    public void Its_model_moved_it_follows_from_where_it_was()
    {
        var motion = new ClothMotion(Flag());
        Blow(motion, 30, default, Matrix4x4.Identity);
        float before = Middle(motion).X;
        // Half a metre at once: its pins go, and the rest is behind them.
        motion.Advance(1 / 60.0, 31, Matrix4x4.CreateTranslation(.5f, 0, 0), default);
        Assert.True(Middle(motion).X < before - .1f);
        // Far off, it goes with it.
        var other = new ClothMotion(Flag());
        Blow(other, 30, default, Matrix4x4.Identity);
        other.Advance(1 / 60.0, 31, Matrix4x4.CreateTranslation(500, 0, 0), default);
        Assert.InRange(Middle(other).X, before - .05f, before + .05f);
    }

    [Fact]
    public void One_that_waits_to_be_hit_or_isnt_pinned_keeps_its_shape_and_one_indoors_feels_no_wind()
    {
        var still = new ClothMotion(Flag(still: true));
        Assert.False(still.Advance(1, 1, Matrix4x4.Identity, new ClothWind(new Vector2(9, 0))));
        Assert.False(new ClothSheet([default, Vector3.UnitX], 0, [new ClothEdge(0, 1, 1)], []).Moves);
        ClothMotion indoors = new(Flag(new ClothTraits(1, Sheltered: true))), calm = new(Flag());
        Blow(indoors, 3, new Vector2(20, 0), Matrix4x4.Identity);
        Blow(calm, 3, default, Matrix4x4.Identity);
        Assert.Equal(calm.Particles.ToArray(), indoors.Particles.ToArray());
    }

    [Fact]
    public void A_models_vertices_are_as_authored_at_rest_and_turn_with_the_cloth()
    {
        ClothSheet flag = Flag();
        // A point off the cloth, another level's, and its own particles.
        var own = flag.Rest.Select(at => new SurfaceVertex(at, Vector3.Normalize(new Vector3(.2f, 1, .1f)), new Vector4(1, 0, 0, 1), default, default, 0, 0)).ToArray();
        flag.Follow(0, own, [.. Enumerable.Range(0, own.Length)]);
        var low = new SurfaceVertex[] { own[0] with { Position = new Vector3(.52f, .01f, -.31f) }, own[0] with { Position = new Vector3(1.1f, 0, -1) } };
        Assert.True(flag.FollowNearest(own.Length, low, .05f));
        Assert.False(flag.FollowNearest(own.Length, [own[0] with { Position = new Vector3(0, 3, 0) }], .05f));
        Assert.Equal(2, flag.Surfaces.Count);
        var motion = new ClothMotion(flag);
        foreach (var (surface, vertices) in new[] { (flag.Surfaces[0], own), (flag.Surfaces[1], low) })
            for (int i = 0; i < vertices.Length; i++)
            {
                motion.Pose(surface.Follows[i], out Vector3 at, out Vector3 normal, out Vector3 tangent);
                Assert.True(Vector3.Distance(at, vertices[i].Position) < 1e-4f);
                Assert.True(Vector3.Distance(normal, vertices[i].Normal) < 1e-4f);
                Assert.True(Vector3.Distance(tangent, Vector3.UnitX) < 1e-4f);
            }
        Blow(motion, 4, new Vector2(0, 9), Matrix4x4.Identity);
        foreach (ClothSurface surface in flag.Surfaces)
            foreach (ClothFollow follow in surface.Follows)
            {
                motion.Pose(follow, out _, out Vector3 normal, out Vector3 tangent);
                Assert.InRange(normal.Length(), .99f, 1.01f);
                Assert.InRange(tangent.Length(), .99f, 1.01f);
            }
        // Blown along Y, what faced along Y faces across it.
        motion.Pose(flag.Surfaces[0].Follows[Side * 5 + 4], out _, out Vector3 turned, out _);
        Assert.True(MathF.Abs(turned.Y) < .9f, $"{turned}");
    }

    // A strip of two triangles in the XZ plane, pinned along its top edge.
    private static Drawable Strip() => TestStrip(new DrawableBuilder { Name = "strip" });

    private static readonly Vector3[] Corners = [new(0, 0, 1), new(1, 0, 1), new(0, 0, 0), new(1, 0, 0)];

    private static Drawable TestStrip(DrawableBuilder builder)
    {
        // The vertices in another order than the particles, which are pinned first.
        var mesh = new DrawableMeshInput([Corners[2], Corners[3], Corners[1], Corners[0]], [0, 1, 2, 0, 2, 3], "surface");
        mesh.SetChannel(VertexSemantic.Normal, [.. Enumerable.Repeat(new Vector4(0, -1, 0, 0), 4)]);
        builder.Materials.Add(new DrawableMaterialInput { Name = "surface", Shader = "default" });
        var model = new DrawableModelInput();
        model.Meshes.Add(mesh);
        builder.Models.Add(model);
        return builder.Build(GameTarget.Legacy);
    }

    private static EnvironmentCloth Cloth(Drawable drawable, ClothTuningFlags flags = ClothTuningFlags.None)
    {
        var simulated = new VerletCloth { ResourcePinVertexCount = 2, ResourceVertexCount = 4 };
        simulated.Vertices.AddRange(Corners.Select(corner => new Vector4(corner, 0)));
        uint half = BitConverter.SingleToUInt32Bits(.5f);
        simulated.Constraints.AddRange([new(0, 2, 1, 0, .25f), new(3, 1, 1, BitConverter.SingleToUInt32Bits(1), .25f), new(2, 3, 1, half, .25f), new(0, 3, 2, 0, .25f),
            // What fills the list up to a multiple.
            new(0, 0, 1e8f, 0, 0)]);
        var bridge = new ClothBridge();
        bridge.Levels[0].MeshVertexCount = 4;
        bridge.Levels[0].DisplayMap.AddRange([2, 3, 1, 0]);
        var cloth = new EnvironmentCloth
        {
            Controller = new ClothController { Name = "awning", Bridge = bridge },
            Tuning = new ClothTuning { Flags = flags },
            Drawable = new FragmentDrawable(drawable),
        };
        cloth.Controller.Lods[0] = simulated;
        return cloth;
    }

    [Fact]
    public void A_fragments_cloth_is_read_with_its_pins_and_edges_and_drawn_from_both_sides()
    {
        Drawable drawable = Strip();
        DrawableScene scene = GtaScene.Build([new SceneModel("awning", drawable, Matrix4x4.CreateTranslation(0, 0, 5), Cloth: Cloth(drawable))], TextureLookup.None);
        ClothSheet sheet = Assert.IsType<ClothSheet>(scene.Cloth);
        Assert.True(sheet.Moves);
        Assert.Equal((4, 2, 4), (sheet.Rest.Length, sheet.Pins, sheet.Edges.Length));
        Assert.Equal(new Vector3(0, 0, 6) - scene.Origin, sheet.Rest[0]);
        Assert.Equal((MathF.Sqrt(2), 0f), (sheet.Edges[3].Length, sheet.Edges[3].Share));
        Assert.Equal([2, 3, 1, 0], Assert.Single(sheet.Surfaces).Follows.Select(follow => follow.By));
        Assert.True(Assert.Single(scene.Parts).TwoSided);
        // A plain model has none.
        DrawableScene plain = GtaScene.Build(drawable, []);
        Assert.Null(plain.Cloth);
        Assert.False(Assert.Single(plain.Parts).TwoSided);
        // One that waits to be hit is read, and doesn't move when it's heavy, a net or a fence; a parasol's top flutters.
        ClothSheet Waiting(float weight)
        {
            EnvironmentCloth cloth = Cloth(drawable, ClothTuningFlags.ActivateOnHit);
            cloth.Controller!.Bridge!.Levels[0].VertexWeights.AddRange([weight, weight, weight, weight]);
            return GtaScene.Build([new SceneModel("net", drawable, Matrix4x4.Identity, Cloth: cloth)], TextureLookup.None).Cloth!;
        }
        Assert.False(Waiting(.005f).Moves);
        Assert.True(Waiting(.0004f) is { Moves: true, Traits.Light: true });
    }

    [Fact]
    public void In_the_world_a_cloths_root_bone_doesnt_turn_it_again()
    {
        // Hung in the map by the same turn its root bone has, which only a model on its own needs.
        Drawable drawable = Strip();
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2);
        drawable.Skeleton = new Skeleton();
        drawable.Skeleton.Bones.Add(new Bone { Name = "strip", Index = 0, Rotation = turn });
        ClothSheet Sheet(bool viewer) => GtaScene.Build([new SceneModel("flag", drawable, Matrix4x4.Identity, Cloth: Cloth(drawable))], TextureLookup.None, viewer: viewer).Cloth!;
        Assert.True(Vector3.Distance(new Vector3(0, 0, -1), Sheet(viewer: false).Rest[2] - Sheet(viewer: false).Rest[0]) < 1e-4f);
        Assert.True(Vector3.Distance(Vector3.Transform(new Vector3(0, 0, -1), turn), Sheet(viewer: true).Rest[2] - Sheet(viewer: true).Rest[0]) < 1e-4f);
    }

    [Fact]
    public void A_cloth_with_a_drawable_of_its_own_is_drawn_beside_the_main_one()
    {
        Drawable main = Strip(), canvas = Strip();
        var fragment = new Yft { MainDrawable = new FragmentDrawable(main) };
        fragment.EnvironmentCloths.Add(Cloth(canvas));
        IReadOnlyList<SceneModel> models = FragmentModels.Of(fragment, "lorry");
        Assert.Equal(["lorry", "awning"], models.Select(model => model.Name));
        Assert.Same(canvas, models[1].Drawable);
        DrawableScene scene = GtaScene.Build(models, TextureLookup.None);
        Assert.Equal((4, 1), (scene.TriangleCount, scene.Parts.Count(part => part.TwoSided)));
        // The main drawable's own cloth is drawn once.
        fragment.EnvironmentCloths[0] = Cloth(main);
        Assert.NotNull(Assert.Single(FragmentModels.Of(fragment, "awning")).Cloth);
    }

    /// <summary>Each placement near the camera is drawn as its own cloth hangs, a draw at a time as in lists.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Each_placement_in_view_moves_on_its_own_and_goes_with_its_asset(bool direct)
    {
        const int size = 128;
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            ViewportRenderer.DirectWorldDraws = direct;
            try
            {
                gpu.Device.PushErrorScope(ErrorFilter.Validation);
                using var renderer = new ViewportRenderer(gpu);
                renderer.Resize(size, size);
                renderer.WorldShown = true;
                renderer.SetTime(13);
                renderer.Camera.Free = true;
                renderer.Camera.Place(new Vector3(1.5f, -4, .5f), -MathF.PI / 2, 0);
                Texture target = gpu.Device.CreateTexture(new TextureDescriptor
                {
                    Usage = TextureUsage.RenderAttachment | TextureUsage.CopySrc,
                    Dimension = TextureDimension.D2,
                    Size = new Extent3D(size, size, 1),
                    Format = renderer.PresentFormat,
                    MipLevelCount = 1,
                    SampleCount = 1,
                });
                TextureView view = target.CreateView();
                Drawable drawable = Strip();
                var key = new WorldAssetKey(1, 2);
                DrawableScene scene = GtaScene.Build([new SceneModel("awning", drawable, Matrix4x4.Identity, Cloth: Cloth(drawable))], TextureLookup.None);
                Assert.True(renderer.AddWorldAsset(GtaWorldAssets.From(key, scene, [drawable]), new HashSet<WorldAssetKey>(), long.MaxValue));
                while (renderer.HasPendingWorldUpload)
                    renderer.ProcessWorldUploads();
                WorldLodNode Node(int id, Vector3 at) => new(new WorldEntityId(1, id), null, key, Matrix4x4.CreateTranslation(at), at + new Vector3(.5f, 0, .5f), 1, 5000, 0, 0);
                // Two near, and one too far to see moving.
                WorldLodNode[] nodes = [Node(0, default), Node(1, new Vector3(2, 0, 0)), Node(2, new Vector3(0, 3000, 0))];
                renderer.SetWorldSelection(new WorldSelection(nodes, [key]));
                renderer.WorldWind = new Vector2(0, 12);
                byte[] rest = Draw(0);
                Assert.Equal(2, renderer.WorldClothsMoving);
                Assert.Equal(rest, Draw(0));
                byte[] blown = rest;
                for (int i = 0; i < 90; i++)
                    blown = Draw(1 / 60f);
                Assert.True(Enumerable.Range(0, size * size).Count(i => Math.Abs(blown[i * 4 + 1] - rest[i * 4 + 1]) > 8) > 200);
                // Picked where it hangs now, as the placement it is.
                var picked = Enumerable.Range(0, size / 4).SelectMany(x => Enumerable.Range(0, size / 4).Select(y => renderer.PickWorldAt(x * 4, y * 4))).OfType<WorldPick>()
                    .Select(pick => pick.Node).Distinct().ToArray();
                Assert.Contains(nodes[0], picked);
                Assert.Contains(nodes[1], picked);
                // Carried by the pointer, it isn't what it stands on: only the other one's cloth is a surface then.
                (int x, int y) = Enumerable.Range(0, size * size / 16).Select(i => (i % (size / 4) * 4, i / (size / 4) * 4)).First(at => renderer.PickWorldAt(at.Item1, at.Item2)?.Node == nodes[0]);
                WorldSurface? Surface(WorldLodNode except)
                {
                    Assert.True(renderer.AskWorldSurface(x, y, (except, -1)));
                    WorldSurface? found;
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    while (!renderer.TakeWorldSurface(out found))
                    {
                        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30));
                        Draw(0);
                    }
                    return found;
                }
                Assert.NotNull(Surface(nodes[1]));
                Assert.Null(Surface(nodes[0]));
                renderer.PickWorld(new WorldPick(key, nodes[1], -1, nodes[1].Transform));
                Draw(1 / 60f);
                // Turned away from, they're kept a while, then let go; back, they move again.
                renderer.Camera.Place(new Vector3(1.5f, -40, .5f), MathF.PI / 2, 0);
                Draw(1 / 60f);
                Assert.Equal(0, renderer.WorldClothsMoving);
                for (int i = 0; i < 60; i++)
                    Draw(.1f);
                Assert.Equal(0, renderer.WorldClothCopies);
                renderer.Camera.Place(new Vector3(1.5f, -4, .5f), -MathF.PI / 2, 0);
                Draw(1 / 60f);
                Assert.Equal((2, 2), (renderer.WorldClothsMoving, renderer.WorldClothCopies));
                renderer.ClearWorld();
                Draw(1 / 60f);
                Assert.Equal((0, 0), (renderer.WorldClothsMoving, renderer.WorldClothCopies));
                target.Destroy();
                var (type, message) = gpu.Device.PopErrorScopeSync(10_000_000_000);
                Assert.True(type == ErrorType.NoError, message);

                byte[] Draw(float seconds)
                {
                    renderer.FrameSeconds = seconds;
                    renderer.RenderTo(view);
                    HikariHopper.Gpu.Buffer readback = gpu.Device.CreateBuffer(new BufferDescriptor { Size = size * size * 4, Usage = BufferUsage.CopyDst | BufferUsage.MapRead });
                    CommandEncoder encoder = gpu.Device.CreateCommandEncoder();
                    encoder.CopyTextureToBuffer(new TexelCopyTextureInfo { Texture = target },
                        new TexelCopyBufferInfo { Buffer = readback, Layout = new TexelCopyBufferLayout { BytesPerRow = size * 4, RowsPerImage = size } }, new Extent3D(size, size, 1));
                    gpu.Queue.Submit(encoder.Finish());
                    readback.MapSync(MapMode.Read);
                    byte[] pixels = readback.GetConstMappedRange<byte[], byte>(0, size * size * 4, span => span.ToArray());
                    readback.Unmap();
                    readback.Destroy();
                    return pixels;
                }
            }
            finally
            {
                ViewportRenderer.DirectWorldDraws = false;
            }
        }
    }

    [Fact]
    public void In_the_model_viewer_a_click_meets_the_cloth_where_it_hangs()
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            using var renderer = new ViewportRenderer(gpu);
            renderer.Resize(64, 64);
            Drawable drawable = Strip();
            DrawableScene scene = GtaScene.Build([new SceneModel("awning", drawable, Matrix4x4.Identity, Cloth: Cloth(drawable))], TextureLookup.None);
            renderer.Show(scene);
            Assert.NotNull(renderer.ModelCloth);
            Texture target = gpu.Device.CreateTexture(new TextureDescriptor
            {
                Usage = TextureUsage.RenderAttachment,
                Dimension = TextureDimension.D2,
                Size = new Extent3D(64, 64, 1),
                Format = renderer.PresentFormat,
                MipLevelCount = 1,
                SampleCount = 1,
            });
            TextureView view = target.CreateView();
            Assert.Equal(scene.Vertices[0].Position, renderer.ModelVertex(0));
            for (int i = 0; i < 120; i++)
            {
                renderer.FrameSeconds = 1 / 60f;
                renderer.RenderTo(view);
            }
            // Down through its lower edge, blown out from under the pins.
            Vector3 edge = renderer.ModelVertex(0) + scene.Origin;
            Assert.True(Vector3.Distance(edge, Corners[2]) > .01f, $"{edge}");
            Vector3 inside = (renderer.ModelVertex(0) * .9f + renderer.ModelVertex(1) * .05f + renderer.ModelVertex(2) * .05f) + scene.Origin;
            var visibility = new PartVisibility(scene);
            Assert.Equal(0, visibility.PartAt(inside + Vector3.UnitZ * 3 , -Vector3.UnitZ, renderer.ModelVertex));
            Assert.Null(visibility.PartAt(inside + Vector3.UnitZ * 3, -Vector3.UnitZ));
            renderer.Show(GtaScene.Build(drawable, []));
            Assert.Null(renderer.ModelCloth);
            target.Destroy();
        }
    }
}
