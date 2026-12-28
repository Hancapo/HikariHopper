using System.Numerics;
using HikariHopper.Gpu;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;

namespace HikariHopper.Tests;

public sealed class TurnDialTests
{
    private const int Size = 256;

    private static OrbitCamera Above()
    {
        var camera = new OrbitCamera { Free = true };
        camera.Place(new Vector3(0, -6, 6), -MathF.PI / 2, MathF.PI / 4);
        return camera;
    }

    private static void Near(Vector3 expected, Vector3 actual) => Assert.True(Vector3.Distance(expected, actual) < 1e-4f, $"{expected} isn't {actual}");

    [Theory]
    [InlineData(0), InlineData(60), InlineData(195), InlineData(-45), InlineData(405)]
    public void It_turns_from_where_the_front_was_to_where_it_is(float degrees)
    {
        Matrix4x4 stood = Matrix4x4.CreateRotationZ(.4f), now = stood * Matrix4x4.CreateRotationZ(float.DegreesToRadians(degrees));
        TurnDial dial = TurnDial.Of(Vector3.Zero, Vector3.UnitZ, now, degrees, 15, 1, Above(), Size, Size);
        Near(Vector3.TransformNormal(-Vector3.UnitY, stood), dial.From);
        Near(Vector3.TransformNormal(-Vector3.UnitY, now), dial.Facing);
        Assert.Equal(degrees % 360, float.RadiansToDegrees(dial.Turned), 3);
    }

    [Fact]
    public void It_lies_on_the_slope_and_what_lies_on_its_front_has_a_way_it_faces()
    {
        Vector3 slope = Vector3.Normalize(new Vector3(0, 1, 2));
        TurnDial dial = TurnDial.Of(Vector3.Zero, slope, Matrix4x4.Identity, 30, 15, 1, Above(), Size, Size);
        Assert.Equal(0, Vector3.Dot(dial.From, slope), 4);
        Assert.Equal(0, Vector3.Dot(dial.Facing, slope), 4);
        // Tipped onto its front, its side.
        Near(Vector3.UnitX, TurnDial.Of(Vector3.Zero, Vector3.UnitZ, Matrix4x4.CreateRotationX(MathF.PI / 2), 0, 15, 1, Above(), Size, Size).Facing);
    }

    [Fact]
    public void Its_ring_goes_round_what_turns_but_stays_a_size_that_reads()
    {
        TurnDial Round(float reach, float step = 15) => TurnDial.Of(Vector3.Zero, Vector3.UnitZ, Matrix4x4.Identity, 0, step, reach, Above(), 1600, 900);
        Assert.Equal(1.5f, Round(1.5f).Radius, 4);
        Assert.True(Round(.01f).Radius / Round(.01f).Pixel >= 69);
        Assert.True(Round(500).Radius / Round(500).Pixel < 900 / 2);
        // Ticks at its steps, or a few apart where they would run together.
        Assert.Equal(15, float.RadiansToDegrees(Round(1.5f).Step), 3);
        TurnDial fine = Round(1.5f, step: 1);
        Assert.True(fine.Step * fine.Radius / fine.Pixel >= 9);
        Assert.Equal(0, float.RadiansToDegrees(fine.Step) % 1, 2);
    }

    [Theory]
    [InlineData(0), InlineData(90), InlineData(180), InlineData(270)]
    public void Its_label_is_by_the_arrow_and_clear_of_the_ring(float degrees)
    {
        OrbitCamera camera = Above();
        Vector2 size = new(50, 26);
        TurnDial dial = TurnDial.Of(Vector3.Zero, Vector3.UnitZ, Matrix4x4.CreateRotationZ(float.DegreesToRadians(degrees)), degrees, 15, 1.2f, camera, 1600, 900);
        Vector2 at = Assert.NotNull(dial.LabelAt(camera, 1600, 900, size));
        Func<Vector3, Vector2?> screen = GizmoShapes.Projector(camera, 1600, 900);
        Vector2 tip = screen(dial.Centre + dial.Facing * dial.Radius)!.Value;
        Assert.False(tip.X > at.X && tip.X < at.X + size.X && tip.Y > at.Y && tip.Y < at.Y + size.Y);
        Assert.True(Vector2.Distance(tip, at + size / 2) < 80);
        // Never out of the view.
        TurnDial aside = dial with { Centre = camera.Eye + camera.Forward * 5 + camera.Right * 9 };
        Assert.True(aside.LabelAt(camera, 1600, 900, size) is not { } kept || kept.X <= 1550 && kept.Y <= 874 && kept.X >= 0 && kept.Y >= 0);
    }

    /// <summary>Drawn over the frame, its lines go from nothing to white over a pixel or two, not at once.</summary>
    [Fact]
    public void Its_lines_have_smooth_edges_and_it_fades()
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            gpu.Device.PushErrorScope(ErrorFilter.Validation);
            using var renderer = new ViewportRenderer(gpu);
            renderer.Resize(Size, Size);
            renderer.Antialiasing = false;
            renderer.WorldShown = true;
            renderer.SetTime(13);
            renderer.Camera.Free = true;
            renderer.Camera.Place(new Vector3(0, -6, 6), -MathF.PI / 2, MathF.PI / 4);
            HikariHopper.Gpu.Texture target = gpu.Device.CreateTexture(new TextureDescriptor
            {
                Usage = TextureUsage.RenderAttachment | TextureUsage.CopySrc,
                Dimension = TextureDimension.D2,
                Size = new Extent3D(Size, Size, 1),
                Format = renderer.PresentFormat,
                MipLevelCount = 1,
                SampleCount = 1,
            });
            TextureView view = target.CreateView();
            TurnDial dial = TurnDial.Of(Vector3.Zero, Vector3.UnitZ, Matrix4x4.CreateRotationZ(MathF.PI / 3), 60, 15, 1, renderer.Camera, Size, Size);
            // The green of each pixel, how much more than without it.
            int[] Over(float shown, float arrow)
            {
                renderer.ShowDial(dial, 0, 0);
                byte[] without = Draw();
                renderer.ShowDial(dial, shown, arrow);
                byte[] with = Draw();
                return [.. Enumerable.Range(0, Size * Size).Select(i => with[i * 4 + 1] - without[i * 4 + 1])];
            }
            byte[] Draw()
            {
                renderer.RenderTo(view);
                HikariHopper.Gpu.Buffer readback = gpu.Device.CreateBuffer(new BufferDescriptor { Size = Size * Size * 4, Usage = BufferUsage.CopyDst | BufferUsage.MapRead });
                CommandEncoder encoder = gpu.Device.CreateCommandEncoder();
                encoder.CopyTextureToBuffer(new TexelCopyTextureInfo { Texture = target },
                    new TexelCopyBufferInfo { Buffer = readback, Layout = new TexelCopyBufferLayout { BytesPerRow = Size * 4, RowsPerImage = Size } }, new Extent3D(Size, Size, 1));
                gpu.Queue.Submit(encoder.Finish());
                readback.MapSync(MapMode.Read);
                byte[] pixels = readback.GetConstMappedRange<byte[], byte>(0, Size * Size * 4, span => span.ToArray());
                readback.Unmap();
                readback.Destroy();
                return pixels;
            }
            int[] whole = Over(1, 1), half = Over(.5f, .5f), arrow = Over(0, 1), none = Over(0, 0);
            int most = whole.Max();
            Assert.True(most > 60, $"{most}");
            int full = whole.Count(more => more > most * .9f), between = whole.Count(more => more > most * .25f && more <= most * .9f);
            Assert.True(between > full / 3, $"{between} between, {full} full");
            Assert.InRange(half.Max(), 1, most - 1);
            Assert.InRange(arrow.Count(more => more > most * .5f), 20, full / 2);
            Assert.All(none, more => Assert.Equal(0, more));
            target.Destroy();
            var (type, message) = gpu.Device.PopErrorScopeSync(10_000_000_000);
            Assert.True(type == ErrorType.NoError, message);
        }
    }
}
