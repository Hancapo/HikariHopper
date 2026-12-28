using System.Numerics;
using HikariHopper.Gpu;
using HikariHopper.Rendering.World;
using HikariHopper.Textures;
using Buffer = HikariHopper.Gpu.Buffer;
using HikariHopper.Rendering;

namespace HikariHopper.Games.Rdr2.Rendering;

/// <summary>
/// Red Dead Redemption 2's sky behind its world (Rdr2/sky_tables.hlsl, Rdr2/sky.hlsl): the game's precomputed
/// atmosphere, its tables built on the GPU as its sky system builds them (the transmittance, the single scattering, then
/// each later order gathered, marched and added in) whenever the air they're made for changes, then the game's dome drawn
/// from them first in the world's HDR pass, with the sun's and the moon's scattering, the stars, the air glow and the
/// discs, after which the sky covers the frame; and its aerial perspective and height fog over the world
/// (Rdr2/aerial.hlsl), once its solid surfaces and water are drawn. The world is exposed and tone-mapped as the game does,
/// in its own units.
/// </summary>
internal sealed class Rdr2WorldPasses : WorldPasses
{
    /// <summary>
    /// The size of the sky's light on the world (Rdr2Lighting.Block), which the exposure reads its cube from: the key
    /// light's illuminance, the ambient cube's six faces, and the light round the key light.
    /// </summary>
    internal const int SkyLightBytes = 8 * 16;

    // With what else is worked out with it: the light the fog and the clouds take.
    private const int SkyLightAllBytes = 10 * 16;

    private const TextureFormat TableFormat = TextureFormat.RGBA16Float;

    // The tables' sizes: the transmittance's, the scattering's (8 cosines to the sun of 32 sun heights, 64 view cosines,
    // 32 heights) and the gathered light's.
    private static readonly Extent3D TransmittanceSize = new(128, 32, 1), ScatteringSize = new(256, 64, 32), GatherSize = new(32, 32, 32);

    // The aerial perspective's grid: 32 by 32 over the frame, 32 slices out to its far clip.
    private static readonly Extent3D AerialSize = new(32, 32, 32);

    // The height fog's: 128 by 72 over the frame, 64 slices out to the far clip.
    private static readonly Extent3D FogSize = new(128, 72, 64);

    // Which of the gathered light's sums the last order was added into, as the orders are always as many.
    private const int GatheredSum = (Rdr2Sky.Orders - 2) % 2;

    private readonly ViewportRenderer renderer;
    private readonly Device device;
    private readonly Queue queue;

    // The tables, the totals' two (added into in turn), the gathered light's sums, the aerial perspective's and the fog's
    // grids; the dome's mesh, its textures and its constants; and the sky's light on the world.
    private readonly HikariHopper.Gpu.Texture transmittance, delta, gathered;
    private readonly HikariHopper.Gpu.Texture[] totals, gatheredSums, aerial, textures;
    private readonly Buffer tables, dome, vertices, indices, light;
    private readonly uint indexCount;
    private readonly BindGroup[] passes, domes, gatheredAdds;
    private readonly BindGroup aerialOut;
    private readonly TextureView[] aerialViews;

    private BindGroupLayout transmittanceLayout = null!, singleLayout = null!, gatherLayout = null!, orderLayout = null!, accumulateLayout = null!,
        domeLayout = null!;
    private ComputePipeline transmittancePipeline = null!, singlePipeline = null!, gatherPipeline = null!, orderPipeline = null!,
        accumulatePipeline = null!;
    private RenderPipeline domePipeline = null!;
    private ComputePipeline skyLightPipeline = null!, aerialPipeline = null!, fogPipeline = null!;
    private BindGroupLayout nothingLayout = null!, aerialOutLayout = null!, aerialApplyLayout = null!, fogLightLayout = null!;
    private BindGroup nothing = null!;
    private BindGroup? aerialApply, fogLight;
    // The shadow map the fog's light group reads, made again only when the map is (its resolution).
    private TextureView? fogShadow;
    private RenderPipeline aerialTransmittancePipeline = null!, aerialInscatterPipeline = null!;
    // The depth the aerial perspective's apply group reads, made again only when the depth is (a resize).
    private TextureView? aerialDepth;
    private readonly Sampler sampler, wrap;
    private readonly Vector4[] values = new Vector4[Rdr2Sky.Vectors], built = new Vector4[Rdr2Sky.Vectors];
    private bool tablesBuilt;
    // The air last frame asked for, and when the tables were last built: while the hour moves (the timecycle's air
    // changes between every two keyframes) they're built at most every TablesInterval, and for the air the hour settles
    // on once it stops.
    private readonly Vector4[] wanted = new Vector4[Rdr2Sky.Vectors];
    private readonly System.Diagnostics.Stopwatch sinceBuilt = new();
    // Which of the totals the last order was added into, which the dome reads.
    private int total;
    private bool disposed;

    /// <summary>The light its world takes from around it; none without the game's maps of its ground.</summary>
    internal Rdr2AmbientMap? Ambient { get; }

    /// <summary>The clouds over its world; none without the files they're drawn from.</summary>
    internal Rdr2CloudPasses? Clouds { get; }

    /// <summary>The sky shown.</summary>
    internal Rdr2Sky Sky { get; }

    internal override bool HasSky => true;

    /// <summary>The sun until it's well under the horizon, then the moon, as the game lights its world.</summary>
    internal override KeyLight? KeyAt(float hours, SkyPath? path) =>
        Sky.KeyFrom(DayCycle.SunDirection(hours, path), DayCycle.MoonDirection(hours, path)).Light;

    /// <summary>The least time between two builds of the sky's tables while the hour keeps moving (longer in tests).</summary>
    internal TimeSpan TablesInterval { get; set; } = TimeSpan.FromSeconds(.25);

    /// <summary>How many times the sky's tables have been built; for tests.</summary>
    internal int Builds { get; private set; }

    /// <summary>How the world is exposed and tone-mapped at the hour shown, as the game does, in its own units.</summary>
    internal Rdr2Exposure Exposure => Sky.Exposure(renderer.Hours);

    /// <summary>Shows this sky behind an RDR2 world on this renderer, its GPU side made now.</summary>
    internal Rdr2WorldPasses(ViewportRenderer renderer, Rdr2Sky sky, Rdr2AmbientFiles? ground = null)
    {
        this.renderer = renderer;
        Sky = sky;
        device = renderer.Device;
        queue = renderer.Queue;
        CreatePipelines();
        sampler = device.CreateSampler(new SamplerDescriptor
        {
            AddressModeU = AddressMode.ClampToEdge,
            AddressModeV = AddressMode.ClampToEdge,
            AddressModeW = AddressMode.ClampToEdge,
            MagFilter = FilterMode.Linear,
            MinFilter = FilterMode.Linear,
            MipmapFilter = MipmapFilterMode.Nearest,
            LodMinClamp = 0,
            LodMaxClamp = 1,
            MaxAnisotropy = 1,
        });
        wrap = device.CreateSampler(new SamplerDescriptor
        {
            AddressModeU = AddressMode.Repeat,
            AddressModeV = AddressMode.Repeat,
            AddressModeW = AddressMode.Repeat,
            MagFilter = FilterMode.Linear,
            MinFilter = FilterMode.Linear,
            MipmapFilter = MipmapFilterMode.Linear,
            LodMinClamp = 0,
            LodMaxClamp = 32,
            MaxAnisotropy = 1,
        });
        HikariHopper.Gpu.Texture Table(Extent3D size, TextureUsage extra = TextureUsage.None) => device.CreateTexture(new TextureDescriptor
        {
            Usage = TextureUsage.StorageBinding | TextureUsage.TextureBinding | extra,
            Dimension = size.DepthOrArrayLayers > 1 ? TextureDimension.D3 : TextureDimension.D2,
            Size = size,
            Format = TableFormat,
            MipLevelCount = 1,
            SampleCount = 1,
        });
        transmittance = Table(TransmittanceSize);
        delta = Table(ScatteringSize, TextureUsage.CopySrc);
        gathered = Table(GatherSize, TextureUsage.CopySrc);
        gatheredSums = [Table(GatherSize, TextureUsage.CopyDst), Table(GatherSize, TextureUsage.CopyDst)];
        aerial = [Table(AerialSize), Table(AerialSize), Table(FogSize), Table(FogSize)];
        totals = [Table(ScatteringSize, TextureUsage.CopyDst), Table(ScatteringSize, TextureUsage.CopyDst)];
        tables = device.CreateBuffer(new BufferDescriptor { Size = Rdr2Sky.TableBytes, Usage = BufferUsage.Uniform | BufferUsage.CopyDst });
        dome = device.CreateBuffer(new BufferDescriptor { Size = Rdr2Sky.Bytes, Usage = BufferUsage.Uniform | BufferUsage.CopyDst });
        TextureView transmittanceView = transmittance.CreateView(), deltaView = delta.CreateView(), gatheredView = gathered.CreateView();
        TextureView[] totalViews = [totals[0].CreateView(), totals[1].CreateView()];
        TextureView[] sumViews = [gatheredSums[0].CreateView(), gatheredSums[1].CreateView()];
        aerialViews = [.. aerial.Select(texture => texture.CreateView())];
        BindGroup Group(BindGroupLayout layout, params BindGroupEntry[] entries) =>
            device.CreateBindGroup(new BindGroupDescriptor { Layout = layout, Entries = entries });
        BindGroupEntry Uniform(Buffer buffer, ulong size = Rdr2Sky.TableBytes) => new() { Binding = 0, Buffer = buffer, Size = size };
        BindGroupEntry Sampling() => new() { Binding = 1, Sampler = sampler };
        static BindGroupEntry View(uint binding, TextureView view) => new() { Binding = binding, TextureView = view };
        passes =
        [
            Group(transmittanceLayout, Uniform(tables), View(5, transmittanceView)),
            Group(singleLayout, Uniform(tables), Sampling(), View(2, transmittanceView), View(6, deltaView)),
            Group(gatherLayout, Uniform(tables), Sampling(), View(3, deltaView), View(6, gatheredView)),
            Group(orderLayout, Uniform(tables), Sampling(), View(3, gatheredView), View(6, deltaView)),
            // Each order added from one total into the other.
            Group(accumulateLayout, Uniform(tables), View(3, totalViews[0]), View(4, deltaView), View(6, totalViews[1])),
            Group(accumulateLayout, Uniform(tables), View(3, totalViews[1]), View(4, deltaView), View(6, totalViews[0])),
        ];
        // Each order's gathered light added from one sum into the other.
        gatheredAdds =
        [
            Group(accumulateLayout, Uniform(tables), View(3, sumViews[0]), View(4, gatheredView), View(6, sumViews[1])),
            Group(accumulateLayout, Uniform(tables), View(3, sumViews[1]), View(4, gatheredView), View(6, sumViews[0])),
        ];
        aerialOut = Group(aerialOutLayout, View(0, aerialViews[0]), View(1, aerialViews[1]), View(2, aerialViews[2]), View(3, aerialViews[3]));
        // The game's dome and its textures, or a sphere where its files haven't them, with nothing on it.
        Rdr2SkyDome shape = sky.Dome ?? Rdr2SkyDome.Sphere();
        var owned = new List<HikariHopper.Gpu.Texture>();
        TextureView Own(DictionaryTexture? source)
        {
            if (source is null || renderer.CreateTexture(source) is not var (texture, block))
                return renderer.Clear;
            for (int level = 0; level < source.MipCount; level++)
                renderer.WriteLevel(source, texture, block, level);
            owned.Add(texture);
            return texture.CreateView();
        }
        TextureView stars = Own(shape.Stars), airGlow = Own(shape.AirGlow), moon = Own(shape.Moon);
        textures = [.. owned];
        vertices = renderer.Upload((ReadOnlySpan<float>)shape.Vertices, sizeof(float));
        indices = renderer.Upload((ReadOnlySpan<uint>)shape.Indices, sizeof(uint), BufferUsage.Index);
        indexCount = (uint)shape.Indices.Length;
        light = device.CreateBuffer(new BufferDescriptor { Size = SkyLightAllBytes, Usage = BufferUsage.Storage | BufferUsage.CopySrc });
        BindGroup Dome(TextureView total) => Group(domeLayout, Uniform(dome, Rdr2Sky.Bytes), Sampling(), View(2, transmittanceView),
            View(3, total), new BindGroupEntry { Binding = 4, Sampler = wrap }, View(5, stars), View(6, airGlow), View(7, moon),
            new BindGroupEntry { Binding = 8, Buffer = light, Size = SkyLightAllBytes }, View(9, sumViews[GatheredSum]));
        domes = [Dome(totalViews[0]), Dome(totalViews[1])];
        Ambient = ground is null ? null : new Rdr2AmbientMap(renderer, ground, nothingLayout, domeLayout);
        Clouds = sky.Clouds is null ? null
            : new Rdr2CloudPasses(renderer, sky.Clouds, nothingLayout, nothing, domeLayout, aerialViews[0], aerialViews[1], Ambient?.CloudsRound);
    }

    /// <summary>
    /// The sky's light on the world as last worked out (the key (the key light's illuminance, the ambient cube's faces, then the light round it, what the fog takes of the key light and of that), read
    /// back, for tests.
    /// </summary>
    internal Vector4[] ReadSkyLight()
    {
        Buffer readback = device.CreateBuffer(new BufferDescriptor { Size = SkyLightAllBytes, Usage = BufferUsage.CopyDst | BufferUsage.MapRead });
        CommandEncoder encoder = device.CreateCommandEncoder();
        encoder.CopyBufferToBuffer(light, 0, readback, 0, SkyLightAllBytes);
        queue.Submit(encoder.Finish());
        readback.MapSync(MapMode.Read);
        Vector4[] read = readback.GetConstMappedRange<Vector4[], Vector4>(0, SkyLightAllBytes / 16, span => span.ToArray());
        readback.Unmap();
        readback.Destroy();
        return read;
    }

    private void CreatePipelines()
    {
        GpuDevice gpu = renderer.GpuDevice;
        static BindGroupLayoutEntry Constants(uint binding, ShaderStage stage, ulong size = Rdr2Sky.TableBytes) => new()
        {
            Binding = binding,
            Visibility = stage,
            Buffer = new BufferBindingLayout { Type = BufferBindingType.Uniform, MinBindingSize = size },
        };
        static BindGroupLayoutEntry Filtering(uint binding, ShaderStage stage) =>
            new() { Binding = binding, Visibility = stage, Sampler = new SamplerBindingLayout { Type = SamplerBindingType.Filtering } };
        static BindGroupLayoutEntry Table(uint binding, TextureViewDimension dimension, ShaderStage stage) => new()
        {
            Binding = binding,
            Visibility = stage,
            Texture = new TextureBindingLayout { SampleType = TextureSampleType.Float, ViewDimension = dimension },
        };
        static BindGroupLayoutEntry Output(uint binding, TextureViewDimension dimension) => new()
        {
            Binding = binding,
            Visibility = ShaderStage.Compute,
            StorageTexture = new StorageTextureBindingLayout { Access = StorageTextureAccess.WriteOnly, Format = TableFormat, ViewDimension = dimension },
        };
        const ShaderStage Compute = ShaderStage.Compute;
        BindGroupLayout Layout(params BindGroupLayoutEntry[] entries) => device.CreateBindGroupLayout(new BindGroupLayoutDescriptor { Entries = entries });
        transmittanceLayout = Layout(Constants(0, Compute), Output(5, TextureViewDimension.D2));
        singleLayout = Layout(Constants(0, Compute), Filtering(1, Compute), Table(2, TextureViewDimension.D2, Compute), Output(6, TextureViewDimension.D3));
        gatherLayout = Layout(Constants(0, Compute), Filtering(1, Compute), Table(3, TextureViewDimension.D3, Compute), Output(6, TextureViewDimension.D3));
        orderLayout = gatherLayout;
        accumulateLayout = Layout(Constants(0, Compute), Table(3, TextureViewDimension.D3, Compute), Table(4, TextureViewDimension.D3, Compute),
            Output(6, TextureViewDimension.D3));
        // The dome's, which its light's pass reads too.
        const ShaderStage Fragment = ShaderStage.Fragment | ShaderStage.Compute;
        domeLayout = Layout(Constants(0, ShaderStage.Vertex | Fragment, Rdr2Sky.Bytes), Filtering(1, Fragment), Table(2, TextureViewDimension.D2, Fragment),
            Table(3, TextureViewDimension.D3, Fragment), Filtering(4, Fragment), Table(5, TextureViewDimension.D2, Fragment),
            Table(6, TextureViewDimension.D2, Fragment), Table(7, TextureViewDimension.D2, Fragment), new BindGroupLayoutEntry
            {
                Binding = 8,
                Visibility = ShaderStage.Compute,
                Buffer = new BufferBindingLayout { Type = BufferBindingType.Storage, MinBindingSize = SkyLightAllBytes },
            }, Table(9, TextureViewDimension.D3, Fragment));
        aerialOutLayout = Layout(Output(0, TextureViewDimension.D3), Output(1, TextureViewDimension.D3), Output(2, TextureViewDimension.D3),
            Output(3, TextureViewDimension.D3));
        aerialApplyLayout = Layout(Constants(0, ShaderStage.Fragment, Rdr2Sky.Bytes), Filtering(1, ShaderStage.Fragment), new BindGroupLayoutEntry
        {
            Binding = 10,
            Visibility = ShaderStage.Fragment,
            Texture = new TextureBindingLayout { SampleType = TextureSampleType.Depth, ViewDimension = TextureViewDimension.D2 },
        }, Table(11, TextureViewDimension.D3, ShaderStage.Fragment), Table(12, TextureViewDimension.D3, ShaderStage.Fragment),
            Table(13, TextureViewDimension.D3, ShaderStage.Fragment), Table(14, TextureViewDimension.D3, ShaderStage.Fragment),
            // The sky's light, whose ambient the far haze takes in.
            new BindGroupLayoutEntry
            {
                Binding = 8,
                Visibility = ShaderStage.Fragment,
                Buffer = new BufferBindingLayout { Type = BufferBindingType.Storage, MinBindingSize = SkyLightAllBytes },
            });
        nothingLayout = Layout();
        // The world's light and its shadow, for the fog's sunbeams.
        fogLightLayout = Layout([Constants(0, Compute, ViewportRenderer.LightBytes), new BindGroupLayoutEntry
        {
            Binding = 1,
            Visibility = Compute,
            Texture = new TextureBindingLayout { SampleType = TextureSampleType.Depth, ViewDimension = TextureViewDimension.D2Array },
        }, new BindGroupLayoutEntry { Binding = 2, Visibility = Compute, Sampler = new SamplerBindingLayout { Type = SamplerBindingType.Comparison } },
            // And what the ground sends it, with how open each place is.
            .. Rdr2Lighting.AmbientLayout(Compute)]);
        nothing = device.CreateBindGroup(new BindGroupDescriptor { Layout = nothingLayout, Entries = [] });

        Lazy<ShaderModule> tableModule = new(() => device.CreateShaderModule("rdr2/sky-tables"));
        ComputePipeline Pass(string entry, BindGroupLayout layout) => gpu.Compute($"rdr2-sky/{entry}", () => device.CreateComputePipelineSync(new ComputePipelineDescriptor
        {
            Layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = [layout] }),
            Compute = new ComputeState { Module = tableModule.Value, EntryPoint = entry },
        }));
        transmittancePipeline = Pass("cs_transmittance", transmittanceLayout);
        singlePipeline = Pass("cs_single_scatter", singleLayout);
        gatherPipeline = Pass("cs_gather_light", gatherLayout);
        orderPipeline = Pass("cs_scattering_order", orderLayout);
        accumulatePipeline = Pass("cs_accumulate", accumulateLayout);
        Lazy<ShaderModule> domeModule = new(() => device.CreateShaderModule("rdr2/sky"));
        skyLightPipeline = gpu.Compute("rdr2-sky/light", () => device.CreateComputePipelineSync(new ComputePipelineDescriptor
        {
            Layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = [nothingLayout, domeLayout] }),
            Compute = new ComputeState { Module = domeModule.Value, EntryPoint = "cs_rdr2_sky_light" },
        }));
        Lazy<ShaderModule> aerialModule = new(() => device.CreateShaderModule("rdr2/aerial"));
        aerialPipeline = gpu.Compute("rdr2-sky/aerial", () => device.CreateComputePipelineSync(new ComputePipelineDescriptor
        {
            Layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor
            {
                BindGroupLayouts = [nothingLayout, domeLayout, nothingLayout, aerialOutLayout],
            }),
            Compute = new ComputeState { Module = aerialModule.Value, EntryPoint = "cs_rdr2_aerial" },
        }));
        fogPipeline = gpu.Compute("rdr2-sky/fog", () => device.CreateComputePipelineSync(new ComputePipelineDescriptor
        {
            Layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor
            {
                BindGroupLayouts = [nothingLayout, domeLayout, fogLightLayout, aerialOutLayout],
            }),
            Compute = new ComputeState { Module = aerialModule.Value, EntryPoint = "cs_rdr2_fog" },
        }));
        BindGroupLayout sceneLayout = renderer.SceneLayout;
        // The frame times the transmittance, then plus the light scattered in; colour alone, the sky's cover kept.
        RenderPipeline Apply(string entry, BlendState blend) => gpu.Pipeline($"rdr2-sky/{entry}", () => device.CreateRenderPipelineSync(new RenderPipelineDescriptor
        {
            Layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = [sceneLayout, aerialApplyLayout] }),
            Vertex = new VertexState { Module = aerialModule.Value, EntryPoint = "vs_rdr2_aerial" },
            Primitive = new PrimitiveState { Topology = PrimitiveTopology.TriangleList, CullMode = CullMode.None },
            Fragment = new FragmentState
            {
                Module = aerialModule.Value,
                EntryPoint = entry,
                Targets = ViewportRenderer.HdrTargets(new ColorTargetState
                {
                    Format = ViewportRenderer.HdrFormat,
                    Blend = blend,
                    WriteMask = ColorWriteMask.Red | ColorWriteMask.Green | ColorWriteMask.Blue,
                }),
            },
            DepthStencil = new DepthStencilState
            {
                Format = ViewportRenderer.DepthFormat,
                DepthWriteEnabled = OptionalBool.False,
                DepthCompare = CompareFunction.Always,
            },
        }));
        static BlendState Blend(BlendFactor source, BlendFactor destination) => new()
        {
            Color = new BlendComponent { Operation = BlendOperation.Add, SrcFactor = source, DstFactor = destination },
            Alpha = new BlendComponent { Operation = BlendOperation.Add, SrcFactor = BlendFactor.Zero, DstFactor = BlendFactor.One },
        };
        aerialTransmittancePipeline = Apply("fs_rdr2_aerial_transmittance", Blend(BlendFactor.Zero, BlendFactor.Src));
        aerialInscatterPipeline = Apply("fs_rdr2_aerial_inscatter", Blend(BlendFactor.One, BlendFactor.One));
        domePipeline = gpu.Pipeline("rdr2-sky/dome", () => device.CreateRenderPipelineSync(new RenderPipelineDescriptor
        {
            Layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = [sceneLayout, domeLayout] }),
            Vertex = new VertexState
            {
                Module = domeModule.Value,
                EntryPoint = "vs_rdr2_sky",
                Buffers =
                [
                    new VertexBufferLayout
                    {
                        ArrayStride = Rdr2SkyDome.Stride,
                        Attributes = new[]
                        {
                            new VertexAttribute { ShaderLocation = 0, Offset = 0, Format = VertexFormat.Float32x3 },
                            new VertexAttribute { ShaderLocation = 1, Offset = 12, Format = VertexFormat.Float32x2 },
                        },
                    },
                ],
            },
            Primitive = new PrimitiveState { Topology = PrimitiveTopology.TriangleList, CullMode = CullMode.None },
            Fragment = new FragmentState
            {
                Module = domeModule.Value,
                EntryPoint = "fs_rdr2_sky",
                Targets = ViewportRenderer.HdrTargets(new ColorTargetState { Format = ViewportRenderer.HdrFormat, WriteMask = ColorWriteMask.All }),
            },
            // At the far plane, behind whatever the world draws over it.
            DepthStencil = new DepthStencilState
            {
                Format = ViewportRenderer.DepthFormat,
                DepthWriteEnabled = OptionalBool.False,
                DepthCompare = CompareFunction.Always,
            },
        }));
    }

    // The sky's GPU memory goes now, not whenever the handles are collected; the world's lit by the viewer's light again.
    public override void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        Ambient?.Dispose();
        Clouds?.Dispose();
        foreach (HikariHopper.Gpu.Texture texture in (ReadOnlySpan<HikariHopper.Gpu.Texture>)[transmittance, delta, gathered, .. totals, .. textures,
            .. gatheredSums, .. aerial])
            texture.Destroy();
        foreach (Buffer buffer in (ReadOnlySpan<Buffer>)[tables, dome, vertices, indices, light])
            buffer.Destroy();
        if (renderer.LightBuffer is { } lightBuffer)
            queue.WriteBuffer(lightBuffer, (ulong)ViewportRenderer.GameLightOffset(Rdr2Lighting.Block), (ReadOnlySpan<byte>)new byte[SkyLightBytes]);
    }

    /// <summary>
    /// The sky's constants for this frame, and its tables built again where the air they're made for changed, before the
    /// world's HDR pass; then the sky's light on the world, the aerial perspective's grid and the height fog's.
    /// </summary>
    internal override bool Prepare(CommandEncoder encoder)
    {
        OrbitCamera camera = renderer.Camera;
        float hours = renderer.Hours;
        Vector3 sun = DayCycle.SunDirection(hours, renderer.Sky), moon = DayCycle.MoonDirection(hours, renderer.Sky);
        Sky.Enter(camera.Eye, Ambient?.Boxes.Indoors(camera.Eye) ?? 0);
        Sky.Write(values, hours, sun, moon, camera.Eye, renderer.SceneTime.TotalSeconds);
        // The camera's rays, for the aerial perspective.
        values[Rdr2Sky.CameraRays] = new Vector4(camera.Forward, Sky.AerialFarClip);
        values[Rdr2Sky.CameraRays + 1] = new Vector4(camera.Right * (renderer.Aspect * OrbitCamera.TanHalf), 0);
        values[Rdr2Sky.CameraRays + 2] = new Vector4(camera.Up * OrbitCamera.TanHalf, camera.Near);
        values[Rdr2Sky.RelativeCamera] = new Vector4(camera.Eye - renderer.Origin, 0);
        if (!tablesBuilt || Rdr2Sky.SameTables(values, built))
        {
            Rdr2Sky.CopyTables(values, wanted);
            if (!tablesBuilt)
                BuildTables(encoder);
        }
        else
        {
            // Other air: built again once the hour holds still, or while it moves once the interval's passed; till then
            // the dome's drawn with the air the tables were built for, so the two agree.
            bool settled = Rdr2Sky.SameTables(values, wanted);
            Rdr2Sky.CopyTables(values, wanted);
            if (settled || sinceBuilt.Elapsed >= TablesInterval)
                BuildTables(encoder);
            else
                Rdr2Sky.CopyTables(built, values);
        }
        queue.WriteBuffer(dome, 0, (ReadOnlySpan<Vector4>)values);
        // The sky's light on the world, from the tables, into the light the world's drawn with.
        ComputePassEncoder pass = encoder.BeginComputePass();
        pass.SetPipeline(skyLightPipeline);
        pass.SetBindGroup(0, nothing);
        pass.SetBindGroup(1, domes[total]);
        pass.DispatchWorkgroups(1, 1, 1);
        // The aerial perspective's grid, from the camera.
        pass.SetPipeline(aerialPipeline);
        pass.SetBindGroup(2, nothing);
        pass.SetBindGroup(3, aerialOut);
        pass.DispatchWorkgroups(AerialSize.Width / 8, AerialSize.Height / 8, 1);
        // And the height fog's, lit by the sky's light just worked out.
        pass.SetPipeline(fogPipeline);
        pass.SetBindGroup(2, FogLight());
        pass.DispatchWorkgroups((FogSize.Width + 7) / 8, (FogSize.Height + 7) / 8, 1);
        pass.End();
        Ambient?.Update(encoder, Sky.AmbientAt(hours), values, nothing, domes[total], Clouds?.Turned ?? false);
        Clouds?.Prepare(encoder, clouds => Sky.WriteClouds(clouds, hours, renderer.SceneTime.TotalSeconds), domes[total], hours,
            renderer.Key.Direction);
        encoder.CopyBufferToBuffer(light, 0, renderer.LightBuffer!, (ulong)ViewportRenderer.GameLightOffset(Rdr2Lighting.Block), SkyLightBytes);
        return true;
    }

    // The tables, built again for the air they're now made for.
    private void BuildTables(CommandEncoder encoder)
    {
        values.CopyTo(built.AsSpan());
        tablesBuilt = true;
        sinceBuilt.Restart();
        Builds++;
        queue.WriteBuffer(tables, 0, ((ReadOnlySpan<Vector4>)values)[..Rdr2Sky.TableVectors]);
        static uint Groups(uint size, uint kernel) => (size + kernel - 1) / kernel;
        ComputePassEncoder pass = encoder.BeginComputePass();
        pass.SetPipeline(transmittancePipeline);
        pass.SetBindGroup(0, passes[0]);
        pass.DispatchWorkgroups(Groups(TransmittanceSize.Width, 2), Groups(TransmittanceSize.Height, 32), 1);
        pass.SetPipeline(singlePipeline);
        pass.SetBindGroup(0, passes[1]);
        DispatchScattering(pass);
        pass.End();
        // The single scattering is the first total.
        encoder.CopyTextureToTexture(new TexelCopyTextureInfo { Texture = delta }, new TexelCopyTextureInfo { Texture = totals[0] }, ScatteringSize);
        int into = 0, sum = 0;
        pass = encoder.BeginComputePass();
        for (int order = 1; order < Rdr2Sky.Orders; order++)
        {
            pass.SetPipeline(gatherPipeline);
            pass.SetBindGroup(0, passes[2]);
            DispatchGathered(pass);
            // The gathered light added up over the orders: the first's as it is, each later one's by the factor.
            if (order == 1)
            {
                pass.End();
                encoder.CopyTextureToTexture(new TexelCopyTextureInfo { Texture = gathered }, new TexelCopyTextureInfo { Texture = gatheredSums[0] },
                    GatherSize);
                pass = encoder.BeginComputePass();
            }
            else
            {
                pass.SetPipeline(accumulatePipeline);
                pass.SetBindGroup(0, gatheredAdds[sum]);
                DispatchGathered(pass);
                sum = 1 - sum;
            }
            pass.SetPipeline(orderPipeline);
            pass.SetBindGroup(0, passes[3]);
            DispatchScattering(pass);
            pass.SetPipeline(accumulatePipeline);
            pass.SetBindGroup(0, passes[4 + into]);
            DispatchScattering(pass);
            into = 1 - into;
        }
        pass.End();
        total = into;

        static void DispatchScattering(ComputePassEncoder pass) => pass.DispatchWorkgroups(Groups(ScatteringSize.Width, 4),
            Groups(ScatteringSize.Height, 4), Groups(ScatteringSize.DepthOrArrayLayers, 4));
        static void DispatchGathered(ComputePassEncoder pass) => pass.DispatchWorkgroups(Groups(GatherSize.Width, 4),
            Groups(GatherSize.Height, 4), Groups(GatherSize.DepthOrArrayLayers, 4));
    }

    // The fog's light group: the world's light and its shadow map, made again only when the map is.
    private BindGroup FogLight()
    {
        TextureView shadowView = renderer.ShadowView!;
        if (fogLight is null || !ReferenceEquals(fogShadow, shadowView))
        {
            fogShadow = shadowView;
            fogLight = device.CreateBindGroup(new BindGroupDescriptor
            {
                Layout = fogLightLayout,
                Entries =
                [
                    new BindGroupEntry { Binding = 0, Buffer = renderer.LightBuffer!, Size = ViewportRenderer.LightBytes },
                    new BindGroupEntry { Binding = 1, TextureView = shadowView },
                    new BindGroupEntry { Binding = 2, Sampler = renderer.ShadowCompare! },
                    .. renderer.Lighting<Rdr2Lighting>().AmbientEntries(Ambient, Clouds),
                ],
            });
        }
        return fogLight;
    }

    /// <summary>The aerial perspective is laid over the world once the tables are built.</summary>
    internal override bool Overlays => tablesBuilt;

    /// <summary>
    /// The aerial perspective over what's drawn, in a pass that reads the world's depth: the frame times the
    /// transmittance from the camera, then plus the light scattered in on the way.
    /// </summary>
    internal override void DrawOverlay(RenderPassEncoder pass)
    {
        TextureView depth = renderer.HdrDepthView!;
        if (aerialApply is null || !ReferenceEquals(aerialDepth, depth))
        {
            aerialDepth = depth;
            aerialApply = device.CreateBindGroup(new BindGroupDescriptor
            {
                Layout = aerialApplyLayout,
                Entries =
                [
                    new BindGroupEntry { Binding = 0, Buffer = dome, Size = Rdr2Sky.Bytes },
                    new BindGroupEntry { Binding = 1, Sampler = sampler },
                    new BindGroupEntry { Binding = 10, TextureView = depth },
                    new BindGroupEntry { Binding = 11, TextureView = aerialViews[0] },
                    new BindGroupEntry { Binding = 12, TextureView = aerialViews[1] },
                    new BindGroupEntry { Binding = 13, TextureView = aerialViews[2] },
                    new BindGroupEntry { Binding = 14, TextureView = aerialViews[3] },
                    new BindGroupEntry { Binding = 8, Buffer = light, Size = SkyLightAllBytes },
                ],
            });
        }
        // The clouds first: what's before them hazes them too.
        Clouds?.Draw(pass, domes[total]);
        pass.SetBindGroup(0, renderer.SceneGroup);
        pass.SetBindGroup(1, aerialApply);
        pass.SetPipeline(aerialTransmittancePipeline);
        pass.Draw(3);
        pass.SetPipeline(aerialInscatterPipeline);
        pass.Draw(3);
    }

    /// <summary>The sky, first in the HDR pass: the game's dome with the night and the discs, covering the frame.</summary>
    internal override void DrawSky(RenderPassEncoder pass)
    {
        pass.SetPipeline(domePipeline);
        pass.SetBindGroup(0, renderer.SceneGroup);
        pass.SetBindGroup(1, domes[total]);
        pass.SetVertexBuffer(0, vertices);
        pass.SetIndexBuffer(indices, IndexFormat.Uint32);
        pass.DrawIndexed(indexCount);
    }

    internal Buffer SkyLight => light;

    // The game's exposure: its curves, its range and its adaptation, metered by its histogram over the spot meter
    // (Rdr2/meter.hlsl's cs_rdr2_histogram).
    internal override bool WriteExposure(Span<Vector4> settings, float tweak)
    {
        Rdr2Exposure exposure = Exposure;
        settings[1] = exposure.Curve;
        settings[2] = new Vector4(exposure.Min, exposure.Max, 0, 0);
        settings[3] = new Vector4(exposure.StepMult, exposure.MaxStep, exposure.MinStep, exposure.Threshold);
        settings[4] = exposure.BlendCurve;
        settings[5] = new Vector4(exposure.BlendWeight, exposure.Tweak + tweak,
            // What the game's probe round the camera shows in a room is the room, as the frame does; the viewer's is the sky.
            exposure.CubemapAmount * (1 - (Ambient?.Boxes.Indoors(renderer.Camera.Eye) ?? 0)), 0);
        settings[6] = exposure.SpotMeter;
        settings[7] = new Vector4(exposure.Lowlights, exposure.Highlights, exposure.AbsoluteMin, 0);
        return true;
    }

    // Tone-mapped with its own filmic curves, from its own visualsettings.dat.
    internal override ToneMapVisuals ToneMap => Exposure.ToneMap;

    // Its bloom, a blur of the whole frame: its levels' weights, and how much of the frame it replaces.
    internal override float[] BloomWeights => Sky.BloomWeights;

    // Anti-aliased over time, as the game is.
    internal override TemporalAntialiasing Temporal => Sky.Temporal;

    internal override Vector4? Bloom => new Vector4(0, Exposure.Bloom, 0, 0);
}
