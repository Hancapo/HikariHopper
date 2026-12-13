using System.Numerics;
using HikariHopper.Gpu;
using HikariHopper.Rendering.World;
using Buffer = HikariHopper.Gpu.Buffer;

namespace HikariHopper.Rendering;

// The exposure, as GTA V's post-process works it out (Post/exposure.wgsl): a world's frame measured as it is, the viewer's
// fixed view of the world at the hour shown; the target from the mean, and the exposure eased towards it over the
// frames, as PS_CalculateExposure does. Laid out over the frame's size: per 16 by 16 tile, then their sum and the
// exposure, which stays on the GPU from frame to frame. The engine's meter is Post/meter_none.wgsl; a game that meters
// its world's frame its own way has its own module (GameLighting.ExposureModule), with its own entries in its own group,
// measured with while its world is shown.
internal sealed unsafe partial class ViewportRenderer
{
    private const int MeasuredBytes = 16;
    private const uint LuminanceTile = 16;
    private const int ExposureSettingsBytes = 128;

    /// <summary>How many frames' times the exposure's easing averages, as the game's post-process does.</summary>
    internal const int AdaptationFrames = 30;

    /// <summary>
    /// A camera moving this far in one frame has cut, and the exposure takes its target at once, as the game's does at a
    /// camera cut.
    /// </summary>
    internal const float ExposureCutDistance = 250;

    private Buffer? measured, partialSums, frameSkyBuffer, exposureSettings;
    private readonly float[] frameTimes = new float[AdaptationFrames];
    private int frameTimeCount, frameTimeNext;
    private bool exposureReset = true, exposureWasWorld;
    private Vector3? lastExposureEye;

    /// <summary>
    /// The time since the last frame, in seconds, which the exposure eases over; none (the default, and a test's) takes
    /// the target exposure at once on that frame.
    /// </summary>
    public float FrameSeconds { get; set; }

    /// <summary>Takes the target exposure at once on the next frame, as the game does at a camera cut.</summary>
    public void ResetExposure() => exposureReset = true;
    // A measurement's group layout (the engine's entries, then its game's), its pipelines, and its group, made again
    // with the HDR targets.
    private sealed class ExposurePass(GameLighting? owner, BindGroupLayout layout, ComputePipeline luminance, ComputePipeline mean)
    {
        internal GameLighting? Owner { get; } = owner;
        internal BindGroupLayout Layout { get; } = layout;
        internal ComputePipeline Luminance { get; } = luminance;
        internal ComputePipeline Mean { get; } = mean;
        internal BindGroup? Group { get; set; }
    }

    // The engine's first, then each game's.
    private ExposurePass[] exposurePasses = [];

    private void CreateExposure()
    {
        measured = device.CreateBuffer(new BufferDescriptor { Size = MeasuredBytes, Usage = BufferUsage.Storage | BufferUsage.CopySrc });
        exposureSettings = device.CreateBuffer(new BufferDescriptor { Size = ExposureSettingsBytes, Usage = BufferUsage.Uniform | BufferUsage.CopyDst });
        frameSkyBuffer = device.CreateBuffer(new BufferDescriptor { Size = SkyBytes, Usage = BufferUsage.Uniform | BufferUsage.CopyDst });
        exposurePasses = [CreateExposurePass(null, "post/exposure"),
            .. gameLighting.Where(lighting => lighting.ExposureModule is not null).Select(lighting => CreateExposurePass(lighting, lighting.ExposureModule!))];
    }

    private ExposurePass CreateExposurePass(GameLighting? owner, string module)
    {
        BindGroupLayout exposureLayout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor
        {
            Entries =
            [
                new BindGroupLayoutEntry
                {
                    Binding = 0,
                    Visibility = ShaderStage.Compute,
                    Texture = new TextureBindingLayout { SampleType = TextureSampleType.UnfilterableFloat, ViewDimension = TextureViewDimension.D2 },
                },
                new BindGroupLayoutEntry { Binding = 1, Visibility = ShaderStage.Compute, Buffer = new BufferBindingLayout { Type = BufferBindingType.Storage } },
                new BindGroupLayoutEntry
                {
                    Binding = 2,
                    Visibility = ShaderStage.Compute,
                    Buffer = new BufferBindingLayout { Type = BufferBindingType.Uniform, MinBindingSize = SkyBytes },
                },
                new BindGroupLayoutEntry
                {
                    Binding = 3,
                    Visibility = ShaderStage.Compute,
                    Buffer = new BufferBindingLayout { Type = BufferBindingType.Storage, MinBindingSize = MeasuredBytes },
                },
                new BindGroupLayoutEntry
                {
                    Binding = 4,
                    Visibility = ShaderStage.Compute,
                    Buffer = new BufferBindingLayout { Type = BufferBindingType.Uniform, MinBindingSize = ExposureSettingsBytes },
                },
                // Its game's own (GameLighting).
                .. owner?.ExposureLayoutEntries ?? [],
            ],
        });
        Lazy<ShaderModule> shader = new(() => device.CreateShaderModuleWGSL(new ShaderModuleWGSLDescriptor { Label = module, Code = Module(module) }));
        PipelineLayout layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = [sceneLayout, exposureLayout] });
        string prefix = owner is null ? "" : module + "/";
        ComputePipeline luminance = gpu.Compute($"{prefix}luminance/{viewFormat}", () => device.CreateComputePipelineSync(new ComputePipelineDescriptor
        {
            Layout = layout,
            Compute = new ComputeState { Module = shader.Value, EntryPoint = "cs_luminance" },
        }));
        ComputePipeline mean = gpu.Compute($"{prefix}luminance-mean/{viewFormat}", () => device.CreateComputePipelineSync(new ComputePipelineDescriptor
        {
            Layout = layout,
            Compute = new ComputeState { Module = shader.Value, EntryPoint = "cs_luminance_mean" },
        }));
        owner?.ExposureCreated(layout, shader);
        return new ExposurePass(owner, exposureLayout, luminance, mean);
    }

    private (uint X, uint Y) LuminanceTiles => (((uint)hdrWidth + LuminanceTile - 1) / LuminanceTile, ((uint)hdrHeight + LuminanceTile - 1) / LuminanceTile);

    /// <summary>
    /// The measurement's view of the HDR target, with room for a sum, a least and a most per tile of it, and each game's
    /// own.
    /// </summary>
    private void CreateExposureGroup()
    {
        partialSums?.Destroy();
        var (x, y) = LuminanceTiles;
        partialSums = device.CreateBuffer(new BufferDescriptor { Size = Math.Max(1, x * y) * 3 * sizeof(float), Usage = BufferUsage.Storage });
        foreach (ExposurePass pass in exposurePasses)
            pass.Group = device.CreateBindGroup(new BindGroupDescriptor
            {
                Layout = pass.Layout,
                Entries =
                [
                    new BindGroupEntry { Binding = 0, TextureView = hdrView! },
                    new BindGroupEntry { Binding = 1, Buffer = partialSums, Size = partialSums.GetSize() },
                    new BindGroupEntry { Binding = 2, Buffer = frameSkyBuffer!, Size = SkyBytes },
                    new BindGroupEntry { Binding = 3, Buffer = measured!, Size = MeasuredBytes },
                    new BindGroupEntry { Binding = 4, Buffer = exposureSettings!, Size = ExposureSettingsBytes },
                    // Its game's own (GameLighting).
                    .. pass.Owner?.ExposureGroupEntries() ?? [],
                ],
            });
    }

    /// <summary>The mean luminance last measured, which the exposure is worked out from: read back, for tests.</summary>
    internal float MeasuredMean()
    {
        Buffer readback = device.CreateBuffer(new BufferDescriptor { Size = MeasuredBytes, Usage = BufferUsage.CopyDst | BufferUsage.MapRead });
        CommandEncoder encoder = device.CreateCommandEncoder();
        encoder.CopyBufferToBuffer(measured!, 0, readback, 0, MeasuredBytes);
        queue.Submit(encoder.Finish());
        readback.MapSync(MapMode.Read);
        float mean = readback.GetConstMappedRange<float[], float>(0, 1, span => span.ToArray())[0];
        readback.Unmap();
        readback.Destroy();
        return mean;
    }

    /// <summary>
    /// The mean luminance (RDR2's metered middle), the exposure and its target last worked out, and RDR2's cube's
    /// luminance, read back, for tests.
    /// </summary>
    internal (float Mean, float Exposure, float Target, float Cube) MeasuredExposure()
    {
        Buffer readback = device.CreateBuffer(new BufferDescriptor { Size = MeasuredBytes, Usage = BufferUsage.CopyDst | BufferUsage.MapRead });
        CommandEncoder encoder = device.CreateCommandEncoder();
        encoder.CopyBufferToBuffer(measured!, 0, readback, 0, MeasuredBytes);
        queue.Submit(encoder.Finish());
        readback.MapSync(MapMode.Read);
        float[] values = readback.GetConstMappedRange<float[], float>(0, 4, span => span.ToArray());
        readback.Unmap();
        readback.Destroy();
        return (values[0], values[1], values[2], values[3]);
    }

    // The frame time the exposure eases over: the mean of the last frames', as the game averages them; none for a frame
    // given no time.
    private float AverageFrameSeconds()
    {
        float seconds = FrameSeconds;
        FrameSeconds = 0;
        if (seconds <= 0)
            return 0;
        frameTimes[frameTimeNext] = seconds;
        frameTimeNext = (frameTimeNext + 1) % AdaptationFrames;
        frameTimeCount = Math.Min(frameTimeCount + 1, AdaptationFrames);
        float sum = 0;
        for (int i = 0; i < frameTimeCount; i++)
            sum += frameTimes[i];
        return sum / frameTimeCount;
    }

    // What Post/exposure.wgsl works the exposure out with this frame: a world's frame measured as it is and eased towards, the
    // viewer's reference taken at once; the curve and the tweak (the timecycle's, the viewer's, and the push towards the
    // sun the lens flare sees), the range, and how fast it eases.
    private void WriteExposureSettings()
    {
        // A world with its sky, GTA V's, or its game's with its own exposure (RDR2's), its settings past the first.
        Span<Vector4> values = stackalloc Vector4[8];
        bool own = ShownPasses?.WriteExposure(values, Exposure) == true;
        bool world = ShownPasses is { HasSky: true };
        float dt = AverageFrameSeconds();
        Vector3 eye = Camera.Eye;
        bool cut = lastExposureEye is { } last && Vector3.Distance(last, eye) > ExposureCutDistance;
        lastExposureEye = eye;
        // The first frame of a world takes its target at once, as the game's first frame does.
        bool reset = exposureReset || cut || !world || !exposureWasWorld;
        exposureWasWorld = world;
        exposureReset = false;
        values[0] = new Vector4(world ? 1 : 0, reset ? 1 : 0, dt, 0);
        if (!own)
        {
            values[1] = new Vector4(toneMap.ExposureScale, toneMap.ExposurePower, toneMap.ExposureOffset, cycle.Exposure + Exposure + SunExposurePush(reset));
            values[2] = new Vector4(cycle.ExposureMin, cycle.ExposureMax, 0, 0);
            values[3] = new Vector4(toneMap.AdaptationStepMult, toneMap.AdaptationMaxStep, toneMap.AdaptationMinStep, 0);
        }
        queue.WriteBuffer(exposureSettings!, 0, (ReadOnlySpan<Vector4>)values);
    }

    // The game's push of the exposure when the camera looks at the sun: Adaptation.sun.exposure.tweak, by how much of the
    // sun the lens flare sees, and by the directional light's intensity over 64; none on a reset, as the game's.
    private float SunExposurePush(bool reset) =>
        reset ? 0 : toneMap.SunExposureTweak * (ShownPasses?.SunVisibility ?? 0) * Math.Clamp(cycle.DirectionalIntensity / 64, 0, 1);

    /// <summary>Measures the frame (or the viewer's reference) and works out the exposure, for the passes that follow.</summary>
    private void MeasureFrame(CommandEncoder encoder)
    {
        WriteExposureSettings();
        if (gameLighting.Any(lighting => lighting.ExposureGroupStale))
            CreateExposureGroup();
        // The shown world's game's measurement, or the engine's.
        ExposurePass shown = exposurePasses.FirstOrDefault(pass => pass.Owner?.PostShown == true) ?? exposurePasses[0];
        var (x, y) = LuminanceTiles;
        ComputePassEncoder pass = encoder.BeginComputePass();
        pass.SetBindGroup(0, sceneGroup);
        pass.SetBindGroup(1, shown.Group!);
        pass.SetPipeline(shown.Luminance);
        pass.DispatchWorkgroups(x, y, 1);
        pass.SetPipeline(shown.Mean);
        pass.DispatchWorkgroups(1, 1, 1);
        // Its game's own exposure from that (RDR2's: GameLighting.MeasureOwn).
        shown.Owner?.MeasureOwn(pass, (x, y));
        pass.End();
    }
}
