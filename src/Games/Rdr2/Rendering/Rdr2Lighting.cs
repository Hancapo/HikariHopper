using HikariHopper.Gpu;
using HikariHopper.Rendering.World;
using Buffer = HikariHopper.Gpu.Buffer;
using HikariHopper.Rendering;

namespace HikariHopper.Games.Rdr2.Rendering;

/// <summary>
/// Red Dead Redemption 2's own in a renderer's post-process: its colour grading in the tone map
/// (Rdr2Lighting.Grading.cs, Rdr2/grade.wgsl), and its exposure's meter, a histogram over the timecycle's spot meter and
/// the sky's light's cube (Rdr2/meter.wgsl's cs_rdr2_histogram and cs_rdr2_exposure, Rdr2Exposure.cs). Made with the
/// renderer; used while an RDR2 world's sky is shown.
/// </summary>
internal sealed partial class Rdr2Lighting : GameLighting
{
    // Its meter (Rdr2/meter.wgsl's Rdr2Meter): its histogram's 256 bins, then its least, most and mean, and its pixels.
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
        CreateRdr2Grading();
    }

    /// <summary>
    /// Its block of the light's game vectors, as Rdr2/light.wgsl reads it (RDR2_LIGHT): its sky's light on its world,
    /// which the GPU writes there each frame (Rdr2WorldPasses).
    /// </summary>
    internal static readonly Range Block = 11..18;

    internal override Range LightBlock => Block;

    internal override bool LightBlockOnGpu => true;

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
        rdr2GradeBuffer?.Destroy();
        rdr2LevelsTable?.Destroy();
        rdr2WeatherTable?.Destroy();
    }
}
