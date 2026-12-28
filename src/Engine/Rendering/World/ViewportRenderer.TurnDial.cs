using System.Numerics;
using HikariHopper.Gpu;
using HikariHopper.Rendering.World;
using Buffer = HikariHopper.Gpu.Buffer;

namespace HikariHopper.Rendering;

// The dial under what the wheel turns (World/turn_dial.hlsl), over the frame with the gizmos: a quad on the surface, whose
// shapes the shader works out at each pixel, and its label, a picture of the text, over that.
internal sealed unsafe partial class ViewportRenderer
{
    private const int DialBytes = 5 * 16;

    private RenderPipeline dialPipeline = null!, dialLabelPipeline = null!;
    private BindGroupLayout dialLayout = null!;
    private BindGroup? dialGroup;
    private Buffer? dialBuffer;
    private Texture? dialLabel;
    private Vector2 dialLabelSize;
    private (TurnDial Dial, float Shown, float ArrowShown)? turnDial;

    /// <summary>The dial drawn, and how much of it and of its arrow shows; none when there's none.</summary>
    internal (TurnDial Dial, float Shown, float ArrowShown)? Dial => turnDial;

    /// <summary>Draws a dial over the frame, this much of it and of its arrow showing (0 to 1), in place of any before.</summary>
    public void ShowDial(in TurnDial dial, float shown, float arrowShown) => turnDial = shown > 0 || arrowShown > 0 ? (dial, shown, arrowShown) : null;

    /// <summary>What the dial says by its arrow, as a picture: BGRA, a pixel for each of the view's.</summary>
    public void ShowDialLabel(ReadOnlySpan<byte> pixels, int width, int height)
    {
        dialLabel?.Destroy();
        dialLabel = device.CreateTexture(new TextureDescriptor
        {
            Usage = TextureUsage.TextureBinding | TextureUsage.CopyDst,
            Dimension = TextureDimension.D2,
            Size = new Extent3D((uint)width, (uint)height, 1),
            Format = TextureFormat.BGRA8Unorm,
            MipLevelCount = 1,
            SampleCount = 1,
        });
        queue.WriteTexture(new TexelCopyTextureInfo { Texture = dialLabel, Aspect = TextureAspect.All }, pixels,
            new TexelCopyBufferLayout { BytesPerRow = 4 * (uint)width, RowsPerImage = (uint)height }, new Extent3D((uint)width, (uint)height, 1));
        dialLabelSize = new Vector2(width, height);
        dialGroup = null;
    }

    private void CreateTurnDial()
    {
        dialLayout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor
        {
            Entries =
            [
                new BindGroupLayoutEntry
                {
                    Binding = 0,
                    Visibility = ShaderStage.Vertex | ShaderStage.Fragment,
                    Buffer = new BufferBindingLayout { Type = BufferBindingType.Uniform, MinBindingSize = DialBytes },
                },
                new BindGroupLayoutEntry
                {
                    Binding = 1,
                    Visibility = ShaderStage.Fragment,
                    Texture = new TextureBindingLayout { SampleType = TextureSampleType.Float, ViewDimension = TextureViewDimension.D2 },
                },
            ],
        });
        Lazy<ShaderModule> shader = new(() => device.CreateShaderModule("world/turn-dial"));
        RenderPipeline Over(string name) => gpu.Pipeline($"turn-{name}/{viewFormat}", () => device.CreateRenderPipelineSync(new RenderPipelineDescriptor
        {
            Layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = [sceneLayout, dialLayout] }),
            Vertex = new VertexState { Module = shader.Value, EntryPoint = $"vs_{name}" },
            Primitive = new PrimitiveState { Topology = PrimitiveTopology.TriangleList, CullMode = CullMode.None },
            Fragment = new FragmentState
            {
                Module = shader.Value,
                EntryPoint = $"fs_{name}",
                Targets = new[]
                {
                    new ColorTargetState
                    {
                        Format = viewFormat,
                        Blend = new BlendState
                        {
                            Color = new BlendComponent { Operation = BlendOperation.Add, SrcFactor = BlendFactor.One, DstFactor = BlendFactor.OneMinusSrcAlpha },
                            Alpha = new BlendComponent { Operation = BlendOperation.Add, SrcFactor = BlendFactor.Zero, DstFactor = BlendFactor.One },
                        },
                    },
                },
            },
        }));
        dialPipeline = Over("dial");
        dialLabelPipeline = Over("label");
    }

    private void DrawTurnDial(CommandEncoder encoder)
    {
        if (turnDial is not var (dial, shown, arrowShown))
            return;
        if (dialLabel is null)
            ShowDialLabel([0, 0, 0, 0], 1, 1);
        dialBuffer ??= device.CreateBuffer(new BufferDescriptor { Size = DialBytes, Usage = BufferUsage.Uniform | BufferUsage.CopyDst });
        dialGroup ??= device.CreateBindGroup(new BindGroupDescriptor
        {
            Layout = dialLayout,
            Entries =
            [
                new BindGroupEntry { Binding = 0, Buffer = dialBuffer, Size = DialBytes },
                new BindGroupEntry { Binding = 1, TextureView = dialLabel!.CreateView() },
            ],
        });
        Vector2? label = shown > 0 ? dial.LabelAt(Camera, width, height, dialLabelSize) : null;
        queue.WriteBuffer(dialBuffer, 0, (ReadOnlySpan<Vector4>)
        [
            new Vector4(dial.Centre - origin, dial.Radius),
            new Vector4(dial.From, dial.Pixel),
            new Vector4(dial.Across, dial.Turned),
            new Vector4(dial.Step, shown, arrowShown, dial.Reach),
            new Vector4(label ?? default, dialLabelSize.X, dialLabelSize.Y),
        ]);
        RenderPassEncoder drawn = encoder.BeginRenderPass(new RenderPassDescriptor
        {
            ColorAttachments = [new RenderPassColorAttachment { View = frameView!, LoadOp = LoadOp.Load, StoreOp = StoreOp.Store }],
        });
        drawn.SetBindGroup(0, SteadyScene);
        drawn.SetBindGroup(1, dialGroup);
        drawn.SetPipeline(dialPipeline);
        drawn.Draw(6);
        if (label is not null)
        {
            drawn.SetPipeline(dialLabelPipeline);
            drawn.Draw(6);
        }
        drawn.End();
    }

    private void DestroyTurnDial()
    {
        dialBuffer?.Destroy();
        dialLabel?.Destroy();
        dialBuffer = null;
        dialLabel = null;
        dialGroup = null;
    }
}
