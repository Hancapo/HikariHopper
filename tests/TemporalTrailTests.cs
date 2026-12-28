using System.Numerics;
using CommonFury.Vertices;
using FiveFury;
using FiveFury.Drawables;
using FiveFury.Ydr;
using HikariHopper.Gpu;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;

namespace HikariHopper.Tests;

/// <summary>What the anti-aliasing over time leaves where something was.</summary>
public sealed class TemporalTrailTests
{
    // A game's passes with nothing of their own but the anti-aliasing: there's no sky behind the world.
    private sealed class Blended : WorldPasses
    {
        internal override bool HasSky => false;
        internal override TemporalAntialiasing Temporal { get; } = new();
        internal override bool Prepare(CommandEncoder encoder) => false;
        internal override void DrawSky(RenderPassEncoder pass) { }
        public override void Dispose() { }
    }

    [Theory]
    // Metres a frame at 240 a second: about a seventh, a half and three of the test's pixels.
    [InlineData(.05f)]
    [InlineData(.2f)]
    [InlineData(1f)]
    public void Something_that_passes_before_nothing_leaves_no_trail(float step)
    {
        GpuDevice gpu = TestGpu.Device();
        // A 4 m square, facing up; turned to face the camera, 10 m off.
        Vector3[] positions = [new(-2, -2, 0), new(2, -2, 0), new(2, 2, 0), new(-2, 2, 0)];
        var mesh = new DrawableMeshInput(positions, [0, 1, 2, 0, 2, 3], "surface");
        mesh.SetChannel(VertexSemantic.Normal, [.. Enumerable.Repeat(Vector4.UnitZ, 4)]);
        mesh.SetChannel(VertexSemantic.Color0, [.. Enumerable.Repeat(Vector4.One, 4)]);
        var builder = new DrawableBuilder { Name = "board" };
        builder.Materials.Add(new DrawableMaterialInput { Name = "surface", Shader = "default" });
        var model = new DrawableModelInput();
        model.Meshes.Add(mesh);
        builder.Models.Add(model);
        Drawable drawable = Ydr.Read(new Ydr(builder.Build(GameTarget.Legacy), GameTarget.Legacy).Write()).Drawable;
        var key = new WorldAssetKey(1, 2);
        var asset = GtaWorldAssets.From(key, GtaScene.Build(drawable, []), [drawable]);
        lock (gpu.Gate)
        {
            const int Width = 64, Height = 32;
            var renderer = new ViewportRenderer(gpu);
            Texture target = gpu.Device.CreateTexture(new TextureDescriptor
            {
                Usage = TextureUsage.RenderAttachment,
                Size = new Extent3D(Width, Height, 1),
                Format = renderer.PresentFormat,
            });
            gpu.Device.PushErrorScope(ErrorFilter.Validation);
            renderer.Resize(Width, Height);
            renderer.WorldShown = true;
            renderer.SetTime(12);
            renderer.FrameSeconds = 1 / 240f;
            renderer.ShowWorldPasses(new Blended());
            renderer.Camera.Frame(Vector3.Zero, 20);
            renderer.Camera.Free = true;
            renderer.Camera.Place(Vector3.Zero, 0, 0);
            Vector3 ahead = renderer.Camera.Forward * 10, side = renderer.Camera.Right;
            Assert.True(renderer.AddWorldAsset(asset, new HashSet<WorldAssetKey>(), long.MaxValue));
            while (renderer.HasPendingWorldUpload)
                renderer.ProcessWorldUploads();
            Vector3 toward = -renderer.Camera.Forward, up = Vector3.UnitZ, across = Vector3.Cross(up, toward);
            var facing = new Matrix4x4(across.X, across.Y, across.Z, 0, up.X, up.Y, up.Z, 0, toward.X, toward.Y, toward.Z, 0, ahead.X, ahead.Y, ahead.Z, 1);
            renderer.SetWorldSelection(new WorldSelection([new WorldLodNode(new WorldEntityId(1, 0), null, key, facing, ahead, 3, 1000, 0, 0)], [key]));

            // Stood still before it, then past it to one side, the board going to the other.
            for (int i = 0; i < 20; i++)
                renderer.RenderTo(target.CreateView());
            float board = GtaCoronaTests.HdrRed(gpu, renderer, Width / 2, Height / 2), nothing = GtaCoronaTests.HdrRed(gpu, renderer, 2, 2);
            Assert.True(MathF.Abs(board - nothing) > .02f, $"{board} against {nothing}");
            float at = 0;
            for (; at < 4; at += step)
            {
                renderer.Camera.Place(side * at, 0, 0);
                renderer.RenderTo(target.CreateView());
            }
            at -= step;
            // Where the board's edge is now, and the pixels it has just left.
            float scale = Width / 2f / (10 * OrbitCamera.UsualTanHalf * Width / Height);
            int edge = (int)MathF.Ceiling(Width / 2f + (2 - at) * scale);
            for (int x = edge + 3; x < edge + 9; x++)
            {
                float left = GtaCoronaTests.HdrRed(gpu, renderer, x, Height / 2);
                Assert.True(MathF.Abs(left - nothing) < MathF.Abs(board - nothing) * .05f, $"{x}, past {edge}: {left}, the board {board}, nothing {nothing}");
            }
            var (type, message) = gpu.Device.PopErrorScopeSync(5_000_000_000);
            Assert.True(type == ErrorType.NoError, message);
            renderer.Dispose();
            target.Destroy();
        }
    }
}
