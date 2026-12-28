using System.Numerics;
using HikariHopper.Gpu;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;
using HikariHopper.Textures;
using Witfury.Assets;

namespace HikariHopper.Games.Witness;

/// <summary>What the island's frame is drawn with, from the settings the game ships (All, sky and tone_mapping.variables).</summary>
internal sealed record WitnessSettings(VariablesFile All, VariablesFile Sky, VariablesFile Tone)
{
    private const string SkySection = "render/sky", ToneSection = "render/tone_mapping";

    public static WitnessSettings Read(WitnessFiles files) =>
        new(files.Variables("All.variables"), files.Variables("sky.variables"), files.Variables("tone_mapping.variables"));

    public float InSky(string name, float fallback) => Sky.Number(SkySection, name, fallback);

    public float InTone(string name, float fallback) => Tone.Number(ToneSection, name, fallback);

    /// <summary>A colour of the sky's, sRGB in the file, as light.</summary>
    public Vector3 SkyLight(string name, Vector3 fallback) => InSky("brightness", 16) * new Vector3(
        Linear(InSky(name + "_x", fallback.X)), Linear(InSky(name + "_y", fallback.Y)), Linear(InSky(name + "_z", fallback.Z)));

    public Vector3 Sun => Vector3.Normalize(new(All.Number("misc", "sun_x", 1), All.Number("misc", "sun_y", -.3f), All.Number("misc", "sun_z", .88f)));

    public Vector2 Wind => new(All.Number("misc", "wind_x", -.1f), All.Number("misc", "wind_y", -.1f));

    /// <summary>The colour map's scale over the island, then its offset.</summary>
    public Vector4 ColourMap => new(All.Number("terrain", "scale", .001395089f), 0, All.Number("terrain", "offset_x", .5460377f),
        All.Number("terrain", "offset_y", .4347101f));

    internal static float Linear(float value)
    {
        value = Math.Clamp(value, 0, 1);
        return value <= .04045f ? value / 12.92f : MathF.Pow((value + .055f) / 1.055f, 2.4f);
    }
}

/// <summary>
/// The Witness' world passes: its sky (Witness/sky.hlsl), which its world also fogs towards; the light probe near the
/// camera; and what its frame is exposed and tone-mapped with. Its sun never moves.
/// </summary>
internal sealed class WitnessWorldPasses : WorldPasses
{
    // The sun's light; the game keeps it in its code.
    private const float SunLight = 32;

    private readonly ViewportRenderer renderer;
    private readonly WitnessSettings settings;
    private readonly RenderPipeline sky, reflections;
    private readonly BindGroup empty;
    private readonly WitnessProbes probes;
    private readonly Texture? colourMap;
    private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();

    internal WitnessWorldPasses(ViewportRenderer renderer, WitnessSettings settings, WitnessLightmaps lightmaps, DictionaryTexture? colours,
        WitnessFiles files, IReadOnlyList<WitnessProbe> probes)
    {
        this.renderer = renderer;
        this.settings = settings;
        Lightmaps = lightmaps;
        this.probes = new WitnessProbes(renderer, files, probes);
        if (colours is not null && renderer.CreateTexture(colours) is var (texture, block))
        {
            for (int mip = 0; mip < colours.MipCount; mip++)
                renderer.WriteLevel(colours, texture, block, mip);
            colourMap = texture;
            TextureFormat stored = texture.GetFormat();
            ColourMap = texture.CreateView(new TextureViewDescriptor
            {
                Format = stored == TextureFormat.BC1RGBAUnorm ? TextureFormat.BC1RGBAUnormSrgb : stored,
                Dimension = TextureViewDimension.D2,
                MipLevelCount = texture.GetMipLevelCount(),
                ArrayLayerCount = 1,
                Aspect = TextureAspect.All,
            });
        }
        var shader = renderer.LazyModule("witness/sky");
        var device = renderer.Device;
        // The light's group is the third; the sky binds nothing in the second.
        BindGroupLayout nothing = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor { Entries = [] });
        empty = device.CreateBindGroup(new BindGroupDescriptor { Layout = nothing, Entries = [] });
        BindGroupLayout[] layouts = [renderer.SceneLayout, nothing, renderer.LightLayout!];
        sky = renderer.Gpu.Pipeline("witness/sky", () => device.CreateRenderPipelineSync(new RenderPipelineDescriptor
        {
            Layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = layouts }),
            Vertex = new VertexState { Module = shader.Value, EntryPoint = "vs_sky", Buffers = [] },
            Primitive = new PrimitiveState { Topology = PrimitiveTopology.TriangleList, CullMode = CullMode.None },
            Fragment = new FragmentState
            {
                Module = shader.Value, EntryPoint = "fs_sky",
                Targets = ViewportRenderer.HdrTargets(new ColorTargetState { Format = ViewportRenderer.HdrFormat, WriteMask = ColorWriteMask.All }),
            },
            DepthStencil = new DepthStencilState { Format = ViewportRenderer.DepthFormat, DepthWriteEnabled = OptionalBool.False, DepthCompare = CompareFunction.Always },
        }));
        reflections = renderer.Gpu.Pipeline("witness/sky-map", () => device.CreateRenderPipelineSync(new RenderPipelineDescriptor
        {
            Layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = layouts }),
            Vertex = new VertexState { Module = shader.Value, EntryPoint = "vs_sky", Buffers = [] },
            Primitive = new PrimitiveState { Topology = PrimitiveTopology.TriangleList, CullMode = CullMode.None },
            Fragment = new FragmentState
            {
                Module = shader.Value, EntryPoint = "fs_sky_map",
                Targets = new[] { new ColorTargetState { Format = ViewportRenderer.HdrFormat, WriteMask = ColorWriteMask.All } },
            },
        }));
    }

    internal WitnessLightmaps Lightmaps { get; }

    internal TextureView? ColourMap { get; }

    /// <summary>The light probe's cube near the camera; null for none.</summary>
    internal TextureView? Probe => probes.View;

    internal override bool HasSky => true;

    internal override KeyLight? KeyAt(float hours, SkyPath? path) => settings.Sun is { } sun ? new KeyLight(sun, true) : null;

    internal override bool Prepare(CommandEncoder encoder) => true;

    /// <summary>What changes with the camera, before the frame's lighting is written.</summary>
    internal void BeginFrame()
    {
        if (probes.Update(renderer.Camera.Eye))
            renderer.CreateLightGroups();
    }

    /// <summary>Its part of the frame's values (Witness/frame.hlsl's WitnessFrame).</summary>
    internal void WriteFrame(Span<Vector4> values)
    {
        values[0] = new(settings.SkyLight("fog_color", new(.45f, .62f, .72f)), settings.InSky("fog_start", 64));
        values[1] = new(settings.SkyLight("fog_sun_color", new(.412214f, .503817f, .587786f)), settings.InSky("fog_density", .001027f));
        values[2] = new(settings.SkyLight("fog_sky_color", new(.21374f, .40458f, .519084f)), settings.InSky("fog_sky_blend", 23.054054f));
        values[3] = new(new Vector3(SunLight), 1);
        values[5] = settings.ColourMap;
        values[6] = new(settings.Wind, 0, (float)clock.Elapsed.TotalSeconds);
        values[7] = probes.Values;
    }

    internal override void DrawSky(RenderPassEncoder pass) => Draw(pass, sky);

    internal override bool HasReflections => true;

    internal override void DrawReflections(RenderPassEncoder pass) => Draw(pass, reflections);

    private void Draw(RenderPassEncoder pass, RenderPipeline pipeline)
    {
        pass.SetPipeline(pipeline);
        pass.SetBindGroup(0, renderer.SceneGroup);
        pass.SetBindGroup(1, empty);
        pass.SetBindGroup(2, renderer.LightGroup!);
        pass.Draw(3);
    }

    internal override ToneMapVisuals ToneMap => toneMap ??= Curve();
    private ToneMapVisuals? toneMap;

    private float White => settings.InTone("Filmic_W", 32);

    private ToneMapVisuals Curve()
    {
        var curve = new Filmic(settings.InTone("Filmic_A", .15f), settings.InTone("Filmic_B", .5f), settings.InTone("Filmic_C", .1f),
            settings.InTone("Filmic_D", .1f), settings.InTone("Filmic_E", .02f), settings.InTone("Filmic_F", .6f), White);
        return ToneMapVisuals.GameDefaults with { Bright = curve, Dark = curve };
    }

    internal override bool WriteExposure(Span<Vector4> values, float tweak)
    {
        values[4] = new(settings.InTone("key_value", .22f), settings.InTone("change_rate", 1.25f), settings.InTone("min_luminance", .1f),
            settings.InTone("max_luminance", 1));
        values[5] = new(tweak, 0, 0, 0);
        return true;
    }

    // The whole frame, blurred: the bright pass divides by the curve's white and the tone map takes a quarter, so this
    // leaves the frame's own light, which the grade curves and weighs as the game's bloom is (Witness/tonemap.hlsl).
    internal override Vector4? Bloom => new Vector4(0, 4 * White, 1e6f, 0);

    public override void Dispose()
    {
        colourMap?.Destroy();
        probes.Dispose();
        Lightmaps.Destroy();
    }
}
