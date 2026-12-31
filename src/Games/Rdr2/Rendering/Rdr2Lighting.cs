using HikariHopper.Gpu;
using HikariHopper.Rendering.World;
using Buffer = HikariHopper.Gpu.Buffer;
using HikariHopper.Rendering;

namespace HikariHopper.Games.Rdr2.Rendering;

/// <summary>
/// Red Dead Redemption 2's own in a renderer's post-process: its colour grading in the tone map
/// (Rdr2Lighting.Grading.cs, Rdr2/grade.hlsl), and its exposure's meter, a histogram over the timecycle's spot meter and
/// the sky's light's cube (Rdr2/meter.hlsl's cs_rdr2_histogram and cs_rdr2_exposure, Rdr2Exposure.cs). Made with the
/// renderer; used while an RDR2 world's sky is shown.
/// </summary>
internal sealed partial class Rdr2Lighting : GameLighting
{
    // Its meter (Rdr2/meter.hlsl's Rdr2Meter): its histogram's 256 bins, then its least, most and mean, and its pixels.
    private const int MeterBytes = 256 * 4 + 16;

    private readonly ViewportRenderer renderer;
    private readonly GpuDevice gpu;
    private readonly Device device;
    private readonly Queue queue;
    private readonly Buffer meter, noCube;
    // The sky's light the exposure group reads its cube from (none without the sky: noCube's).
    private Buffer? cube;
    private ComputePipeline? histogramPipeline, exposurePipeline;

    internal Rdr2Lighting(ViewportRenderer renderer)
    {
        this.renderer = renderer;
        gpu = renderer.GpuDevice;
        device = renderer.Device;
        queue = renderer.Queue;
        meter = device.CreateBuffer(new BufferDescriptor { Size = MeterBytes, Usage = BufferUsage.Storage });
        noCube = device.CreateBuffer(new BufferDescriptor { Size = Rdr2WorldPasses.SkyLightBytes, Usage = BufferUsage.Storage });
        noAmbient = device.CreateBuffer(new BufferDescriptor { Size = Rdr2AmbientMap.Bytes, Usage = BufferUsage.Uniform });
        noBoxes = device.CreateBuffer(new BufferDescriptor { Size = Rdr2AmbientBoxes.HeadBytes, Usage = BufferUsage.Storage });
        HikariHopper.Gpu.Texture None(TextureDimension dimension, uint layers) => device.CreateTexture(new TextureDescriptor
        {
            Usage = TextureUsage.TextureBinding,
            Dimension = dimension,
            Size = new Extent3D(1, 1, layers),
            Format = TextureFormat.RGBA8Unorm,
        });
        (noMaps, noBase, noVolume) = (None(TextureDimension.D2, 7), None(TextureDimension.D2, 1), None(TextureDimension.D3, 1));
        TextureView maps = noMaps.CreateView(), volume = noVolume.CreateView();
        noViews = [maps, maps, noBase.CreateView(), volume, volume, noBase.CreateView()];
        noSampler = device.CreateSampler(new SamplerDescriptor());
        CreateRdr2Grading();
    }

    /// <summary>
    /// Its block of the light's game vectors, as Rdr2/light.hlsl reads it (RDR2_LIGHT): its sky's light on its world,
    /// which the GPU writes there each frame (Rdr2WorldPasses).
    /// </summary>
    internal static readonly Range Block = 11..19;

    internal override Range LightBlock => Block;

    internal override bool LightBlockOnGpu => true;

    // The ambient maps the light groups were made with; and what stands in for them, nought until there are any.
    private Rdr2AmbientMap? ambient;
    private Rdr2CloudPasses? clouds;
    private readonly Buffer noAmbient, noBoxes;
    private readonly HikariHopper.Gpu.Texture noMaps, noBase, noVolume;
    private readonly TextureView[] noViews;
    private readonly Sampler noSampler;

    // The ambient maps, past the other games' bindings (Rdr2/ambient_light.hlsl): their constants, their samplers, the
    // maps, the volumes and the sky's reflection.
    internal override IEnumerable<BindGroupLayoutEntry> LayoutEntries { get; } = AmbientLayout(ShaderStage.Fragment);

    /// <summary>The same, for what else reads them: the fog.</summary>
    internal static BindGroupLayoutEntry[] AmbientLayout(ShaderStage stage) =>
    [
        new BindGroupLayoutEntry
        {
            Binding = 32,
            Visibility = stage,
            Buffer = new BufferBindingLayout { Type = BufferBindingType.Uniform, MinBindingSize = Rdr2AmbientMap.Bytes },
        },
        .. Enumerable.Range(33, 2).Select(binding => new BindGroupLayoutEntry
        {
            Binding = (uint)binding,
            Visibility = stage,
            Sampler = new SamplerBindingLayout { Type = SamplerBindingType.Filtering },
        }),
        .. ((TextureViewDimension[])[TextureViewDimension.D2Array, TextureViewDimension.D2Array, TextureViewDimension.D2, TextureViewDimension.D3,
            TextureViewDimension.D3, TextureViewDimension.D2]).Select((dimension, i) => new BindGroupLayoutEntry
        {
            Binding = (uint)i + 35,
            Visibility = stage,
            Texture = new TextureBindingLayout { SampleType = TextureSampleType.Float, ViewDimension = dimension },
        }),
        // The clouds' shadow: where its map is, and the map.
        new BindGroupLayoutEntry
        {
            Binding = 41,
            Visibility = stage,
            Buffer = new BufferBindingLayout { Type = BufferBindingType.Uniform, MinBindingSize = Rdr2CloudPasses.ShadowBytes },
        },
        new BindGroupLayoutEntry
        {
            Binding = 42,
            Visibility = stage,
            Texture = new TextureBindingLayout { SampleType = TextureSampleType.Float, ViewDimension = TextureViewDimension.D2 },
        },
        // The ambient boxes: their list, and their cells.
        new BindGroupLayoutEntry
        {
            Binding = 43,
            Visibility = stage,
            Buffer = new BufferBindingLayout { Type = BufferBindingType.ReadOnlyStorage, MinBindingSize = Rdr2AmbientBoxes.HeadBytes },
        },
        .. Enumerable.Range(44, 2).Select(binding => new BindGroupLayoutEntry
        {
            Binding = (uint)binding,
            Visibility = stage,
            Texture = new TextureBindingLayout { SampleType = TextureSampleType.Float, ViewDimension = TextureViewDimension.D3 },
        }),
    ];

    // Those of the world shown now: the last one's go with it, and the groups can be made again before the next frame.
    internal override IEnumerable<BindGroupEntry> GroupEntries()
    {
        var shown = renderer.ShownPasses as Rdr2WorldPasses;
        (ambient, clouds) = (shown?.Ambient, shown?.Clouds);
        return AmbientEntries(ambient, clouds);
    }

    /// <summary>What <see cref="AmbientLayout"/> takes, of a world's maps and clouds.</summary>
    internal IEnumerable<BindGroupEntry> AmbientEntries(Rdr2AmbientMap? ambient, Rdr2CloudPasses? clouds) =>
    [
        new BindGroupEntry { Binding = 32, Buffer = ambient?.Constants ?? noAmbient, Size = Rdr2AmbientMap.Bytes },
        new BindGroupEntry { Binding = 33, Sampler = ambient?.Wrap ?? noSampler },
        new BindGroupEntry { Binding = 34, Sampler = ambient?.Clamp ?? noSampler },
        .. (ambient?.Views ?? noViews).Select((view, i) => new BindGroupEntry { Binding = (uint)i + 35, TextureView = view }),
        new BindGroupEntry { Binding = 41, Buffer = clouds?.ShadowPlace ?? noAmbient, Size = Rdr2CloudPasses.ShadowBytes },
        new BindGroupEntry { Binding = 42, TextureView = clouds?.Shadow ?? noViews[2] },
        new BindGroupEntry { Binding = 43, Buffer = ambient?.Boxes.List ?? noBoxes, Size = (ulong)(ambient is null ? Rdr2AmbientBoxes.HeadBytes : Rdr2AmbientBoxes.Bytes) },
        new BindGroupEntry { Binding = 44, TextureView = ambient?.Boxes.Sides ?? noViews[3] },
        new BindGroupEntry { Binding = 45, TextureView = ambient?.Boxes.Ends ?? noViews[3] },
    ];

    // Another world's maps and clouds, or none any more: the light groups take them in.
    internal override void BeginFrame(CommandEncoder encoder)
    {
        var shown = renderer.ShownPasses as Rdr2WorldPasses;
        if (ReferenceEquals(shown?.Ambient, ambient) && ReferenceEquals(shown?.Clouds, clouds))
            return;
        renderer.CreateLightGroups();
    }

    // The sky's light, the cube's, of the RDR2 world's passes; none without them.
    private Buffer Cube => (renderer.WorldPasses as Rdr2WorldPasses)?.SkyLight ?? noCube;

    internal override string ToneMapModule => "rdr2/tonemap";

    internal override string ExposureModule => "rdr2/exposure";

    internal override bool PostShown => renderer.ShownPasses is Rdr2WorldPasses;

    // Its grading: its constants, its levels table and its weather's.
    internal override IEnumerable<BindGroupLayoutEntry> ToneMapLayoutEntries { get; } =
    [
        new BindGroupLayoutEntry
        {
            Binding = 4,
            Visibility = ShaderStage.Fragment,
            Buffer = new BufferBindingLayout { Type = BufferBindingType.Uniform, MinBindingSize = Rdr2GradeBytes },
        },
        new BindGroupLayoutEntry
        {
            Binding = 5,
            Visibility = ShaderStage.Fragment,
            Texture = new TextureBindingLayout { SampleType = TextureSampleType.Float, ViewDimension = TextureViewDimension.D2 },
        },
        new BindGroupLayoutEntry
        {
            Binding = 6,
            Visibility = ShaderStage.Fragment,
            Texture = new TextureBindingLayout { SampleType = TextureSampleType.Float, ViewDimension = TextureViewDimension.D2 },
        },
    ];

    internal override IEnumerable<BindGroupEntry> ToneMapGroupEntries() =>
    [
        new BindGroupEntry { Binding = 4, Buffer = rdr2GradeBuffer!, Size = Rdr2GradeBytes },
        new BindGroupEntry { Binding = 5, TextureView = rdr2LevelsView! },
        new BindGroupEntry { Binding = 6, TextureView = rdr2WeatherView! },
    ];

    // Its meter and its sky's light.
    internal override IEnumerable<BindGroupLayoutEntry> ExposureLayoutEntries { get; } =
    [
        new BindGroupLayoutEntry
        {
            Binding = 5,
            Visibility = ShaderStage.Compute,
            Buffer = new BufferBindingLayout { Type = BufferBindingType.Storage, MinBindingSize = MeterBytes },
        },
        new BindGroupLayoutEntry
        {
            Binding = 6,
            Visibility = ShaderStage.Compute,
            Buffer = new BufferBindingLayout { Type = BufferBindingType.ReadOnlyStorage, MinBindingSize = Rdr2WorldPasses.SkyLightBytes },
        },
    ];

    internal override IEnumerable<BindGroupEntry> ExposureGroupEntries()
    {
        cube = Cube;
        return
        [
            new BindGroupEntry { Binding = 5, Buffer = meter, Size = MeterBytes },
            new BindGroupEntry { Binding = 6, Buffer = cube, Size = Rdr2WorldPasses.SkyLightBytes },
        ];
    }

    internal override bool ExposureGroupStale => !ReferenceEquals(cube, Cube);

    internal override void ExposureCreated(PipelineLayout layout, Lazy<ShaderModule> shader)
    {
        histogramPipeline = gpu.Compute($"rdr2-histogram/{renderer.ViewFormat}", () => device.CreateComputePipelineSync(new ComputePipelineDescriptor
        {
            Layout = layout,
            Compute = new ComputeState { Module = shader.Value, EntryPoint = "cs_rdr2_histogram" },
        }));
        exposurePipeline = gpu.Compute($"rdr2-exposure/{renderer.ViewFormat}", () => device.CreateComputePipelineSync(new ComputePipelineDescriptor
        {
            Layout = layout,
            Compute = new ComputeState { Module = shader.Value, EntryPoint = "cs_rdr2_exposure" },
        }));
    }

    // Its histogram over the spot meter, then the exposure from its middle.
    internal override void MeasureOwn(ComputePassEncoder pass, (uint X, uint Y) tiles)
    {
        pass.SetPipeline(histogramPipeline!);
        pass.DispatchWorkgroups(tiles.X, tiles.Y, 1);
        pass.SetPipeline(exposurePipeline!);
        pass.DispatchWorkgroups(1, 1, 1);
    }

    public override void Dispose()
    {
        meter.Destroy();
        noCube.Destroy();
        noAmbient.Destroy();
        noBoxes.Destroy();
        noMaps.Destroy();
        noBase.Destroy();
        noVolume.Destroy();
        rdr2GradeBuffer?.Destroy();
        rdr2LevelsTable?.Destroy();
        rdr2WeatherTable?.Destroy();
    }
}
