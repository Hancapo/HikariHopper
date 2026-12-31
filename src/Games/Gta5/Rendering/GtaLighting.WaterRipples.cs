using HikariHopper.Gpu;
using Buffer = HikariHopper.Gpu.Buffer;
using Texture = HikariHopper.Gpu.Texture;
using HikariHopper.Rendering;

namespace HikariHopper.Games.Gta5.Rendering;

// GTA V's water ripples, simulated every frame on the GPU as the game simulates them (Gta5/water_ripples.hlsl): two
// 256 by 256 fields of height and velocity, one read while the other is written, and the bump all its water reads
// (light group, binding 14), with its mips, made from the field as it's stepped on. They start level and still, and
// are stepped on by the renderer's clock, its step times the weather's RippleSpeed, with a new random push each frame.
internal sealed partial class GtaLighting
{
    private const int RippleSide = 256, RippleMips = 5;
    // Heights and velocities in full floats, as the game's 16-bit fields keep a fine enough step; read texel by texel.
    // The longest step the ripples take, in seconds.
    internal const double RippleStepMax = 1 / 30.0;

    private const TextureFormat RippleStateFormat = TextureFormat.RG32Float, RippleBumpFormat = TextureFormat.RG16Float;
    private readonly Texture?[] waterRippleState = new Texture?[2];
    // Each state's view as the pass's target, made once rather than every frame.
    private readonly TextureView?[] waterRippleTargets = new TextureView?[2];
    private Texture? waterRippleBump;
    private TextureView? waterRippleBumpView;
    private TextureView[] waterRippleBumpMips = [];
    private Buffer? waterRippleUniforms;
    private BindGroupLayout? waterRippleLayout, waterRippleMipLayout;
    private RenderPipeline? waterRipplePipeline, waterRippleMipPipeline;
    // Each field's group, read while the other is written; the mips' groups, each reading the one above.
    private BindGroup[]? waterRippleGroups;
    private BindGroup[] waterRippleMipGroups = [];
    private Sampler? waterRippleWrap;
    private int waterRippleCurrent;
    private double waterRippleClock = double.NaN;
    private readonly Random waterRippleRandom = new();
    private readonly float[] waterRippleValues = new float[12];

    /// <summary>The ripples' bump, for tests; null before the light groups are made.</summary>
    internal Texture? WaterRippleBump => waterRippleBump;

    /// <summary>The ripples' bump, every mip, for the water to read; made, level, before the first step.</summary>
    private TextureView WaterRippleView()
    {
        if (waterRippleBumpView is not null)
            return waterRippleBumpView;
        Texture Field(TextureFormat format, uint mips) => device.CreateTexture(new TextureDescriptor
        {
            Usage = TextureUsage.RenderAttachment | TextureUsage.TextureBinding,
            Dimension = TextureDimension.D2,
            Size = new Extent3D(RippleSide, RippleSide, 1),
            Format = format,
            MipLevelCount = mips,
            SampleCount = 1,
        });
        waterRippleState[0] = Field(RippleStateFormat, 1);
        waterRippleState[1] = Field(RippleStateFormat, 1);
        waterRippleBump = Field(RippleBumpFormat, RippleMips);
        waterRippleBumpView = waterRippleBump.CreateView();
        waterRippleBumpMips = [.. Enumerable.Range(0, RippleMips).Select(mip => waterRippleBump.CreateView(new TextureViewDescriptor
        {
            Format = RippleBumpFormat,
            Dimension = TextureViewDimension.D2,
            BaseMipLevel = (uint)mip,
            MipLevelCount = 1,
            BaseArrayLayer = 0,
            ArrayLayerCount = 1,
            Aspect = TextureAspect.All,
        }))];
        // Level and still: every height and velocity a half, and the bump flat.
        CommandEncoder encoder = device.CreateCommandEncoder();
        foreach (TextureView view in new[] { waterRippleState[0]!.CreateView(), waterRippleState[1]!.CreateView() }.Concat(waterRippleBumpMips))
        {
            RenderPassEncoder clear = encoder.BeginRenderPass(new RenderPassDescriptor
            {
                ColorAttachments = [new RenderPassColorAttachment { View = view, LoadOp = LoadOp.Clear, StoreOp = StoreOp.Store, ClearValue = new Color(.5, .5, 0, 0) }],
            });
            clear.End();
        }
        queue.Submit(encoder.Finish());
        return waterRippleBumpView;
    }

    private void DestroyWaterRipples()
    {
        foreach (Texture? field in waterRippleState)
            field?.Destroy();
        waterRippleBump?.Destroy();
        waterRippleState[0] = waterRippleState[1] = waterRippleBump = null;
        waterRippleTargets[0] = waterRippleTargets[1] = null;
        waterRippleBumpView = null;
        waterRippleBumpMips = [];
        waterRippleGroups = null;
        waterRippleMipGroups = [];
    }

    private void CreateWaterRipplePipelines()
    {
        if (waterRipplePipeline is not null)
            return;
        waterRippleLayout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor
        {
            Entries =
            [
                new BindGroupLayoutEntry
                {
                    Binding = 0,
                    Visibility = ShaderStage.Fragment,
                    Buffer = new BufferBindingLayout { Type = BufferBindingType.Uniform, MinBindingSize = 48 },
                },
                new BindGroupLayoutEntry
                {
                    Binding = 1,
                    Visibility = ShaderStage.Fragment,
                    Texture = new TextureBindingLayout { SampleType = TextureSampleType.UnfilterableFloat, ViewDimension = TextureViewDimension.D2 },
                },
                new BindGroupLayoutEntry
                {
                    Binding = 2,
                    Visibility = ShaderStage.Fragment,
                    Texture = new TextureBindingLayout { SampleType = TextureSampleType.Float, ViewDimension = TextureViewDimension.D2 },
                },
                new BindGroupLayoutEntry { Binding = 3, Visibility = ShaderStage.Fragment, Sampler = new SamplerBindingLayout { Type = SamplerBindingType.Filtering } },
            ],
        });
        waterRippleMipLayout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor
        {
            Entries =
            [
                new BindGroupLayoutEntry
                {
                    Binding = 0,
                    Visibility = ShaderStage.Fragment,
                    Texture = new TextureBindingLayout { SampleType = TextureSampleType.Float, ViewDimension = TextureViewDimension.D2 },
                },
            ],
        });
        ShaderModule ripples = device.CreateShaderModule("gta5/water-ripples");
        waterRipplePipeline = device.CreateRenderPipelineSync(new RenderPipelineDescriptor
        {
            Layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = [waterRippleLayout] }),
            Vertex = new VertexState { Module = ripples, EntryPoint = "vs_water_ripples" },
            Primitive = new PrimitiveState { Topology = PrimitiveTopology.TriangleList },
            Fragment = new FragmentState
            {
                Module = ripples,
                EntryPoint = "fs_water_ripples",
                Targets = new[]
                {
                    new ColorTargetState { Format = RippleStateFormat, WriteMask = ColorWriteMask.All },
                    new ColorTargetState { Format = RippleBumpFormat, WriteMask = ColorWriteMask.All },
                },
            },
        });
        ShaderModule mip = device.CreateShaderModule("gta5/water-ripple-mip");
        waterRippleMipPipeline = device.CreateRenderPipelineSync(new RenderPipelineDescriptor
        {
            Layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = [waterRippleMipLayout] }),
            Vertex = new VertexState { Module = mip, EntryPoint = "vs_water_ripple_mip" },
            Primitive = new PrimitiveState { Topology = PrimitiveTopology.TriangleList },
            Fragment = new FragmentState
            {
                Module = mip,
                EntryPoint = "fs_water_ripple_mip",
                Targets = new[] { new ColorTargetState { Format = RippleBumpFormat, WriteMask = ColorWriteMask.All } },
            },
        });
        waterRippleUniforms = device.CreateBuffer(new BufferDescriptor { Size = 48, Usage = BufferUsage.Uniform | BufferUsage.CopyDst });
        waterRippleWrap = device.CreateSampler(new SamplerDescriptor
        {
            AddressModeU = AddressMode.Repeat,
            AddressModeV = AddressMode.Repeat,
            AddressModeW = AddressMode.Repeat,
            MagFilter = FilterMode.Linear,
            MinFilter = FilterMode.Linear,
            MipmapFilter = MipmapFilterMode.Nearest,
            LodMinClamp = 0,
            LodMaxClamp = 0,
            MaxAnisotropy = 1,
        });
    }

    /// <summary>The ripples stepped on by the time since the last frame, with the GTA V sky's noise and weather.</summary>
    internal void DrawWaterRipples(CommandEncoder encoder)
    {
        if (Gta?.WorldSky is not { } sky)
            return;
        WaterRippleView();
        CreateWaterRipplePipelines();
        // The game's step, a long frame counting for no more than a slow one: a step of a tenth of a second pushes the field
        // so hard that the sea is white with it, and at a high frame rate it takes minutes to settle.
        double now = renderer.SceneTime.TotalSeconds;
        float step = double.IsNaN(waterRippleClock) ? 0 : (float)Math.Clamp(now - waterRippleClock, 0, RippleStepMax);
        waterRippleClock = now;
        // WaterBumpParams: the game's defaults, then the weather's velocity transfer and push, the time, and the step
        // times its speed; and a new random offset into the noise.
        float[] values = waterRippleValues;
        (values[0], values[1], values[2], values[3]) = (1, .18f, .01f, 1);
        (values[4], values[5], values[6], values[7]) = (sky.Ripples.VelocityTransfer, sky.Ripples.Disturb, (float)now, step * sky.Ripples.Speed);
        (values[8], values[9]) = (waterRippleRandom.NextSingle(), waterRippleRandom.NextSingle());
        queue.WriteBuffer(waterRippleUniforms!, 0, (ReadOnlySpan<float>)values);
        if (waterRippleGroups is null)
        {
            BindGroup Reading(Texture field) => device.CreateBindGroup(new BindGroupDescriptor
            {
                Layout = waterRippleLayout!,
                Entries =
                [
                    new BindGroupEntry { Binding = 0, Buffer = waterRippleUniforms!, Size = 48 },
                    new BindGroupEntry { Binding = 1, TextureView = field.CreateView() },
                    new BindGroupEntry { Binding = 2, TextureView = sky.WaterNoise },
                    new BindGroupEntry { Binding = 3, Sampler = waterRippleWrap! },
                ],
            });
            waterRippleGroups = [Reading(waterRippleState[0]!), Reading(waterRippleState[1]!)];
            waterRippleMipGroups = [.. Enumerable.Range(0, RippleMips - 1).Select(mip => device.CreateBindGroup(new BindGroupDescriptor
            {
                Layout = waterRippleMipLayout!,
                Entries = [new BindGroupEntry { Binding = 0, TextureView = waterRippleBumpMips[mip] }],
            }))];
        }
        int read = waterRippleCurrent, written = 1 - read;
        RenderPassEncoder pass = encoder.BeginRenderPass(new RenderPassDescriptor
        {
            ColorAttachments =
            [
                new RenderPassColorAttachment { View = waterRippleTargets[written] ??= waterRippleState[written]!.CreateView(), LoadOp = LoadOp.Clear, StoreOp = StoreOp.Store },
                new RenderPassColorAttachment { View = waterRippleBumpMips[0], LoadOp = LoadOp.Clear, StoreOp = StoreOp.Store },
            ],
        });
        pass.SetPipeline(waterRipplePipeline!);
        pass.SetBindGroup(0, waterRippleGroups[read]);
        pass.Draw(3);
        pass.End();
        waterRippleCurrent = written;
        for (int mip = 1; mip < RippleMips; mip++)
        {
            RenderPassEncoder down = encoder.BeginRenderPass(new RenderPassDescriptor
            {
                ColorAttachments = [new RenderPassColorAttachment { View = waterRippleBumpMips[mip], LoadOp = LoadOp.Clear, StoreOp = StoreOp.Store }],
            });
            down.SetPipeline(waterRippleMipPipeline!);
            down.SetBindGroup(0, waterRippleMipGroups[mip - 1]);
            down.Draw(3);
            down.End();
        }
    }
}
