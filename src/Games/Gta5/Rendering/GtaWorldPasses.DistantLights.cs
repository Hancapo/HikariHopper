using System.Numerics;
using System.Runtime.InteropServices;
using HikariHopper.Gpu;
using HikariHopper.Textures;
using Buffer = HikariHopper.Gpu.Buffer;
using HikariHopper.Rendering;

namespace HikariHopper.Games.Gta5.Rendering;

// GTA V's distant LOD lights over its world (Gta5/distant_lights.wgsl), drawn as the game draws them: after the world's
// blended surfaces and before the coronas, added into the HDR target, tested against the scene's depth. Only with a
// GTA V sky shown, once the world has given them with its coronas (ShowWorldCoronas); only the lights of the maps the
// game has streamed in where the camera is, and only between the hours they fade in and out over. And the traffic's distant
// lights (GtaTrafficLights), laid out again each frame, drawn just before them in the same pass.
internal sealed partial class GtaWorldPasses
{
    private Buffer? distantLights, distantUniforms;
    private HikariHopper.Gpu.Texture[] distantTextures = [];
    private TextureView? distantView, waterNoiseView;
    private BindGroupLayout? distantLayout;
    private BindGroup? distantGroup;
    private Sampler? distantSampler, distantNoiseSampler;
    private RenderPipeline? distantPipeline;
    private GtaDistantLights? distantData;
    private readonly List<(int First, int Count)> distantRuns = [];
    private readonly Vector4[] distantValues = new Vector4[DistantFrameBytes / 16];

    // The traffic's: its roads, the frame's lights and their buffer, its own frame and group.
    private GtaTrafficLights? trafficData;
    private readonly List<GtaDistantLights.Light> trafficLights = [];
    private Buffer? trafficBuffer, trafficUniforms;
    private BindGroup? trafficGroup;
    private readonly Vector4[] trafficValues = new Vector4[DistantFrameBytes / 16];

    // Gta5/distant_lights.wgsl's DistantFrame.
    private const int DistantFrameBytes = 7 * 16;

    /// <summary>The distant LOD lights drawn in the last frame; for tests.</summary>
    internal int WorldDistantLightsDrawn { get; private set; }

    /// <summary>The traffic's distant lights drawn in the last frame; for tests.</summary>
    internal int WorldTrafficLightsDrawn { get; private set; }

    // The distant lights the coronas' data brings, up once: their lights and the two textures they're drawn with.
    private void ShowDistantLights(GtaCoronaData data)
    {
        ClearDistantLights();
        bool lods = data.Distant is { Lights.Length: > 0 }, traffic = data.Traffic is { Groups.Length: > 0 };
        if (!lods && !traffic)
            return;
        var owned = new List<HikariHopper.Gpu.Texture>();
        TextureView Own(DictionaryTexture? source, TextureView fallback)
        {
            if (source is null || renderer.CreateTexture(source) is not var (texture, block))
                return fallback;
            for (int level = 0; level < source.MipCount; level++)
                renderer.WriteLevel(source, texture, block, level);
            owned.Add(texture);
            return texture.CreateView();
        }
        // Without its texture a sprite is nothing; without the noise, steady.
        distantView = Own(data.DistantLight, renderer.Clear!);
        waterNoiseView = Own(data.WaterNoise, renderer.White!);
        distantTextures = [.. owned];
        if (lods && data.Distant is { } lights)
        {
            distantLights = device.CreateBuffer(new BufferDescriptor
            {
                Size = (ulong)lights.Lights.Length * GtaDistantLights.Light.Bytes,
                Usage = BufferUsage.Storage | BufferUsage.CopyDst,
            });
            queue.WriteBuffer(distantLights, 0, MemoryMarshal.AsBytes(lights.Lights.AsSpan()));
            distantData = lights;
        }
        if (traffic)
        {
            trafficBuffer = device.CreateBuffer(new BufferDescriptor
            {
                Size = (ulong)GtaTrafficLights.Capacity * GtaDistantLights.Light.Bytes,
                Usage = BufferUsage.Storage | BufferUsage.CopyDst,
            });
            trafficData = data.Traffic;
        }
    }

    // Their GPU memory goes now, not whenever the handles are collected.
    private void ClearDistantLights()
    {
        foreach (HikariHopper.Gpu.Texture texture in distantTextures)
            texture.Destroy();
        distantTextures = [];
        distantView = waterNoiseView = null;
        distantLights?.Destroy();
        distantLights = null;
        distantGroup = null;
        distantData = null;
        WorldDistantLightsDrawn = 0;
        trafficBuffer?.Destroy();
        trafficBuffer = null;
        trafficGroup = null;
        trafficData = null;
        trafficLights.Clear();
        WorldTrafficLightsDrawn = 0;
    }

    /// <summary>
    /// The distant lights' pipeline. With <paramref name="prepare"/>, it only starts compiling in the background, for when
    /// a world's distant lights are drawn.
    /// </summary>
    internal void CreateDistantLightsPipeline(bool prepare = false)
    {
        if (distantPipeline is not null)
            return;
        BindGroupLayoutEntry Map(uint binding) => new()
        {
            Binding = binding,
            Visibility = ShaderStage.Fragment,
            Texture = new TextureBindingLayout { SampleType = TextureSampleType.Float, ViewDimension = TextureViewDimension.D2 },
        };
        BindGroupLayoutEntry Filtering(uint binding) => new()
        {
            Binding = binding,
            Visibility = ShaderStage.Fragment,
            Sampler = new SamplerBindingLayout { Type = SamplerBindingType.Filtering },
        };
        distantLayout ??= device.CreateBindGroupLayout(new BindGroupLayoutDescriptor
        {
            Entries =
            [
                new BindGroupLayoutEntry
                {
                    Binding = 0,
                    Visibility = ShaderStage.Vertex,
                    Buffer = new BufferBindingLayout { Type = BufferBindingType.Uniform, MinBindingSize = GtaSky.Bytes },
                },
                new BindGroupLayoutEntry
                {
                    Binding = 1,
                    Visibility = ShaderStage.Vertex | ShaderStage.Fragment,
                    Buffer = new BufferBindingLayout { Type = BufferBindingType.Uniform, MinBindingSize = DistantFrameBytes },
                },
                new BindGroupLayoutEntry
                {
                    Binding = 2,
                    Visibility = ShaderStage.Vertex,
                    Buffer = new BufferBindingLayout { Type = BufferBindingType.ReadOnlyStorage, MinBindingSize = GtaDistantLights.Light.Bytes },
                },
                Map(3),
                Map(4),
                Filtering(5),
                Filtering(6),
            ],
        });
        Lazy<ShaderModule> shader = new(() => device.CreateShaderModuleWGSL(new ShaderModuleWGSLDescriptor
        {
            Label = "gta5/distant-lights",
            Code = ViewportRenderer.Module("gta5/distant-lights"),
        }));
        PipelineLayout layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = [renderer.SceneLayout, distantLayout] });
        // Added (ONE + ONE), over whatever's there; the HDR target's alpha, the sky's cover, is left as it is.
        var add = new BlendComponent { Operation = BlendOperation.Add, SrcFactor = BlendFactor.One, DstFactor = BlendFactor.One };
        distantPipeline = renderer.Compile("gta-distant-lights", () => new RenderPipelineDescriptor
        {
            Layout = layout,
            Vertex = new VertexState { Module = shader.Value, EntryPoint = "vs_distant_light" },
            Primitive = new PrimitiveState { Topology = PrimitiveTopology.TriangleStrip, CullMode = CullMode.None },
            Fragment = new FragmentState
            {
                Module = shader.Value,
                EntryPoint = "fs_distant_light",
                Targets = new[] { new ColorTargetState { Format = ViewportRenderer.HdrFormat, Blend = new BlendState { Color = add, Alpha = add }, WriteMask = ColorWriteMask.Red | ColorWriteMask.Green | ColorWriteMask.Blue } },
            },
            // Tested against the scene (less-equal, the depth reversed), writing none.
            DepthStencil = new DepthStencilState { Format = ViewportRenderer.DepthFormat, DepthWriteEnabled = OptionalBool.False, DepthCompare = CompareFunction.GreaterEqual },
        }, prepare);
        if (prepare)
        {
            distantPipeline = null;
            return;
        }
        distantUniforms ??= device.CreateBuffer(new BufferDescriptor { Size = DistantFrameBytes, Usage = BufferUsage.Uniform | BufferUsage.CopyDst });
        trafficUniforms ??= device.CreateBuffer(new BufferDescriptor { Size = DistantFrameBytes, Usage = BufferUsage.Uniform | BufferUsage.CopyDst });
        Sampler Linear(AddressMode address) => device.CreateSampler(new SamplerDescriptor
        {
            AddressModeU = address,
            AddressModeV = address,
            AddressModeW = address,
            MagFilter = FilterMode.Linear,
            MinFilter = FilterMode.Linear,
            MipmapFilter = MipmapFilterMode.Linear,
            LodMinClamp = 0,
            LodMaxClamp = 32,
            MaxAnisotropy = 1,
        });
        // The sprite's texture clamped, the noise wrapping.
        distantSampler ??= Linear(AddressMode.ClampToEdge);
        distantNoiseSampler ??= Linear(AddressMode.Repeat);
    }

    /// <summary>
    /// The distant lights' frame (Gta5/distant_lights.wgsl's DistantFrame), from visualsettings.dat's distantlights.*
    /// settings and the timecycle, for a camera at <paramref name="eye"/> at <paramref name="hours"/>.
    /// </summary>
    internal static void WriteDistantFrame(Span<Vector4> values, GtaCoronaVisuals visuals, float hours, Vector3 eye, Vector3 right, Vector3 up,
        Vector3 forward, float tanHalfHorizontal, double milliseconds, TimecycleSample sample)
    {
        // Doubled once the camera is sizeDist above sizeDistStart (by the file's values, anywhere above the sea).
        float grow = 1 + Math.Clamp((eye.Z - visuals.DistantLightSizeDistStart) / MathF.Max(visuals.DistantLightSizeDist, 1e-6f), 0, 1);
        float diameter = visuals.DistantLightSize * 2 * grow;
        float upK = tanHalfHorizontal / (1024 / MathF.Max(visuals.DistantLightSizeMin, 1e-6f) / MathF.Max(visuals.DistantLightSizeUpscale, 1e-6f) * diameter);
        float hdr = visuals.DistantLightHdrIntensity * sample.GetOr("sprite_brightness", 1);
        float twinkle = visuals.DistantLightTwinkleAmount * sample.GetOr("sprite_distant_light_twinkle", 1);
        float time = (float)(milliseconds * visuals.DistantLightTwinkleSpeed / 256 % 4096);
        float others = MathF.Round(GtaDistantLights.HourFade(hours, visuals.DistantLightHours.X, visuals.DistantLightHours.Y) * 255);
        float street = MathF.Round(GtaDistantLights.HourFade(hours, visuals.DistantStreetLightHours.X, visuals.DistantStreetLightHours.Y) * 255);
        values[0] = new Vector4(right, diameter);
        values[1] = new Vector4(up, upK);
        values[2] = new Vector4(forward, hdr);
        values[3] = new Vector4(eye, time);
        values[4] = new Vector4(0, visuals.LodLightCoronaRange.Y, visuals.LodLightCoronaRange.Z, visuals.DistantLightFlicker);
        values[5] = new Vector4(others, street, twinkle, 0);
        values[6] = Vector4.Zero;
    }

    /// <summary>
    /// The traffic's frame: as the distant LOD lights' (<see cref="WriteDistantFrame"/>), but from 400 m (the game's
    /// carLightFadeInStart), fading in over the next 600 m, its HDR intensity carlight.HDRIntensity's, and the hour's fade
    /// already in the lights' colours.
    /// </summary>
    internal static void WriteTrafficFrame(Span<Vector4> values, GtaCoronaVisuals visuals, float hours, Vector3 eye, Vector3 right, Vector3 up,
        Vector3 forward, float tanHalfHorizontal, double milliseconds, TimecycleSample sample)
    {
        WriteDistantFrame(values, visuals, hours, eye, right, up, forward, tanHalfHorizontal, milliseconds, sample);
        values[2].W = visuals.TrafficHdrIntensity * sample.GetOr("sprite_brightness", 1);
        values[4].X = 400;
        values[5] = values[5] with { X = 255, Y = 255 };
        values[6] = new Vector4(1, 400, 600, 0);
    }

    /// <summary>
    /// The traffic's and the distant LOD lights, added over the world; nothing without a GTA V sky, by day, or with none
    /// to draw.
    /// </summary>
    private void DrawWorldDistantLights(CommandEncoder encoder)
    {
        WorldDistantLightsDrawn = WorldTrafficLightsDrawn = 0;
        if (!renderer.WorldShown || worldSky is null || coronaData is not { } data || renderer.HdrDepthView is null || distantView is null)
            return;
        GtaCoronaVisuals visuals = data.Visuals;
        float others = GtaDistantLights.HourFade(renderer.Hours, visuals.DistantLightHours.X, visuals.DistantLightHours.Y);
        float street = GtaDistantLights.HourFade(renderer.Hours, visuals.DistantStreetLightHours.X, visuals.DistantStreetLightHours.Y);
        Vector3 eye = renderer.Camera.Eye;
        distantRuns.Clear();
        if (distantData is { } lights && distantLights is not null && (others > 0 || street > 0))
            lights.Streamed(eye, distantRuns);
        trafficLights.Clear();
        if (trafficData is { } traffic && trafficBuffer is not null && others > 0)
        {
            Vector3 right = renderer.Camera.Right, up = renderer.Camera.Up, forward = renderer.Camera.Forward;
            float tanY = OrbitCamera.TanHalf, tanX = tanY * renderer.Aspect;
            // A sphere the view can see: in front of the camera and within the frustum's sides, widened by its radius.
            bool InView(Vector3 centre, float radius)
            {
                Vector3 offset = centre - eye;
                float z = Vector3.Dot(offset, forward);
                if (z < -radius)
                    return false;
                float x = MathF.Abs(Vector3.Dot(offset, right)), y = MathF.Abs(Vector3.Dot(offset, up));
                return x <= z * tanX + radius * MathF.Sqrt(1 + tanX * tanX) && y <= z * tanY + radius * MathF.Sqrt(1 + tanY * tanY);
            }
            traffic.Layout(trafficLights, visuals, eye, renderer.SceneTime.TotalSeconds, renderer.Hours, InView);
        }
        if (distantRuns.Count == 0 && trafficLights.Count == 0)
            return;
        CreateDistantLightsPipeline();
        BindGroup Group(Buffer uniforms, Buffer lightBuffer, ulong lightBytes) => device.CreateBindGroup(new BindGroupDescriptor
        {
            Layout = distantLayout!,
            Entries =
            [
                new BindGroupEntry { Binding = 0, Buffer = skyUniforms!, Size = GtaSky.Bytes },
                new BindGroupEntry { Binding = 1, Buffer = uniforms, Size = DistantFrameBytes },
                new BindGroupEntry { Binding = 2, Buffer = lightBuffer, Size = lightBytes },
                new BindGroupEntry { Binding = 3, TextureView = distantView! },
                new BindGroupEntry { Binding = 4, TextureView = waterNoiseView! },
                new BindGroupEntry { Binding = 5, Sampler = distantSampler! },
                new BindGroupEntry { Binding = 6, Sampler = distantNoiseSampler! },
            ],
        });
        RenderPassEncoder pass = encoder.BeginRenderPass(new RenderPassDescriptor
        {
            ColorAttachments = [new RenderPassColorAttachment { View = renderer.HdrView!, LoadOp = LoadOp.Load, StoreOp = StoreOp.Store }],
            DepthStencilAttachment = new RenderPassDepthStencilAttachment { View = renderer.HdrDepthView, DepthLoadOp = LoadOp.Load, DepthStoreOp = StoreOp.Store },
        });
        pass.SetPipeline(distantPipeline!);
        pass.SetBindGroup(0, renderer.SceneGroup);
        // The traffic first, as the game draws it.
        if (trafficLights.Count > 0)
        {
            trafficGroup ??= Group(trafficUniforms!, trafficBuffer!, (ulong)GtaTrafficLights.Capacity * GtaDistantLights.Light.Bytes);
            WriteTrafficFrame(trafficValues, visuals, renderer.Hours, eye, renderer.Camera.Right, renderer.Camera.Up, renderer.Camera.Forward, OrbitCamera.TanHalf * renderer.Aspect,
                renderer.SceneTime.TotalMilliseconds, renderer.TimecycleSample);
            queue.WriteBuffer(trafficUniforms!, 0, (ReadOnlySpan<Vector4>)trafficValues);
            queue.WriteBuffer(trafficBuffer!, 0, MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(trafficLights)));
            pass.SetBindGroup(1, trafficGroup);
            pass.Draw(4, (uint)trafficLights.Count);
            WorldTrafficLightsDrawn = trafficLights.Count;
        }
        if (distantRuns.Count > 0)
        {
            distantGroup ??= Group(distantUniforms!, distantLights!, (ulong)distantData!.Lights.Length * GtaDistantLights.Light.Bytes);
            WriteDistantFrame(distantValues, visuals, renderer.Hours, eye, renderer.Camera.Right, renderer.Camera.Up, renderer.Camera.Forward, OrbitCamera.TanHalf * renderer.Aspect,
                renderer.SceneTime.TotalMilliseconds, renderer.TimecycleSample);
            queue.WriteBuffer(distantUniforms!, 0, (ReadOnlySpan<Vector4>)distantValues);
            pass.SetBindGroup(1, distantGroup);
            foreach (var (first, count) in distantRuns)
            {
                pass.Draw(4, (uint)count, 0, (uint)first);
                WorldDistantLightsDrawn += count;
            }
        }
        pass.End();
    }
}
