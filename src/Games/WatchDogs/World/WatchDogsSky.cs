using System.Numerics;
using HikariHopper.Gpu;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;
using HikariHopper.Textures;

namespace HikariHopper.Games.WatchDogs;

/// <summary>The textures the sky, the water and the halos are drawn with; the clouds' by path.</summary>
internal sealed record WatchDogsSkyTextures(DictionaryTexture? Moon, DictionaryTexture? Water, DictionaryTexture? Halo,
    IReadOnlyDictionary<string, DictionaryTexture?> Clouds)
{
    internal static WatchDogsSkyTextures Read(WatchDogsShaderFiles shaders) => new(
        shaders.Texture(@"graphics\_textures\lights\clear_night_moon_d.xbt")?.Texture,
        shaders.Texture(@"graphics\_textures\water\watercloud_n.xbt")?.Texture,
        shaders.Texture(WatchDogsWorldLights.HaloTexture)?.Texture,
        (shaders.Environment?.CloudSteps ?? []).SelectMany(step => new[] { step.Plane.Lower, step.Plane.Upper, step.Ring.Lower, step.Ring.Upper })
            .Select(layer => layer.Texture).Distinct().ToDictionary(path => path, path => path.Length > 0 ? shaders.Texture(path)?.Texture : null));
}

/// <summary>
/// Watch Dogs' world passes: its sky dome, clouds, sun and moon (sky.wgsl), which its world also reflects and fogs towards;
/// its water; its lamps' halos; and what its frame is exposed and tone-mapped with.
/// </summary>
internal sealed class WatchDogsSky : WorldPasses
{
    private readonly ViewportRenderer renderer;
    private readonly WatchDogsEnvironment? preset;
    private readonly RenderPipeline sky, reflections, water;
    private readonly RenderPipeline? halo;
    private readonly HikariHopper.Gpu.Buffer? haloBuffer;
    private readonly uint haloCount;
    // The bindings with each cloud step's textures, and the step shown.
    private readonly Dictionary<WatchDogsEnvironment.CloudStep, BindGroup> clouds = [];
    private BindGroup lighting;
    private readonly List<Texture> owned = [];
    // The dome of clouds' lower and upper layers, then the ring's.
    private const uint CloudSlots = 4;

    internal WatchDogsSky(ViewportRenderer renderer, WatchDogsEnvironment? preset, Func<string, byte[]?>? files, WatchDogsSkyTextures textures, ReadOnlySpan<Vector4> halos)
    {
        this.renderer = renderer;
        this.preset = preset;
        Files = files;
        var device = renderer.Device;
        var sampler = device.CreateSampler(new SamplerDescriptor
        {
            AddressModeU = AddressMode.Repeat, AddressModeV = AddressMode.Repeat,
            MinFilter = FilterMode.Linear, MagFilter = FilterMode.Linear, MipmapFilter = MipmapFilterMode.Linear,
            LodMaxClamp = 32, MaxAnisotropy = 1,
        });
        var buffer = renderer.Lighting<WatchDogsLighting>().For(preset);
        var bindings = new List<BindGroupLayoutEntry>
        {
            new() { Binding = 0, Visibility = ShaderStage.Fragment, Sampler = new SamplerBindingLayout { Type = SamplerBindingType.Filtering } },
            new() { Binding = WatchDogsMaterial.LightBinding, Visibility = ShaderStage.Fragment | ShaderStage.Vertex,
                Buffer = new BufferBindingLayout { Type = BufferBindingType.Uniform, MinBindingSize = WatchDogsLighting.Bytes } },
        };
        var entries = new List<BindGroupEntry>
        {
            new() { Binding = 0, Sampler = sampler },
            new() { Binding = WatchDogsMaterial.LightBinding, Buffer = buffer, Size = WatchDogsLighting.Bytes },
        };
        for (uint slot = 1; slot <= CloudSlots + 3; slot++)
            bindings.Add(new BindGroupLayoutEntry { Binding = slot, Visibility = ShaderStage.Fragment,
                Texture = new TextureBindingLayout { SampleType = TextureSampleType.Float, ViewDimension = TextureViewDimension.D2 } });
        entries.Add(new BindGroupEntry { Binding = CloudSlots + 1, TextureView = View(textures.Moon) ?? renderer.Clear });
        entries.Add(new BindGroupEntry { Binding = CloudSlots + 2, TextureView = View(textures.Water) ?? renderer.Flat });
        entries.Add(new BindGroupEntry { Binding = CloudSlots + 3, TextureView = View(textures.Halo) ?? renderer.Clear });
        var cloudViews = textures.Clouds.ToDictionary(cloud => cloud.Key, cloud => View(cloud.Value));
        var layout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor { Entries = [.. bindings] });
        BindGroup Group(params string[] names) => device.CreateBindGroup(new BindGroupDescriptor
        {
            Layout = layout,
            Entries = [.. entries, .. names.Select((name, i) => new BindGroupEntry
                { Binding = (uint)i + 1, TextureView = cloudViews.GetValueOrDefault(name) ?? renderer.Clear })],
        });
        foreach (var step in preset?.CloudSteps ?? [])
            clouds[step] = Group(step.Plane.Lower.Texture, step.Plane.Upper.Texture, step.Ring.Lower.Texture, step.Ring.Upper.Texture);
        lighting = clouds.Values.FirstOrDefault() ?? Group("", "", "", "");
        var shader = renderer.LazyModule("watchdogs/sky");
        sky = Pipeline("sky", false);
        reflections = renderer.Gpu.Pipeline("watchdogs/sky-map", () => device.CreateRenderPipelineSync(new RenderPipelineDescriptor
        {
            Layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = [renderer.SceneLayout, layout] }),
            Vertex = new VertexState { Module = shader.Value, EntryPoint = "vs_sky_map", Buffers = [] },
            Primitive = new PrimitiveState { Topology = PrimitiveTopology.TriangleList, CullMode = CullMode.None },
            Fragment = new FragmentState
            {
                Module = shader.Value, EntryPoint = "fs_sky_map",
                Targets = new[] { new ColorTargetState { Format = ViewportRenderer.HdrFormat, WriteMask = ColorWriteMask.All } },
            },
        }));
        water = Pipeline("water", true);
        if (!halos.IsEmpty && textures.Halo is not null)
        {
            var add = new BlendComponent { Operation = BlendOperation.Add, SrcFactor = BlendFactor.One, DstFactor = BlendFactor.One };
            halo = renderer.Gpu.Pipeline("watchdogs/halo", () => device.CreateRenderPipelineSync(new RenderPipelineDescriptor
            {
                Layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = [renderer.SceneLayout, layout] }),
                Vertex = new VertexState
                {
                    Module = shader.Value, EntryPoint = "vs_halo",
                    Buffers = [new VertexBufferLayout
                    {
                        ArrayStride = 64, StepMode = VertexStepMode.Instance,
                        Attributes = [.. Enumerable.Range(0, 4).Select(i => new VertexAttribute
                            { ShaderLocation = (uint)i, Offset = (ulong)i * 16, Format = VertexFormat.Float32x4 })],
                    }],
                },
                Primitive = new PrimitiveState { Topology = PrimitiveTopology.TriangleStrip, CullMode = CullMode.None },
                Fragment = new FragmentState
                {
                    Module = shader.Value, EntryPoint = "fs_halo",
                    Targets = ViewportRenderer.HdrTargets(new ColorTargetState
                    {
                        Format = ViewportRenderer.HdrFormat, Blend = new BlendState { Color = add, Alpha = add },
                        WriteMask = ColorWriteMask.Red | ColorWriteMask.Green | ColorWriteMask.Blue,
                    }),
                },
                DepthStencil = new DepthStencilState
                {
                    Format = ViewportRenderer.DepthFormat, DepthWriteEnabled = OptionalBool.False, DepthCompare = CompareFunction.GreaterEqual,
                },
            }));
            haloCount = (uint)halos.Length / 4;
            haloBuffer = device.CreateBuffer(new BufferDescriptor { Size = (ulong)halos.Length * 16, Usage = BufferUsage.Vertex | BufferUsage.CopyDst });
            renderer.Queue.WriteBuffer(haloBuffer, 0, halos);
        }
        TextureView? View(DictionaryTexture? source)
        {
            if (source is null || renderer.CreateTexture(source) is not var (texture, block))
                return null;
            owned.Add(texture);
            for (int mip = 0; mip < source.MipCount; mip++)
                renderer.WriteLevel(source, texture, block, mip);
            return texture.CreateView();
        }
        RenderPipeline Pipeline(string name, bool writeDepth) => renderer.Gpu.Pipeline("watchdogs/" + name, () => device.CreateRenderPipelineSync(new RenderPipelineDescriptor
        {
            Layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = writeDepth
                ? [renderer.SceneLayout, layout, renderer.LightLayout!] : [renderer.SceneLayout, layout] }),
            Vertex = new VertexState { Module = shader.Value, EntryPoint = "vs_" + name, Buffers = [] },
            Primitive = new PrimitiveState { Topology = PrimitiveTopology.TriangleList, CullMode = CullMode.None },
            Fragment = new FragmentState
            {
                Module = shader.Value, EntryPoint = "fs_" + name,
                Targets = ViewportRenderer.HdrTargets(new ColorTargetState { Format = ViewportRenderer.HdrFormat, WriteMask = ColorWriteMask.All }),
            },
            DepthStencil = new DepthStencilState
            {
                Format = ViewportRenderer.DepthFormat, DepthWriteEnabled = writeDepth ? OptionalBool.True : OptionalBool.False,
                DepthCompare = writeDepth ? CompareFunction.GreaterEqual : CompareFunction.Always,
            },
        }));
    }

    /// <summary>The game's files, which the light probes are read from.</summary>
    internal Func<string, byte[]?>? Files { get; }

    internal override bool HasSky => true;
    internal override bool HasOpenWater => renderer.Camera.Eye.Z > 59;
    internal override bool HasReflections => true;

    internal override bool Prepare(CommandEncoder encoder)
    {
        if (preset?.CloudsAt(renderer.Hours) is { } step)
            lighting = clouds[step];
        return true;
    }

    internal override void DrawReflections(RenderPassEncoder pass)
    {
        pass.SetPipeline(reflections);
        pass.SetBindGroup(0, renderer.SceneGroup);
        pass.SetBindGroup(1, lighting);
        pass.Draw(3);
    }

    // The filmic curve the engine sends its tone map (Hable's, his own values), white at the preset's white point.
    internal override ToneMapVisuals ToneMap => toneMap ??= Hable(preset?.WhitePoint ?? 4);
    private ToneMapVisuals? toneMap;

    private static ToneMapVisuals Hable(float white)
    {
        var curve = new Filmic(.22f, .3f, .1f, .2f, .01f, .3f, white);
        return ToneMapVisuals.GameDefaults with { Bright = curve, Dark = curve };
    }

    internal override bool WriteExposure(Span<Vector4> values, float tweak)
    {
        var exposure = preset?.ExposureAt(renderer.Hours) ?? new(.18f, 0, 0, 1);
        values[4] = new(exposure.Target, exposure.Minimum, exposure.Maximum, exposure.Speed);
        values[5] = new(preset?.WhitePoint ?? 4, tweak, 0, 0);
        return true;
    }

    // The game's bloom keeps the light past its threshold, scaled by its intensity. The engine's bright pass works on
    // luminance over the white point, and its tone map adds a quarter of it by the intensity.
    internal override Vector4? Bloom
    {
        get
        {
            var (threshold, intensity) = preset?.BloomAt(renderer.Hours) ?? (2, 0);
            float white = preset?.WhitePoint ?? 4;
            return new Vector4(threshold / white, 4 * white * intensity, 1, 0);
        }
    }

    internal override void DrawSky(RenderPassEncoder pass)
    {
        pass.SetPipeline(sky);
        pass.SetBindGroup(0, renderer.SceneGroup);
        pass.SetBindGroup(1, lighting);
        pass.Draw(3);
    }

    internal override void DrawWater(RenderPassEncoder pass)
    {
        pass.SetPipeline(water);
        pass.SetBindGroup(0, renderer.SceneGroup);
        pass.SetBindGroup(1, lighting);
        pass.SetBindGroup(2, renderer.LightGroup!);
        pass.Draw(6);
    }

    internal override RenderPassEncoder DrawBeforeBlended(RenderPassEncoder pass, CommandEncoder encoder, bool depthCopied)
    {
        if (halo is not null)
        {
            pass.SetPipeline(halo);
            pass.SetBindGroup(0, renderer.SceneGroup);
            pass.SetBindGroup(1, lighting);
            pass.SetVertexBuffer(0, haloBuffer!);
            pass.Draw(4, haloCount);
        }
        return pass;
    }

    public override void Dispose()
    {
        haloBuffer?.Destroy();
        foreach (var texture in owned)
            texture.Destroy();
    }
}
