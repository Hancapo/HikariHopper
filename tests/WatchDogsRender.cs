using System.Numerics;
using HikariHopper.Gpu;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;
using SkiaSharp;

namespace HikariHopper.Tests;

internal static class WatchDogsRender
{
    internal static void SavePng(DrawableScene scene, string path, int size = 768, float yaw = -35, float pitch = -25,
        float hours = DayCycle.DefaultHours, float? fromLight = null) =>
        Capture(path, size, size, (renderer, view) =>
        {
            renderer.SetTime(hours);
            renderer.Show(scene);
            renderer.Frame(scene.Box);
            if (fromLight is { } degrees)
            {
                Vector3 light = DayCycle.Evaluate(renderer.Hours, renderer.Sky).Direction;
                float azimuth = MathF.Atan2(light.Y, light.X) + degrees * MathF.PI / 180;
                yaw = MathF.IEEERemainder(renderer.Camera.Yaw - azimuth, MathF.Tau) / .006f;
            }
            renderer.Camera.Orbit(yaw, pitch);
            for (int i = 0; i < 8; i++)
                renderer.RenderTo(view);
        });

    internal static void SaveWorldPng(Core.WorldIndex index, string path, Vector3 eye, float yaw, float pitch, float hours = 13) =>
        Capture(path, 1024, 576, (renderer, view) =>
        {
            renderer.WorldShown = true;
            renderer.SetTime(hours);
            renderer.Camera.Free = true;
            renderer.Camera.Place(eye, yaw, pitch);
            using var streamer = new WorldStreamer(index);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            int quiet = 0;
            while (clock.Elapsed < TimeSpan.FromMinutes(1) && quiet < 30)
            {
                TestContext.Current.CancellationToken.ThrowIfCancellationRequested();
                streamer.Update(renderer, 1 / 30f, renderer.Hours);
                renderer.RenderTo(view);
                quiet = streamer.Busy ? 0 : quiet + 1;
                Thread.Sleep(5);
            }
            File.WriteAllText(Path.ChangeExtension(path, ".txt"), streamer.Status);
        });

    private static void Capture(string path, int width, int height, Action<ViewportRenderer, TextureView> draw)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            using var renderer = new ViewportRenderer(gpu);
            renderer.Resize(width, height);
            var size = new Extent3D((uint)width, (uint)height, 1);
            var target = gpu.Device.CreateTexture(new TextureDescriptor
            {
                Usage = TextureUsage.RenderAttachment | TextureUsage.CopySrc,
                Dimension = TextureDimension.D2,
                Size = size,
                Format = renderer.PresentFormat,
                MipLevelCount = 1,
                SampleCount = 1,
            });
            var readback = gpu.Device.CreateBuffer(new BufferDescriptor
            {
                Size = (ulong)(width * height * 4),
                Usage = BufferUsage.CopyDst | BufferUsage.MapRead,
            });
            try
            {
                draw(renderer, target.CreateView());
                var encoder = gpu.Device.CreateCommandEncoder();
                encoder.CopyTextureToBuffer(new TexelCopyTextureInfo { Texture = target },
                    new TexelCopyBufferInfo { Buffer = readback, Layout = new TexelCopyBufferLayout { BytesPerRow = (uint)(width * 4), RowsPerImage = (uint)height } }, size);
                gpu.Queue.Submit(encoder.Finish());
                readback.MapSync(MapMode.Read);
                var pixels = readback.GetConstMappedRange<byte[], byte>(0, (nuint)(width * height * 4), span => span.ToArray());
                readback.Unmap();
                bool bgra = renderer.PresentFormat.ToString().StartsWith("BGRA", StringComparison.OrdinalIgnoreCase);
                var info = new SKImageInfo(width, height, bgra ? SKColorType.Bgra8888 : SKColorType.Rgba8888, SKAlphaType.Opaque);
                using var image = SKImage.FromPixelCopy(info, pixels);
                using var png = image.Encode(SKEncodedImageFormat.Png, 100);
                using var file = File.Create(path);
                png.SaveTo(file);
            }
            finally
            {
                readback.Destroy();
                target.Destroy();
            }
        }
    }
}
