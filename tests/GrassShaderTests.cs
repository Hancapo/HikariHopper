using System.Numerics;
using CommonFury.Numerics;
using CommonFury.Vertices;
using FiveFury;
using FiveFury.Drawables;
using FiveFury.Ydr;
using HikariHopper.Gpu;
using HikariHopper.Rendering;
using HikariHopper.Rendering.Cloth;
using HikariHopper.Rendering.World;
using HikariHopper.Tests.Textures;

namespace HikariHopper.Tests;

/// <summary>The grass batches' plants: the wind they bend in, how they thin out, and GTA V's grass_batch as it's drawn.</summary>
public sealed class GrassShaderTests
{
    // A card two metres square standing up, facing -Y with its normals up as grass has them, that only takes its plant's colour
    // where it's painted, and doesn't sway.
    private static byte[] Plant(GameTarget target = GameTarget.Legacy, float painted = 1, Action<DrawableMaterialInput>? setup = null, byte alpha = 255)
    {
        Vector3[] positions = [new(-1, 0, 0), new(1, 0, 0), new(1, 0, 2), new(-1, 0, 2)];
        var mesh = new DrawableMeshInput(positions, [0, 1, 2, 0, 2, 3], "blade");
        mesh.SetChannel(VertexSemantic.Normal, [.. Enumerable.Repeat(Vector4.UnitZ, 4)]);
        mesh.SetChannel(VertexSemantic.TexCoord0, [new(0, 1, 0, 0), new(1, 1, 0, 0), new(1, 0, 0, 0), new(0, 0, 0, 0)]);
        mesh.SetChannel(VertexSemantic.Color0, [.. Enumerable.Repeat(new Vector4(0, 0, 1, 1), 4)]);
        mesh.SetChannel(VertexSemantic.Color1, [.. Enumerable.Repeat(new Vector4(painted, 1, 1, 1), 4)]);
        var builder = new DrawableBuilder { Name = "grass" };
        builder.AdditionalTextures.Add(TextureTestKit.Bgra("grass", 4, 4, [200, 200, 200, alpha]));
        var material = new DrawableMaterialInput { Name = "blade", Shader = "grass_batch" };
        material.Textures["DiffuseSampler"] = new FiveFury.Textures.TextureReference("grass");
        setup?.Invoke(material);
        builder.Materials.Add(material);
        var model = new DrawableModelInput();
        model.Meshes.Add(mesh);
        builder.Models.Add(model);
        return new Ydr(builder.Build(target), target).Write();
    }

    private const int Width = 192, Height = 144;

    // One plant of a batch four metres in front of the camera, by day: the colour in the middle of the frame, and that of the world
    // without it.
    private static (Vector3 Plant, Vector3 Empty) Seen(byte[] ydr, float heading, WorldGrassAttributes attributes)
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            var renderer = new ViewportRenderer(gpu);
            HikariHopper.Gpu.Texture target = gpu.Device.CreateTexture(new TextureDescriptor
            {
                Usage = TextureUsage.RenderAttachment | TextureUsage.CopySrc,
                Dimension = TextureDimension.D2,
                Size = new Extent3D(Width, Height, 1),
                Format = renderer.PresentFormat,
                MipLevelCount = 1,
                SampleCount = 1,
            });
            TextureView view = target.CreateView();
            renderer.Resize(Width, Height);
            renderer.WorldShown = true;
            renderer.SetTime(13);
            var eye = new Vector3(0, -4, 1);
            renderer.Camera.Frame(eye, 20);
            renderer.Camera.Free = true;
            renderer.Camera.Place(eye, -MathF.PI / 2, 0);
            gpu.Device.PushErrorScope(ErrorFilter.Validation);
            Vector3 empty = Middle();
            FiveFury.Drawables.Drawable drawable = Ydr.Read(ydr).Drawable;
            var key = new WorldAssetKey(1, 2);
            Assert.True(renderer.AddWorldAsset(GtaWorldAssets.From(key, GtaScene.Build(drawable, []), [drawable], tree: false), new HashSet<WorldAssetKey>(), long.MaxValue));
            while (renderer.HasPendingWorldUpload)
                renderer.ProcessWorldUploads();
            Matrix4x4 t = Matrix4x4.CreateRotationZ(heading);
            var rows = new Matrix3x4(new(t.M11, t.M21, t.M31, t.M41), new(t.M12, t.M22, t.M32, t.M42), new(t.M13, t.M23, t.M33, t.M43));
            var node = new WorldLodNode(new WorldEntityId(1, 0), null, key, Matrix4x4.Identity, Vector3.Zero, 50, 1000, 0, 0)
            {
                Instances = [new WorldInstance(rows, Vector3.UnitZ, 2) { Grass = attributes }],
            };
            renderer.SetWorldSelection(new WorldSelection([node], [key]));
            Vector3 plant = Middle();
            var (type, message) = gpu.Device.PopErrorScopeSync(5_000_000_000);
            renderer.Dispose();
            target.Destroy();
            Assert.True(type == ErrorType.NoError, message);
            return (plant, empty);

            // The mean of the frame's middle, a sixteenth of it.
            Vector3 Middle()
            {
                for (int i = 0; i < 3; i++)
                    renderer.RenderTo(view);
                const int row = 1024;
                HikariHopper.Gpu.Buffer readback = gpu.Device.CreateBuffer(new BufferDescriptor { Size = row * Height, Usage = BufferUsage.CopyDst | BufferUsage.MapRead });
                CommandEncoder encoder = gpu.Device.CreateCommandEncoder();
                encoder.CopyTextureToBuffer(new TexelCopyTextureInfo { Texture = target },
                    new TexelCopyBufferInfo { Buffer = readback, Layout = new TexelCopyBufferLayout { BytesPerRow = row, RowsPerImage = Height } }, new Extent3D(Width, Height, 1));
                gpu.Queue.Submit(encoder.Finish());
                readback.MapSync(MapMode.Read);
                byte[] pixels = readback.GetConstMappedRange<byte[], byte>(0, row * Height, span => span.ToArray());
                readback.Unmap();
                readback.Destroy();
                Vector3 sum = default;
                for (int y = Height * 3 / 8; y < Height * 5 / 8; y++)
                    for (int x = Width * 3 / 8; x < Width * 5 / 8; x++)
                        sum += new Vector3(pixels[y * row + x * 4], pixels[y * row + x * 4 + 1], pixels[y * row + x * 4 + 2]);
                return sum / (Height / 4 * (Width / 4));
            }
        }
    }

    private static readonly WorldGrassAttributes White = new(Vector3.One, 1, 50, 90);

    [Fact]
    public void A_blade_is_lit_the_same_from_either_side()
    {
        byte[] ydr = Plant();
        (Vector3 front, Vector3 empty) = Seen(ydr, 0, White);
        (Vector3 back, _) = Seen(ydr, MathF.PI, White);
        Assert.True(Vector3.Distance(front, empty) > 12, $"{front} over {empty}");
        Assert.True(Vector3.Distance(front, back) < 4, $"{front} and {back}");
    }

    [Fact]
    public void A_plant_takes_its_colour_only_where_it_is_painted()
    {
        WorldGrassAttributes red = White with { Color = new Vector3(1, .2f, .2f) };
        float Spread(Vector3 colour) => MathF.Max(colour.X, MathF.Max(colour.Y, colour.Z)) - MathF.Min(colour.X, MathF.Min(colour.Y, colour.Z));
        (Vector3 painted, _) = Seen(Plant(), 0, red);
        (Vector3 bare, _) = Seen(Plant(painted: 0), 0, red);
        (Vector3 white, _) = Seen(Plant(), 0, White);
        Assert.True(Spread(painted) > Spread(white) + 40, $"{painted} and {white}");
        Assert.True(Vector3.Distance(bare, white) < 4, $"{bare} and {white}");
    }

    [Fact]
    public void A_plant_is_gone_past_where_its_fade_ends_and_cut_out_by_its_own_alpha_test()
    {
        (Vector3 gone, Vector3 empty) = Seen(Plant(), 0, White with { FadeStart = 1, FadeEnd = 3 });
        Assert.True(Vector3.Distance(gone, empty) < 2, $"{gone} over {empty}");
        // An alpha of 40 %: under a test at a half, over the game's quarter.
        byte[] Cut(float at) => Plant(alpha: 102, setup: material => material.Parameters["gAlphaTest"] = [at]);
        (Vector3 kept, empty) = Seen(Cut(.25f), 0, White);
        Assert.True(Vector3.Distance(kept, empty) > 12, $"{kept} over {empty}");
        (Vector3 cut, empty) = Seen(Cut(.5f), 0, White);
        Assert.True(Vector3.Distance(cut, empty) < 2, $"{cut} over {empty}");
    }

    [Theory]
    [InlineData(GameTarget.Legacy)]
    [InlineData(GameTarget.Enhanced)]
    public void Grass_reads_how_it_moves_and_where_it_is_cut_out_from_either_edition(GameTarget target)
    {
        byte[] ydr = Plant(target, setup: material =>
        {
            material.Parameters["uMovementParams"] = [.05f, .02f, .3f, .6f];
            material.Parameters["gAlphaTest"] = [.4f];
        });
        var grass = (SurfaceMaterial)Assert.Single(ModelContent.Read("grass.ydr", ydr).Surfaces!.Materials);
        Assert.True(grass is { Grass: true, Rebuilt: true, AlphaMode: AlphaMode.Mask });
        Assert.Equal(.4f, grass.Uniforms[12]);
        Assert.Equal([.05f, .02f, .3f, .6f], grass.Uniforms[112..116]);
    }

    [Fact]
    public void A_batch_thins_out_plant_by_plant_from_where_its_fade_begins_to_where_it_ends()
    {
        (float Start, float End)[] fades = [.. Enumerable.Range(0, 4000).Select(i => WorldGrassAttributes.Fade(i * .37f, i * .11f, i, 20, 120))];
        Assert.All(fades, fade =>
        {
            Assert.InRange(fade.Start, 20, 95.001f);
            Assert.InRange(fade.End, 45, 120.001f);
            Assert.Equal(25, fade.End - fade.Start, 2);
        });
        // Most go early, and some stay to the end.
        Assert.InRange(fades.Count(fade => fade.End < 70), 2000, 3200);
        Assert.InRange(fades.Count(fade => fade.End > 110), 200, 1200);
        // Neighbours by themselves.
        Assert.True(fades.Take(20).Max(fade => fade.End) - fades.Take(20).Min(fade => fade.End) > 40);
    }

    [Fact]
    public void The_ground_wind_is_the_cloths_with_its_gusts_rolled_along()
    {
        Vector2 velocity = ClothWind.Heading * 4;
        (Vector4 wind, Vector4 waves) = GroundWind.At(velocity, 10);
        ClothWind.Gust gust = new ClothWind(velocity).At(10);
        Assert.Equal(gust.Speed, new Vector2(wind.X, wind.Y).Length(), 3);
        Assert.Equal(ClothWind.Heading, new Vector2(wind.Z, wind.W));
        Assert.Equal(10, waves.W);
        // Carried farther a moment later, and never so far that a float loses them.
        (_, Vector4 later) = GroundWind.At(velocity, 10.1);
        Assert.Equal(4 * 1.7f * .1f * GroundWind.Long, later.X - waves.X, 3);
        (_, Vector4 long_after) = GroundWind.At(velocity, 1e6);
        Assert.All(new[] { long_after.X, long_after.Y, long_after.Z }, turn => Assert.InRange(turn, 0, MathF.Tau));
        Assert.InRange(long_after.W, 0, 3600);
        // No wind, still a way for it to blow.
        (wind, _) = GroundWind.At(Vector2.Zero, 10);
        Assert.Equal((0f, 0f), (wind.X, wind.Y));
        Assert.Equal(1, new Vector2(wind.Z, wind.W).Length(), 3);
    }
}
