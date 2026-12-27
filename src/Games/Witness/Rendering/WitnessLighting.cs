using System.Numerics;
using HikariHopper.Gpu;
using HikariHopper.Rendering;
using Buffer = HikariHopper.Gpu.Buffer;
using Texture = HikariHopper.Gpu.Texture;

namespace HikariHopper.Games.Witness;

/// <summary>
/// The Witness' part of the lighting: the frame's values (Witness/frame.hlsl), the island's lightmaps, its colour map and
/// the light probe near the camera, and the table its world is graded with. The sun stands still, so its hour doesn't
/// matter.
/// </summary>
internal sealed class WitnessLighting(ViewportRenderer renderer) : GameLighting
{
    private const int FrameVectors = 8;

    // What a surface without a lightmap is lit with, as the game's default lightmap holds it.
    private static readonly Vector3 DefaultLight = new(4.51f, 6.16f, 8.54f);

    // A model on its own is lit as most of the island is, under trees and beside walls; and the viewer's frame is exposed
    // for another game's light.
    private const float ViewerShade = 1 / 3f, ViewerScale = .9f;

    private readonly Vector4[] values = new Vector4[FrameVectors];
    private Buffer? frame, noRecords;
    private Texture? noLightmaps, noColours, noCube, noTable;
    private WitnessWorldPasses? shown;

    internal override void BeginFrame(CommandEncoder encoder)
    {
        var passes = renderer.ShownPasses as WitnessWorldPasses;
        if (passes != shown)
        {
            shown = passes;
            renderer.CreateLightGroups();
        }
        passes?.BeginFrame();
        WriteFrame();
    }

    private void WriteFrame()
    {
        Array.Clear(values);
        if (shown is null)
        {
            values[3] = new(32, 32, 32, 0);
            values[4] = new(DefaultLight * ViewerShade, ViewerScale);
        }
        else
        {
            shown.WriteFrame(values);
            values[4] = new(DefaultLight, 1);
        }
        renderer.Queue.WriteBuffer(Frame, 0, (ReadOnlySpan<Vector4>)values);
    }

    private Buffer Frame
    {
        get
        {
            if (frame is null)
            {
                frame = renderer.Device.CreateBuffer(new BufferDescriptor { Size = FrameVectors * 16, Usage = BufferUsage.Uniform | BufferUsage.CopyDst });
                WriteFrame();
            }
            return frame;
        }
    }

    internal override IEnumerable<BindGroupLayoutEntry> LayoutEntries { get; } =
    [
        new()
        {
            Binding = 26,
            Visibility = ShaderStage.Vertex | ShaderStage.Fragment,
            Buffer = new BufferBindingLayout { Type = BufferBindingType.Uniform, MinBindingSize = FrameVectors * 16 },
        },
        Sampled(27, TextureViewDimension.D2Array, ShaderStage.Vertex | ShaderStage.Fragment),
        Sampled(28, TextureViewDimension.D2Array, ShaderStage.Vertex | ShaderStage.Fragment),
        new()
        {
            Binding = 29,
            Visibility = ShaderStage.Vertex | ShaderStage.Fragment,
            Buffer = new BufferBindingLayout { Type = BufferBindingType.ReadOnlyStorage, MinBindingSize = WitnessLightmaps.RecordBytes },
        },
        Sampled(30, TextureViewDimension.D2, ShaderStage.Fragment),
        Sampled(31, TextureViewDimension.Cube, ShaderStage.Fragment),
    ];

    private static BindGroupLayoutEntry Sampled(uint binding, TextureViewDimension dimension, ShaderStage visibility) => new()
    {
        Binding = binding,
        Visibility = visibility,
        Texture = new TextureBindingLayout { SampleType = TextureSampleType.Float, ViewDimension = dimension },
    };

    internal override IEnumerable<BindGroupEntry> GroupEntries()
    {
        WitnessLightmaps? maps = shown?.Lightmaps;
        TextureView none = Layers(noLightmaps ??= Create(new Extent3D(1, 1, 1), TextureDimension.D2));
        return
        [
            new() { Binding = 26, Buffer = Frame, Size = FrameVectors * 16 },
            new() { Binding = 27, TextureView = maps?.Compressed is { } compressed ? Layers(compressed) : none },
            new() { Binding = 28, TextureView = maps?.Plain is { } plain ? Layers(plain) : none },
            maps?.Records is { } records ? new() { Binding = 29, Buffer = records, Size = maps.RecordsSize }
                : new() { Binding = 29, Buffer = noRecords ??= renderer.Device.CreateBuffer(new BufferDescriptor
                    { Size = WitnessLightmaps.RecordBytes, Usage = BufferUsage.Storage | BufferUsage.CopyDst }), Size = WitnessLightmaps.RecordBytes },
            new() { Binding = 30, TextureView = shown?.ColourMap ?? (noColours ??= Create(new Extent3D(1, 1, 1), TextureDimension.D2)).CreateView() },
            new() { Binding = 31, TextureView = shown?.Probe ?? Cube(noCube ??= Create(new Extent3D(1, 1, 6), TextureDimension.D2)) },
        ];
    }

    private Texture Create(Extent3D size, TextureDimension dimension) => renderer.Device.CreateTexture(new TextureDescriptor
    {
        Usage = TextureUsage.TextureBinding | TextureUsage.CopyDst,
        Dimension = dimension,
        Size = size,
        Format = TextureFormat.RGBA8Unorm,
        MipLevelCount = 1,
        SampleCount = 1,
    });

    private static TextureView Layers(Texture texture) => texture.CreateView(new TextureViewDescriptor
    {
        Format = texture.GetFormat(),
        Dimension = TextureViewDimension.D2Array,
        MipLevelCount = 1,
        ArrayLayerCount = texture.GetDepthOrArrayLayers(),
        Aspect = TextureAspect.All,
    });

    internal static TextureView Cube(Texture texture) => texture.CreateView(new TextureViewDescriptor
    {
        Format = texture.GetFormat(),
        Dimension = TextureViewDimension.Cube,
        MipLevelCount = texture.GetMipLevelCount(),
        ArrayLayerCount = 6,
        Aspect = TextureAspect.All,
    });

    internal override string ToneMapModule => "witness/tonemap";

    internal override string ExposureModule => "witness/exposure";

    internal override bool PostShown => renderer.ShownPasses is WitnessWorldPasses;

    internal override IEnumerable<BindGroupLayoutEntry> ToneMapLayoutEntries { get; } = [Sampled(4, TextureViewDimension.D3, ShaderStage.Fragment)];

    internal override IEnumerable<BindGroupEntry> ToneMapGroupEntries() => [new() { Binding = 4, TextureView = Table }];

    // The game's default table, which leaves every colour as it is but for the rounding: made here, as the tone map's group
    // is made before a world is read.
    private TextureView Table
    {
        get
        {
            if (noTable is null)
            {
                const int Size = 32;
                noTable = Create(new Extent3D(Size, Size, Size), TextureDimension.D3);
                var pixels = new byte[Size * Size * Size * 4];
                for (int i = 0; i < Size * Size * Size; i++)
                    (pixels[4 * i], pixels[4 * i + 1], pixels[4 * i + 2], pixels[4 * i + 3]) =
                        (Level(i % Size), Level(i / Size % Size), Level(i / Size / Size), 255);
                renderer.Queue.WriteTexture(new TexelCopyTextureInfo { Texture = noTable, Aspect = TextureAspect.All }, (ReadOnlySpan<byte>)pixels,
                    new TexelCopyBufferLayout { BytesPerRow = Size * 4, RowsPerImage = Size }, new Extent3D(Size, Size, Size));
                static byte Level(int step) => (byte)MathF.Round(step * 255f / (Size - 1));
            }
            return noTable.CreateView();
        }
    }

    public override void Dispose()
    {
        frame?.Destroy();
        noRecords?.Destroy();
        noLightmaps?.Destroy();
        noColours?.Destroy();
        noCube?.Destroy();
        noTable?.Destroy();
    }
}
