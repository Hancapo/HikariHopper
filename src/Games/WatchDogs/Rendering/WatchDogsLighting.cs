using System.Numerics;
using HikariHopper.Gpu;
using HikariHopper.Rendering;
using Buffer = HikariHopper.Gpu.Buffer;
using Texture = HikariHopper.Gpu.Texture;

namespace HikariHopper.Games.WatchDogs;

internal sealed class WatchDogsLighting(ViewportRenderer renderer) : GameLighting
{
    private const int CityLights = 6 + WatchDogsEnvironment.AtmosphereVectors;
    internal const int Bytes = (CityLights + 1) * 16;
    private readonly Vector4[] values = new Vector4[Bytes / 16];
    private Buffer? buffer, probeValues;
    // Stands in for the probes' atlases while no Watch Dogs world is shown.
    private Texture? noProbes;
    private TextureView? noProbesView;
    private WatchDogsLightProbes? probes;
    private bool probesShown;
    private WatchDogsEnvironment? environment;
    private WatchDogsProbeLight probeLight = new(new Vector4[11], new Vector3[4]);
    private float hour = float.NaN;
    private bool world;

    internal Buffer For(WatchDogsEnvironment? preset)
    {
        buffer ??= renderer.Device.CreateBuffer(new BufferDescriptor { Size = Bytes, Usage = BufferUsage.Uniform | BufferUsage.CopyDst });
        if (preset != environment)
        {
            environment = preset;
            hour = float.NaN;
        }
        Update();
        return buffer;
    }

    internal override void BeginFrame(CommandEncoder encoder)
    {
        if (buffer is null)
            return;
        Update();
        if (renderer.ShownPasses is WatchDogsSky { Files: { } files })
        {
            // A world opened again reads its files again.
            if (probes?.Files != files)
            {
                probes?.Dispose();
                probes = new(renderer, files);
                // The light groups take in the atlases.
                renderer.CreateLightGroups();
            }
            probes.Update(encoder, renderer.Camera.Eye, probeLight, ProbeValues);
            probesShown = true;
        }
        else if (probesShown)
        {
            // Back to a model, which has none.
            renderer.Queue.WriteBuffer<Vector4>(ProbeValues, 16, [Vector4.Zero]);
            probes?.Relight();
            probesShown = false;
        }
        values[3].W = (float)renderer.SceneTime.TotalSeconds;
        renderer.Queue.WriteBuffer<Vector4>(buffer, 3 * 16, values.AsSpan(3, 1));
    }

    private void Update()
    {
        if (buffer is null || (hour == renderer.Hours && world == renderer.WorldShown))
            return;
        world = renderer.WorldShown;
        probes?.Relight();
        hour = renderer.Hours;
        Array.Clear(values);
        float night = Math.Clamp((MathF.Abs(hour - 12) - 5) / 2, 0, 1);
        values[4] = new(DayCycle.SunDirection(hour, renderer.Sky), DayCycle.Wrap(hour));
        values[5] = new(DayCycle.MoonDirection(hour, renderer.Sky), night);
        values[CityLights] = world ? environment?.CityLights(hour) ?? new Vector4(night) : Vector4.One;
        if (environment?.At(hour) is { } sample)
        {
            var fades = DayCycle.Fades(hour, renderer.Sky);
            values[0] = new(renderer.Key.Sun ? sample.SunFront * fades.Sun : sample.Moon * fades.Moon, 0);
            values[1] = new(sample.AmbientSky, world ? environment.VertexOcclusion(hour) : 1);
            values[2] = new(sample.AmbientGround, 0);
            float contribution = Math.Clamp(sample.ShadowContribution, 0, 1);
            values[3] = new(sample.ExposureScale, contribution, 1 - contribution, 0);
            if (world)
            {
                probeLight = environment.ProbesAt(hour, DayCycle.SunDirection(hour, renderer.Sky), DayCycle.MoonDirection(hour, renderer.Sky),
                    renderer.Key.Sun, new(values[0].X, values[0].Y, values[0].Z));
                environment.Atmosphere(hour, sample.ExposureScale, values.AsSpan(6, WatchDogsEnvironment.AtmosphereVectors));
            }
        }
        else
        {
            values[0] = Vector4.One;
            values[1] = new(.3f, .3f, .3f, 1);
            values[2] = new(.15f);
            values[3] = new(1, 1, 0, 0);
        }
        renderer.Queue.WriteBuffer(buffer, 0, values);
    }

    // The light probes' atlases and where they are (probes.wgsl), past the other games' bindings.
    internal override IEnumerable<BindGroupLayoutEntry> LayoutEntries { get; } =
    [
        .. Enumerable.Range(19, 3).Select(binding => new BindGroupLayoutEntry
        {
            Binding = (uint)binding,
            Visibility = ShaderStage.Fragment,
            Texture = new TextureBindingLayout { SampleType = TextureSampleType.Float, ViewDimension = TextureViewDimension.D3 },
        }),
        new BindGroupLayoutEntry
        {
            Binding = 22,
            Visibility = ShaderStage.Fragment,
            Buffer = new BufferBindingLayout { Type = BufferBindingType.Uniform, MinBindingSize = WatchDogsLightProbes.Bytes },
        },
    ];

    internal override IEnumerable<BindGroupEntry> GroupEntries() =>
    [
        .. Enumerable.Range(0, 3).Select(i => new BindGroupEntry { Binding = (uint)i + 19, TextureView = probes?.Views[i] ?? NoProbes }),
        new BindGroupEntry { Binding = 22, Buffer = ProbeValues, Size = WatchDogsLightProbes.Bytes },
    ];

    // Nought until a world's probes are read: a model is lit without them.
    private Buffer ProbeValues => probeValues ??= renderer.Device.CreateBuffer(new BufferDescriptor
        { Size = WatchDogsLightProbes.Bytes, Usage = BufferUsage.Uniform | BufferUsage.CopyDst });

    private TextureView NoProbes => noProbesView ??= (noProbes = renderer.Device.CreateTexture(new TextureDescriptor
    {
        Usage = TextureUsage.TextureBinding,
        Dimension = TextureDimension.D3,
        Size = new Extent3D(1, 1, 1),
        Format = TextureFormat.RGBA16Float,
        MipLevelCount = 1,
        SampleCount = 1,
    })).CreateView();

    /// <summary>Whether light probes round the camera are still being read.</summary>
    internal bool ReadingProbes => probes?.Busy == true;

    // Its world is exposed and tone-mapped as its own post-process does it (exposure.wgsl, tonemap.wgsl).
    internal override string ToneMapModule => "watchdogs/tonemap";
    internal override string ExposureModule => "watchdogs/exposure";
    internal override bool PostShown => renderer.ShownPasses is WatchDogsSky;

    public override void Dispose()
    {
        buffer?.Destroy();
        probeValues?.Destroy();
        noProbes?.Destroy();
        probes?.Dispose();
    }
}
