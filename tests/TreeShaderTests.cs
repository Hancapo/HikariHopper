using System.Numerics;
using CommonFury.Vertices;
using FiveFury;
using FiveFury.Drawables;
using FiveFury.Ydr;
using HikariHopper.Rendering;
using HikariHopper.Tests.Textures;

namespace HikariHopper.Tests;

public sealed class TreeShaderTests
{
    private static byte[] Tree(GameTarget target, IEnumerable<(string Shader, DrawableMeshInput Mesh, DrawableRenderMask Mask)> parts,
        Action<DrawableMaterialInput>? setup = null, byte alpha = 255)
    {
        var builder = new DrawableBuilder { Name = "tree" };
        builder.AdditionalTextures.Add(TextureTestKit.Bgra("leaves", 4, 4, [40, 160, 60, alpha]));
        foreach (var (shader, mesh, mask) in parts)
        {
            var material = new DrawableMaterialInput { Name = mesh.Material, Shader = shader };
            material.Textures["DiffuseSampler"] = new FiveFury.Textures.TextureReference("leaves");
            setup?.Invoke(material);
            builder.Materials.Add(material);
            var model = new DrawableModelInput { RenderMask = mask };
            model.Meshes.Add(mesh);
            builder.Models.Add(model);
        }
        return new Ydr(builder.Build(target), target).Write();
    }

    private static byte[] Tree(GameTarget target, string shader, DrawableMeshInput mesh, Action<DrawableMaterialInput>? setup = null, byte alpha = 255) =>
        Tree(target, [(shader, mesh, DrawableRenderMask.Default | DrawableRenderMask.Shadow)], setup, alpha);

    private static DrawableScene Read(byte[] ydr) => ModelContent.Read("tree.ydr", ydr).Surfaces!;

    // A card of leaves two metres square, standing up and facing -Y, its middle at (0, 0, 1).
    private static DrawableMeshInput Card(string name = "card")
    {
        Vector3[] positions = [new(-1, 0, 0), new(1, 0, 0), new(1, 0, 2), new(-1, 0, 2)];
        var mesh = new DrawableMeshInput(positions, [0, 1, 2, 0, 2, 3], name);
        mesh.SetChannel(VertexSemantic.Normal, [.. Enumerable.Repeat(-Vector4.UnitY, 4)]);
        mesh.SetChannel(VertexSemantic.TexCoord0, [new(0, 1, 0, 0), new(1, 1, 0, 0), new(1, 0, 0, 0), new(0, 0, 0, 0)]);
        mesh.SetChannel(VertexSemantic.Color0, [.. Enumerable.Repeat(Vector4.One, 4)]);
        mesh.SetChannel(VertexSemantic.Color1, [.. Enumerable.Repeat(Vector4.One, 4)]);
        mesh.SetChannel(VertexSemantic.Tangent, [.. Enumerable.Repeat(new Vector4(1, 0, 0, 1), 4)]);
        // The centre, where Legacy keeps it.
        mesh.SetChannel(VertexSemantic.Binormal, [.. Enumerable.Repeat(new Vector4(0, 0, 1, 0), 4)]);
        return mesh;
    }

    // A billboard as the game's SLOD trees store theirs: every corner at its middle (0, 0, 1), where it is on the quad in
    // the first UV set, its cell of the atlas in the second, its size in the third and its alignment in the fourth.
    private static DrawableMeshInput Billboard(float alignment = 0, Vector3? middle = null)
    {
        Vector3[] positions = [.. Enumerable.Repeat(middle ?? new Vector3(0, 0, 1), 4)];
        var mesh = new DrawableMeshInput(positions, [0, 1, 2, 0, 2, 3], "billboard");
        mesh.SetChannel(VertexSemantic.Normal, [.. Enumerable.Repeat(-Vector4.UnitY, 4)]);
        mesh.SetChannel(VertexSemantic.Color0, [.. Enumerable.Repeat(Vector4.One, 4)]);
        mesh.SetChannel(VertexSemantic.TexCoord0, [new(0, 1, 0, 0), new(1, 1, 0, 0), new(1, 0, 0, 0), new(0, 0, 0, 0)]);
        mesh.SetChannel(VertexSemantic.TexCoord1, [new(.5f, .75f, 0, 0), new(.75f, .75f, 0, 0), new(.75f, .5f, 0, 0), new(.5f, .5f, 0, 0)]);
        mesh.SetChannel(VertexSemantic.TexCoord2, [.. Enumerable.Repeat(new Vector4(2, 2, 0, 0), 4)]);
        mesh.SetChannel(VertexSemantic.TexCoord3, [.. Enumerable.Repeat(new Vector4(alignment, 1, 0, 0), 4)]);
        return mesh;
    }

    [Theory]
    [InlineData(GameTarget.Legacy, "trees", 1, true)]
    [InlineData(GameTarget.Legacy, "trees_normal_spec", 1, true)]
    [InlineData(GameTarget.Legacy, "trees_normal_spec_camera_facing_tnt", 1, true)]
    [InlineData(GameTarget.Legacy, "trees_lod", 2, true)]
    [InlineData(GameTarget.Legacy, "trees_lod2", 3, false)]
    [InlineData(GameTarget.Enhanced, "trees_normal_spec", 1, true)]
    [InlineData(GameTarget.Enhanced, "trees_lod_tnt", 2, true)]
    [InlineData(GameTarget.Enhanced, "trees_lod2", 3, false)]
    public void The_tree_shaders_are_drawn_with_the_game_s_own_programs_and_cull_as_it_does(GameTarget target, string shader, int program,
        bool culls)
    {
        SurfaceMaterial material = (SurfaceMaterial)Assert.Single(Read(Tree(target, shader, Card())).Materials);
        Assert.True(material.Rebuilt);
        Assert.Equal(program, (int)material.Tree);
        Assert.Equal(program, material.Uniforms[104]);
        Assert.Equal(culls, material.CullsBack);
        Assert.Equal(shader.Contains("camera"), material.TreeCards);
    }

    [Fact]
    public void A_tree_s_values_read_the_same_from_either_edition()
    {
        float[] Values(GameTarget target) => Assert.Single(Read(Tree(target, "trees_normal_spec", Card(), m =>
        {
            m.Parameters["AlphaTest"] = [.6f];
            m.Parameters["AlphaScale"] = [.7f];
            m.Parameters["SelfShadowing"] = [1];
            m.Parameters["ShadowFalloff"] = [0];
            m.Parameters["UseTreeNormals"] = [.5f];
            m.Parameters["specularIntensityMult"] = [.1f];
            m.Parameters["specularFalloffMult"] = [12];
        })).Materials).Gta().Uniforms;
        float[] legacy = Values(GameTarget.Legacy), enhanced = Values(GameTarget.Enhanced);
        Assert.Equal(legacy, enhanced);
        // AlphaScale, AlphaTest; UseTreeNormals, SelfShadowing, ShadowFalloff; the specular constants as the program reads them.
        Assert.Equal([.7f, .6f], legacy[106..108]);
        Assert.Equal([.5f, 1, 0], legacy[108..111]);
        Assert.Equal(.1f, legacy[2], 5);
        Assert.Equal(12, legacy[1]);
        Assert.Equal(.97f, legacy[0], 5);
    }

    [Fact]
    public void A_tree_without_specular_writes_none_and_the_billboards_write_the_game_s_fixed_values()
    {
        float[] lod = Assert.Single(Read(Tree(GameTarget.Legacy, "trees_lod", Card())).Materials).Gta().Uniforms;
        Assert.Equal([0, 0, 0], lod[0..3]);
        // SelfShadowing's default.
        Assert.Equal(.8f, lod[109], 5);
        float[] billboard = Assert.Single(Read(Tree(GameTarget.Legacy, "trees_lod2", Billboard(), m => m.Parameters["treeLod2Params"] = [3, 4, 0, 0]))
            .Materials).Gta().Uniforms;
        Assert.Equal([.4999f, 512, 0], billboard[0..3]);
        Assert.Equal(1, billboard[109]);
        Assert.Equal([3, 4], billboard[112..114]);
    }

    [Fact]
    public void A_billboard_keeps_its_corners_at_its_middle_with_its_size_and_alignment_for_the_vertex_shader()
    {
        DrawableScene scene = Read(Tree(GameTarget.Legacy, "trees_lod2", Billboard(alignment: 1)));
        SurfaceVertex[] corners = [.. scene.Vertices.Take(4)];
        Assert.All(corners, corner => Assert.Equal(corners[0].Position, corner.Position));
        Assert.All(corners, corner => Assert.Equal(new Vector4(2, 2, 0, 1), corner.Tangent));
        Assert.All(corners, corner => Assert.Equal(1, corner.Uv2.X));
        Assert.Equal(new Vector2(.5f, .75f), corners[0].Uv1);
        Assert.Equal(new Vector2(0, 1), corners[0].Uv0);
    }

    [Fact]
    public void A_camera_card_keeps_its_centre_from_each_vertex()
    {
        DrawableScene scene = Read(Tree(GameTarget.Legacy, "trees_normal_spec_camera_facing", Card()));
        Vector3 centre = new Vector3(0, 0, 1) - scene.Origin;
        foreach (SurfaceVertex corner in scene.Vertices.Take(4))
        {
            Vector3 towards = new(corner.Uv1.X, corner.Uv1.Y, corner.Uv2.X);
            Assert.True(Vector3.Distance(centre, corner.Position + towards) < 1e-4f, $"{corner.Position} + {towards}");
        }
        // A card that isn't turned to the camera keeps its UV sets.
        DrawableScene plain = Read(Tree(GameTarget.Legacy, "trees_normal_spec", Card()));
        Assert.All(plain.Vertices.Take(4), corner => Assert.Equal(Vector2.Zero, corner.Uv1));
    }

    [Fact]
    public void A_shadow_proxy_only_casts_and_the_tree_it_stands_in_for_casts_nothing()
    {
        // As the game's trees have them: the tree drawn in the main view but not into the shadow (0xFD), its proxy only
        // into the shadow (0xE2).
        DrawableScene scene = Read(Tree(GameTarget.Legacy,
        [
            ("trees_normal_spec", Card("leaves"), (DrawableRenderMask)0xFD),
            ("trees_shadow_proxy", Card("proxy"), (DrawableRenderMask)0xE2),
        ]));
        SurfacePart tree = scene.Parts.Single(part => scene.Materials[part.Material].Shader == "trees_normal_spec");
        SurfacePart proxy = scene.Parts.Single(part => scene.Materials[part.Material].Shader == "trees_shadow_proxy");
        Assert.True(tree.Shown);
        Assert.False(tree.Casts);
        Assert.False(proxy.Shown);
        Assert.True(proxy.Casts);
        // A mask that names neither pass, as some made outside the game have, is drawn in every one, the reflection map's
        // among them.
        Assert.Equal(ScenePasses.Every, GtaScene.Passes(DrawableRenderMask.None));
        Assert.True(ViewportRenderer.Drawn(new SurfacePart(0, 0, 3, 0, Vector3.Zero, Passes: GtaScene.Passes(DrawableRenderMask.None)), reflected: true));
        // The game's own masks still keep a model out of the reflection map: a tree's proxy.
        Assert.False(ViewportRenderer.Drawn(proxy, reflected: true));
    }

    [Fact]
    public void A_part_of_a_format_without_render_masks_is_drawn_in_every_pass()
    {
        // RDR2's parts are made without a mask: the main view, the shadow and the 3D viewer's reflection map.
        var part = new SurfacePart(0, 0, 3, 0, Vector3.Zero);
        Assert.True(part.Shown);
        Assert.True(part.Casts);
        Assert.True(ViewportRenderer.Drawn(part, reflected: true));
        Assert.True(ViewportRenderer.Drawn(part, reflected: false));
    }

    [Theory]
    [InlineData(GameTarget.Legacy, "trees_lod2", 0)]
    [InlineData(GameTarget.Legacy, "trees_lod2d", 1)]
    [InlineData(GameTarget.Enhanced, "trees_lod2", 0)]
    [InlineData(GameTarget.Enhanced, "trees_lod2d", 1)]
    public void The_drawables_billboards_are_told_from_the_others(GameTarget target, string shader, int drawable)
    {
        SurfaceMaterial material = (SurfaceMaterial)Assert.Single(Read(Tree(target, shader, Billboard())).Materials);
        Assert.Equal(TreeProgram.Billboard, material.Tree);
        Assert.Equal(drawable, material.Uniforms[115]);
    }

    // Where a placement of a tree lands, looked at along +Y from 30 m away: its middle and its width on the screen, as the
    // game's vertex shader moves it and the placement's matrix places it.
    [Theory]
    // trees_lod2's billboards as the game's own: the middle (0, 3, 1) turned back with the corner, so a turned placement
    // leaves it where it was, and a scaled one scales it twice.
    [InlineData("trees_lod2", 0f, 1f, 0f, 3f, 1f, 2f)]
    [InlineData("trees_lod2", 90f, 1f, 0f, 3f, 1f, 2f)]
    [InlineData("trees_lod2", 0f, 2f, 0f, 12f, 4f, 8f)]
    // trees_lod2d's, the drawables' LODs: the middle turned by the placement, and scaled once; turned and scaled, its
    // middle's turned part keeps the scale the game takes out of the matrix's diagonal alone.
    [InlineData("trees_lod2d", 0f, 1f, 0f, 3f, 1f, 2f)]
    [InlineData("trees_lod2d", 90f, 1f, -3f, 0f, 1f, 2f)]
    [InlineData("trees_lod2d", 0f, 2f, 0f, 6f, 2f, 4f)]
    [InlineData("trees_lod2d", 90f, 2f, -12f, 0f, 2f, 4f)]
    // A card turned to the camera, two metres square, its middle (0, 0, 1): facing the camera, then placed, as the
    // game's: a turned placement turns it from the camera after, as it does the game's own camera-facing cards (60 degrees
    // leaves half its width; a quarter, none).
    [InlineData("trees_normal_spec_camera_facing", 0f, 1f, 0f, 0f, 1f, 2f)]
    [InlineData("trees_normal_spec_camera_facing", 0f, 2f, 0f, 0f, 2f, 4f)]
    [InlineData("trees_normal_spec_camera_facing", 60f, 1f, 0f, 0f, 1f, 1f)]
    public void A_placed_tree_lands_where_the_game_s_vertex_shader_puts_it(string shader, float heading, float scale, float x, float y, float z,
        float width)
    {
        byte[] ydr = Tree(GameTarget.Legacy, shader, shader.StartsWith("trees_lod2") ? Billboard(middle: new Vector3(0, 3, 1)) : Card());
        Matrix4x4 placement = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateRotationZ(heading * MathF.PI / 180);
        var (box, project, error) = Placed(ydr, placement);
        Assert.Null(error);
        Assert.NotNull(box);
        var (min, max) = box.Value;
        Vector2 middle = project(new Vector3(x, y, z));
        // Its middle, to a pixel or so.
        Assert.InRange((min.X + max.X) / 2, middle.X - 1.5f, middle.X + 1.5f);
        Assert.InRange((min.Y + max.Y) / 2, middle.Y - 1.5f, middle.Y + 1.5f);
        // Its width: the distance between its sides projected at its depth.
        float across = project(new Vector3(x + width / 2, y, z)).X - project(new Vector3(x - width / 2, y, z)).X;
        Assert.InRange(max.X - min.X + 1, across - 2.5f, across + 2.5f);
    }

    [Theory]
    // A tree's model draws its cut-out bucket from both sides; the same card in another bucket, or on a model that isn't
    // a tree, shows only its front.
    [InlineData(true, (byte)3, true)]
    [InlineData(true, (byte)0, false)]
    [InlineData(false, (byte)3, false)]
    public void A_tree_s_leaves_are_seen_from_behind_as_the_game_draws_them(bool tree, byte bucket, bool seen)
    {
        byte[] ydr = Tree(GameTarget.Legacy, "trees_normal_spec", Card(), material => material.RenderBucket = bucket);
        // Turned away from the camera: it shows its back.
        var (box, _, error) = Placed(ydr, Matrix4x4.CreateRotationZ(MathF.PI), tree);
        Assert.Null(error);
        Assert.Equal(seen, box is not null);
    }

    private const int PlacedWidth = 384, PlacedHeight = 288;

    // A drawable placed once in an otherwise empty world, its frame against the world's without it: the box of the pixels
    // it changes, how a point of the world projects to the frame's pixels, and the frames' GPU error, if any.
    private static ((Vector2 Min, Vector2 Max)? Box, Func<Vector3, Vector2> Project, string? Error) Placed(byte[] ydr, Matrix4x4 placement,
        bool tree = false)
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            var renderer = new ViewportRenderer(gpu);
            HikariHopper.Gpu.Texture target = gpu.Device.CreateTexture(new HikariHopper.Gpu.TextureDescriptor
            {
                Usage = HikariHopper.Gpu.TextureUsage.RenderAttachment | HikariHopper.Gpu.TextureUsage.CopySrc,
                Dimension = HikariHopper.Gpu.TextureDimension.D2,
                Size = new HikariHopper.Gpu.Extent3D(PlacedWidth, PlacedHeight, 1),
                Format = renderer.PresentFormat,
                MipLevelCount = 1,
                SampleCount = 1,
            });
            HikariHopper.Gpu.TextureView view = target.CreateView();
            renderer.Resize(PlacedWidth, PlacedHeight);
            renderer.WorldShown = true;
            renderer.SetTime(13);
            var eye = new Vector3(0, -30, 1);
            renderer.Camera.Frame(eye, 20);
            renderer.Camera.Free = true;
            renderer.Camera.Place(eye, -MathF.PI / 2, 0);
            gpu.Device.PushErrorScope(HikariHopper.Gpu.ErrorFilter.Validation);
            byte[] Frame()
            {
                for (int i = 0; i < 3; i++)
                    renderer.RenderTo(view);
                HikariHopper.Gpu.Buffer readback = gpu.Device.CreateBuffer(new HikariHopper.Gpu.BufferDescriptor
                {
                    Size = PlacedWidth * PlacedHeight * 4,
                    Usage = HikariHopper.Gpu.BufferUsage.CopyDst | HikariHopper.Gpu.BufferUsage.MapRead,
                });
                HikariHopper.Gpu.CommandEncoder encoder = gpu.Device.CreateCommandEncoder();
                encoder.CopyTextureToBuffer(new HikariHopper.Gpu.TexelCopyTextureInfo { Texture = target },
                    new HikariHopper.Gpu.TexelCopyBufferInfo { Buffer = readback, Layout = new HikariHopper.Gpu.TexelCopyBufferLayout { BytesPerRow = PlacedWidth * 4, RowsPerImage = PlacedHeight } },
                    new HikariHopper.Gpu.Extent3D(PlacedWidth, PlacedHeight, 1));
                gpu.Queue.Submit(encoder.Finish());
                readback.MapSync(HikariHopper.Gpu.MapMode.Read);
                byte[] pixels = readback.GetConstMappedRange<byte[], byte>(0, PlacedWidth * PlacedHeight * 4, span => span.ToArray());
                readback.Unmap();
                readback.Destroy();
                return pixels;
            }
            byte[] empty = Frame();
            FiveFury.Drawables.Drawable drawable = Ydr.Read(ydr).Drawable;
            var key = new HikariHopper.Rendering.World.WorldAssetKey(1, 2);
            Assert.True(renderer.AddWorldAsset(GtaWorldAssets.From(key, GtaScene.Build(drawable, []), [drawable], tree: tree),
                new HashSet<HikariHopper.Rendering.World.WorldAssetKey>(), long.MaxValue));
            while (renderer.HasPendingWorldUpload)
                renderer.ProcessWorldUploads();
            var node = new HikariHopper.Rendering.World.WorldLodNode(new HikariHopper.Rendering.World.WorldEntityId(1, 0), null, key, placement, Vector3.Zero, 50, 1000, 0, 0);
            renderer.SetWorldSelection(new HikariHopper.Rendering.World.WorldSelection([node], [key]));
            byte[] placed = Frame();
            var (matrix, origin) = renderer.SceneView;
            var (type, message) = gpu.Device.PopErrorScopeSync(5_000_000_000);
            renderer.Dispose();
            target.Destroy();
            Vector2 Project(Vector3 point)
            {
                Vector4 clip = Vector4.Transform(new Vector4(point - origin, 1), matrix);
                return new Vector2((clip.X / clip.W * .5f + .5f) * PlacedWidth - .5f, (.5f - clip.Y / clip.W * .5f) * PlacedHeight - .5f);
            }
            (Vector2 Min, Vector2 Max)? box = null;
            for (int y = 0; y < PlacedHeight; y++)
                for (int x = 0; x < PlacedWidth; x++)
                {
                    int at = (y * PlacedWidth + x) * 4;
                    if (Math.Abs(placed[at] - empty[at]) + Math.Abs(placed[at + 1] - empty[at + 1]) + Math.Abs(placed[at + 2] - empty[at + 2]) <= 12)
                        continue;
                    var here = new Vector2(x, y);
                    box = box is var (min, max) ? (Vector2.Min(min, here), Vector2.Max(max, here)) : (here, here);
                }
            return (box, Project, type == HikariHopper.Gpu.ErrorType.NoError ? null : $"{type}: {message}");
        }
    }

    [Fact]
    public void A_billboard_is_spread_across_the_view_and_the_trees_frames_raise_no_GPU_errors()
    {
        // Without its vertex shader's work a billboard has no area, and the view's middle shows what is behind it.
        var empty = Centre(null, out string? none);
        Assert.Null(none);
        var billboard = Centre(Tree(GameTarget.Legacy, "trees_lod2", Billboard()), out string? error);
        Assert.Null(error);
        Assert.NotEqual(empty, billboard);
        // Every tree program, cards and proxies among them, with the sun's shadow cast.
        foreach (string shader in new[] { "trees", "trees_normal_spec", "trees_normal_spec_camera_facing", "trees_normal_spec_camera_aligned_tnt",
            "trees_lod", "trees_lod_tnt", "trees_shadow_proxy" })
        {
            Centre(Tree(GameTarget.Legacy, shader, Card()), out error);
            Assert.True(error is null, $"{shader}: {error}");
        }
    }

    [Fact]
    public void A_billboard_whose_alpha_has_blurred_to_a_little_above_nought_is_cut_out_by_the_game_s_sub_sampled_alpha()
    {
        // As the far billboards' atlas reads at its small mips: alpha a little above nought everywhere. The material's
        // AlphaTest of nought would keep it all; the game's sub-sampled alpha keeps nothing under 0.1.
        var empty = Centre(null, out _);
        var faint = Centre(Tree(GameTarget.Legacy, "trees_lod2", Billboard(), m => m.Parameters["AlphaTest"] = [0], alpha: 20), out string? error);
        Assert.Null(error);
        Assert.Equal(empty, faint);
        // Whole, it is drawn.
        Assert.NotEqual(empty, Centre(Tree(GameTarget.Legacy, "trees_lod2", Billboard(), alpha: 255), out _));
    }

    // The drawable at the middle of a small view, with shadows: the middle's colour, and the frames' GPU error, if any.
    private static (byte R, byte G, byte B) Centre(byte[]? ydr, out string? error)
    {
        GpuDevice gpu = TestGpu.Device();
        const int Size = 64;
        lock (gpu.Gate)
        {
            var renderer = new ViewportRenderer(gpu);
            renderer.Resize(Size, Size);
            renderer.Shadows = true;
            gpu.Device.PushErrorScope(HikariHopper.Gpu.ErrorFilter.Validation);
            if (ydr is not null)
                renderer.Show(ModelContent.Read("tree.ydr", ydr).Surfaces!);
            else
                renderer.Show(new ViewportMesh(Vector3.Zero));
            renderer.Frame(new CommonFury.Numerics.Aabb3(new Vector3(-1, -1, 0), new Vector3(1, 1, 2)));
            HikariHopper.Gpu.Texture target = gpu.Device.CreateTexture(new HikariHopper.Gpu.TextureDescriptor
            {
                Usage = HikariHopper.Gpu.TextureUsage.RenderAttachment | HikariHopper.Gpu.TextureUsage.CopySrc,
                Dimension = HikariHopper.Gpu.TextureDimension.D2,
                Size = new HikariHopper.Gpu.Extent3D(Size, Size, 1),
                Format = renderer.PresentFormat,
                MipLevelCount = 1,
                SampleCount = 1,
            });
            HikariHopper.Gpu.TextureView view = target.CreateView();
            for (int i = 0; i < 4; i++)
                renderer.RenderTo(view);
            HikariHopper.Gpu.Buffer readback = gpu.Device.CreateBuffer(new HikariHopper.Gpu.BufferDescriptor
            {
                Size = Size * Size * 4,
                Usage = HikariHopper.Gpu.BufferUsage.CopyDst | HikariHopper.Gpu.BufferUsage.MapRead,
            });
            HikariHopper.Gpu.CommandEncoder encoder = gpu.Device.CreateCommandEncoder();
            encoder.CopyTextureToBuffer(new HikariHopper.Gpu.TexelCopyTextureInfo { Texture = target },
                new HikariHopper.Gpu.TexelCopyBufferInfo { Buffer = readback, Layout = new HikariHopper.Gpu.TexelCopyBufferLayout { BytesPerRow = Size * 4, RowsPerImage = Size } },
                new HikariHopper.Gpu.Extent3D(Size, Size, 1));
            gpu.Queue.Submit(encoder.Finish());
            readback.MapSync(HikariHopper.Gpu.MapMode.Read);
            byte[] pixels = readback.GetConstMappedRange<byte[], byte>(0, Size * Size * 4, span => span.ToArray());
            readback.Unmap();
            readback.Destroy();
            var (type, message) = gpu.Device.PopErrorScopeSync(5_000_000_000);
            error = type == HikariHopper.Gpu.ErrorType.NoError ? null : $"{type}: {message}";
            target.Destroy();
            renderer.Dispose();
            int at = (Size / 2 * Size + Size / 2) * 4;
            return (pixels[at], pixels[at + 1], pixels[at + 2]);
        }
    }
}
