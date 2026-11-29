using HikariHopper.Rendering;
using WebGpuSharp;
using Buffer = WebGpuSharp.Buffer;

namespace HikariHopper.Tests;

// Gta5/self_shadow.wgsl: the self-shadow softened as Enhanced's directional light softens the G-buffer's, drawn by a
// probe (tests/Shaders/gta_soft_self_shadow_probe.wgsl) over a hard step from none to whole at column 32.
public sealed class GtaSoftSelfShadowTests
{
    private const int Width = 64, Height = 4, Edge = 32;

    private static string TestShader(string name)
    {
        using Stream stream = typeof(GtaSoftSelfShadowTests).Assembly.GetManifestResourceStream("HikariHopper.Tests.Shaders." + name)
            ?? throw new FileNotFoundException(name);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    // The self-shadow along the middle row, 0 to 255, over a surface this far from the eye, farther by the slope a pixel.
    private static byte[] Row(float depth, float slope)
    {
        GpuDevice gpu = TestGpu.Device();
        byte[] pixels;
        (ErrorType Type, string Message) error;
        lock (gpu.Gate)
        {
            Device device = gpu.Device;
            device.PushErrorScope(ErrorFilter.Validation);
            Texture target = device.CreateTexture(new TextureDescriptor
            {
                Usage = TextureUsage.RenderAttachment | TextureUsage.CopySrc,
                Dimension = TextureDimension.D2,
                Size = new Extent3D(Width, Height, 1),
                Format = TextureFormat.RGBA8Unorm,
                MipLevelCount = 1,
                SampleCount = 1,
            });
            BindGroupLayout layout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor
            {
                Entries =
                [
                    new BindGroupLayoutEntry
                    {
                        Binding = 0,
                        Visibility = ShaderStage.Fragment,
                        Buffer = new BufferBindingLayout { Type = BufferBindingType.Uniform, MinBindingSize = 16 },
                    },
                ],
            });
            ShaderModule probe = device.CreateShaderModuleWGSL(new ShaderModuleWGSLDescriptor
            {
                Code = ViewportRenderer.Read("Gta5/self_shadow.wgsl") + "\n" + TestShader("gta_soft_self_shadow_probe.wgsl"),
            });
            RenderPipeline pipeline = device.CreateRenderPipelineSync(new RenderPipelineDescriptor
            {
                Layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = [layout] }),
                Vertex = new VertexState { Module = probe, EntryPoint = "vs_probe" },
                Fragment = new FragmentState
                {
                    Module = probe,
                    EntryPoint = "fs_probe",
                    Targets = [new ColorTargetState { Format = TextureFormat.RGBA8Unorm, WriteMask = ColorWriteMask.All }],
                },
            });
            Buffer uniforms = device.CreateBuffer(new BufferDescriptor { Size = 16, Usage = BufferUsage.Uniform | BufferUsage.CopyDst });
            gpu.Queue.WriteBuffer(uniforms, 0, (ReadOnlySpan<float>)[Edge, depth, slope, 0]);
            CommandEncoder encoder = device.CreateCommandEncoder();
            RenderPassEncoder pass = encoder.BeginRenderPass(new RenderPassDescriptor
            {
                ColorAttachments =
                [
                    new RenderPassColorAttachment { View = target.CreateView(), LoadOp = LoadOp.Clear, StoreOp = StoreOp.Store, ClearValue = new Color(0, 0, 0, 0) },
                ],
            });
            pass.SetPipeline(pipeline);
            pass.SetBindGroup(0, device.CreateBindGroup(new BindGroupDescriptor
            {
                Layout = layout,
                Entries = [new BindGroupEntry { Binding = 0, Buffer = uniforms, Size = 16 }],
            }));
            pass.Draw(3);
            pass.End();
            Buffer readback = device.CreateBuffer(new BufferDescriptor { Size = Width * Height * 4, Usage = BufferUsage.CopyDst | BufferUsage.MapRead });
            encoder.CopyTextureToBuffer(new TexelCopyTextureInfo { Texture = target },
                new TexelCopyBufferInfo { Buffer = readback, Layout = new TexelCopyBufferLayout { BytesPerRow = Width * 4, RowsPerImage = Height } },
                new Extent3D(Width, Height, 1));
            gpu.Queue.Submit(encoder.Finish());
            readback.MapSync(MapMode.Read);
            pixels = readback.GetConstMappedRange<byte[], byte>(0, Width * Height * 4, span => span.ToArray());
            readback.Unmap();
            readback.Destroy();
            uniforms.Destroy();
            target.Destroy();
            error = device.PopErrorScopeSync(10_000_000_000);
        }
        Assert.True(error.Type == ErrorType.NoError, $"{error.Type}: {error.Message}");
        const int Middle = Height / 2;
        return [.. Enumerable.Range(0, Width).Select(x => pixels[(Middle * Width + x) * 4])];
    }

    [Fact]
    public void A_self_shadow_is_averaged_with_the_pixels_two_either_side_on_its_surface()
    {
        byte[] row = Row(100, 0);
        // Two left of the step, one of the five reaches a whole one; two right, one of the five reaches none.
        Assert.Equal(new byte[] { 0, 0, 51, 51, 204, 204, 255, 255 }, row[(Edge - 4)..(Edge + 4)]);
        Assert.Equal(0, row[0]);
        Assert.Equal(255, row[^1]);
    }

    [Fact]
    public void Neighbours_further_off_in_depth_than_a_fifth_of_a_percent_are_left_out()
    {
        // 2 m further two pixels on, at about 130 m: off the pixel's surface, as the light pass tells, so the step stays hard.
        byte[] row = Row(100, 1);
        Assert.Equal(new byte[] { 0, 0, 0, 0, 255, 255, 255, 255 }, row[(Edge - 4)..(Edge + 4)]);
    }
}
