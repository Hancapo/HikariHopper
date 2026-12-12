using System.Numerics;
using System.Runtime.InteropServices;
using HikariHopper.Gpu;
using Buffer = HikariHopper.Gpu.Buffer;
using Texture = HikariHopper.Gpu.Texture;
using HikariHopper.Rendering;
using HikariHopper.Games.Gta5.Files;
using HikariHopper.Games.Gta5.Rendering.Families;

namespace HikariHopper.Games.Gta5.Rendering;

// GTA V's water waves (Gta5/water_waves.wgsl), simulated every frame on the GPU as the game simulates them: a field of
// heights and velocities, 256 by 256 cells of two metres, over the 512 metres around the camera, its corner following the
// camera two metres at a time. Two of each field, one read while the other is written; the heights the water reads
// (light group, binding 15) copied out of them each frame. Within that square, the open water's quads (water.xml's) are
// drawn as the game draws them there: a grid of two-metre cells over each, clipped to it (a triangle's rows to its diagonal), its corners raised by the
// heights, pushed sideways by their slope and lit by it (Gta5/water.wgsl's vs_gta_water_grid); the quads' flat
// surfaces leave that square to them.
internal sealed partial class GtaLighting
{
    private const int WaveCells = 256;
    private const float WaveCellSize = 2, WaveExtent = WaveCells * WaveCellSize;
    private const TextureFormat WaveFormat = TextureFormat.R32Float;
    private const int WaveUniformBytes = 48, WaveQuadBytes = 32, WaterPatchBytes = 80, MaxWaterPatches = 256;
    // The world's bounds the deep ocean's scale is taken from (the game's world extents for its map).
    private const float WorldMinX = -4000, WorldMaxX = 4500, WorldMinY = -4000, WorldMaxY = 8000;
    private readonly Texture?[] waveHeight = new Texture?[2], waveVelocity = new Texture?[2];
    // The wet map, read while the other is written, and the foam made from it that the water and the shore's foam read
    // (binding 16). The foam in half floats, not the game's eight bits: the shore's foam slides its texture by it, and
    // in eight bits it steps up and down the beach a few centimetres at a time as the foam fades.
    private const TextureFormat WetFormat = TextureFormat.RG32Float, FoamFormat = TextureFormat.R16Float;
    private readonly Texture?[] waveWet = new Texture?[2];
    private Texture? waveFoam;
    private TextureView? waveFoamView;
    private Buffer? wetUniforms;
    private BindGroupLayout? wetLayout;
    private RenderPipeline? wetPipeline, foamPipeline;
    private readonly float[] wetValues = new float[4];
    private Texture? waveHeightOut;
    private TextureView? waveHeightOutView;
    private Buffer? waveUniforms, waveShoreQuads, waveCalmingQuads, waterPatches;
    private BindGroupLayout? waveLayout, waterPatchLayout;
    private RenderPipeline? waveVelocityPipeline, waveHeightPipeline, waveShorePipeline, waveCalmingPipeline, waterGridPipeline;
    private BindGroup? waterPatchGroup;
    private Sampler? waveWrap;
    private int waveCurrent;
    private double waveClock = double.NaN;
    private Vector2 waveBase;
    private bool waveBaseSet;

    // The water.xml quads drawn this frame, for the grid over them (DrawWaterGrid).
    private readonly List<(GtaWaterQuad Quad, BindGroup Material)> waterQuads = [];

    /// <summary>A sky's shown: the waves start again from its weather, and the ripples' groups are made again for its noise.</summary>
    internal void WaterSkyShown()
    {
        waveBaseSet = false;
        waterRippleGroups = null;
    }
    private readonly Random waveRandom = new();
    private readonly float[] waveValues = new float[WaveUniformBytes / sizeof(float)];
    private readonly List<(int First, int Cells)> waterPatchDraws = [];
    private readonly List<BindGroup> waterPatchMaterials = [];
    // The passes' groups and views, made once for what they bind and kept: made every frame and dropped, they're freed
    // only by their finalizers, which an app that allocates little may not run for minutes, and the bind groups'
    // descriptors ran out (a crash after a while in a world, at a high frame rate). Let go of with the fields, or when
    // the world's textures or quads have changed often enough to fill them.
    private readonly Dictionary<(Texture Height, Texture Velocity, TextureView Texture, Buffer Quads), BindGroup> waveGroups = [];
    private readonly Dictionary<Texture, BindGroup> wetGroups = [];
    private readonly Dictionary<Texture, TextureView> waveViews = [];
    private const int WaveGroupsKept = 32;
    private readonly float[] waterPatchValues = new float[MaxWaterPatches * WaterPatchBytes / sizeof(float)];

    /// <summary>Whether the waves were stepped on this frame: the open water near the camera is drawn as their grid.</summary>
    private bool WavesShown { get; set; }

    /// <summary>Whether the waves are simulated: a world with a GTA V sky that brought their textures and quads.</summary>
    private bool WavesSimulated => renderer.WorldShown && Gta?.WorldSky is { WaveTextures: not null, Waves: not null };

    /// <summary>The waves' square's corner for the camera now: the camera to two metres, less half the square.</summary>
    private Vector2 WaveCorner()
    {
        Vector3 eye = renderer.Camera.Eye;
        return new Vector2(MathF.Floor(eye.X / WaveCellSize) * WaveCellSize - WaveExtent / 2, MathF.Floor(eye.Y / WaveCellSize) * WaveCellSize - WaveExtent / 2);
    }

    /// <summary>The waves' heights, for tests; null before the light groups are made.</summary>
    internal Texture? WaveHeights => waveHeightOut;

    /// <summary>The field's corner on the map, its square's south-west; what the light uniform gives the water.</summary>
    internal Vector2 WaveBase => waveBase;

    /// <summary>The foam over the waves' square for the water and the shore's foam to read; made with the waves' fields.</summary>
    private TextureView WaveFoamView()
    {
        WaveHeightView();
        return waveFoamView!;
    }

    /// <summary>The waves' heights for the water to read; made, level, before the first step.</summary>
    private TextureView WaveHeightView()
    {
        if (waveHeightOutView is not null)
            return waveHeightOutView;
        Texture Field() => device.CreateTexture(new TextureDescriptor
        {
            Usage = TextureUsage.RenderAttachment | TextureUsage.TextureBinding | TextureUsage.CopySrc | TextureUsage.CopyDst,
            Dimension = TextureDimension.D2,
            Size = new Extent3D(WaveCells, WaveCells, 1),
            Format = WaveFormat,
            MipLevelCount = 1,
            SampleCount = 1,
        });
        for (int i = 0; i < 2; i++)
        {
            waveHeight[i] = Field();
            waveVelocity[i] = Field();
        }
        waveHeightOut = Field();
        waveHeightOutView = waveHeightOut.CreateView();
        Texture Map(TextureFormat format) => device.CreateTexture(new TextureDescriptor
        {
            Usage = TextureUsage.RenderAttachment | TextureUsage.TextureBinding,
            Dimension = TextureDimension.D2,
            Size = new Extent3D(WaveCells, WaveCells, 1),
            Format = format,
            MipLevelCount = 1,
            SampleCount = 1,
        });
        waveWet[0] = Map(WetFormat);
        waveWet[1] = Map(WetFormat);
        waveFoam = Map(FoamFormat);
        waveFoamView = waveFoam.CreateView();
        CommandEncoder encoder = device.CreateCommandEncoder();
        foreach (Texture field in new[] { waveHeight[0]!, waveHeight[1]!, waveVelocity[0]!, waveVelocity[1]!, waveHeightOut, waveWet[0]!, waveWet[1]!, waveFoam })
            ClearField(encoder, field);
        queue.Submit(encoder.Finish());
        return waveHeightOutView;
    }

    // Level and still.
    private static void ClearField(CommandEncoder encoder, Texture field)
    {
        RenderPassEncoder clear = encoder.BeginRenderPass(new RenderPassDescriptor
        {
            ColorAttachments = [new RenderPassColorAttachment { View = field.CreateView(), LoadOp = LoadOp.Clear, StoreOp = StoreOp.Store, ClearValue = new Color(0, 0, 0, 0) }],
        });
        clear.End();
    }

    private void DestroyWaterWaves()
    {
        foreach (Texture? field in waveHeight.Concat(waveVelocity))
            field?.Destroy();
        waveHeightOut?.Destroy();
        foreach (Texture? map in waveWet)
            map?.Destroy();
        waveFoam?.Destroy();
        waveHeight[0] = waveHeight[1] = waveVelocity[0] = waveVelocity[1] = waveHeightOut = waveWet[0] = waveWet[1] = waveFoam = null;
        waveHeightOutView = waveFoamView = null;
        ForgetWaveGroups();
    }

    // Lets go of the passes' groups and views, which the fields or the buffers they bind went with.
    private void ForgetWaveGroups()
    {
        foreach (BindGroup group in waveGroups.Values.Concat(wetGroups.Values))
            group.Dispose();
        foreach (TextureView view in waveViews.Values)
            view.Dispose();
        waveGroups.Clear();
        wetGroups.Clear();
        waveViews.Clear();
    }

    // A field's view, made once.
    private TextureView WaveView(Texture field)
    {
        if (!waveViews.TryGetValue(field, out TextureView? view))
            waveViews[field] = view = field.CreateView();
        return view;
    }

    private void CreateWaterWavePipelines()
    {
        if (waveVelocityPipeline is not null)
            return;
        BindGroupLayoutEntry Field(uint binding) => new()
        {
            Binding = binding,
            Visibility = ShaderStage.Fragment,
            Texture = new TextureBindingLayout { SampleType = TextureSampleType.UnfilterableFloat, ViewDimension = TextureViewDimension.D2 },
        };
        waveLayout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor
        {
            Entries =
            [
                new BindGroupLayoutEntry
                {
                    Binding = 0,
                    Visibility = ShaderStage.Vertex | ShaderStage.Fragment,
                    Buffer = new BufferBindingLayout { Type = BufferBindingType.Uniform, MinBindingSize = WaveUniformBytes },
                },
                Field(1), Field(2),
                new BindGroupLayoutEntry
                {
                    Binding = 3,
                    Visibility = ShaderStage.Fragment,
                    Texture = new TextureBindingLayout { SampleType = TextureSampleType.Float, ViewDimension = TextureViewDimension.D2 },
                },
                new BindGroupLayoutEntry { Binding = 4, Visibility = ShaderStage.Fragment, Sampler = new SamplerBindingLayout { Type = SamplerBindingType.Filtering } },
                new BindGroupLayoutEntry
                {
                    Binding = 5,
                    Visibility = ShaderStage.Vertex | ShaderStage.Fragment,
                    Buffer = new BufferBindingLayout { Type = BufferBindingType.ReadOnlyStorage, MinBindingSize = WaveQuadBytes },
                },
            ],
        });
        ShaderModule module = device.CreateShaderModuleWGSL(new ShaderModuleWGSLDescriptor { Label = "gta5/water-waves", Code = ViewportRenderer.Module("gta5/water-waves") });
        PipelineLayout layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = [waveLayout] });
        RenderPipeline Pass(string vertex, string fragment) => device.CreateRenderPipelineSync(new RenderPipelineDescriptor
        {
            Layout = layout,
            Vertex = new VertexState { Module = module, EntryPoint = vertex },
            Primitive = new PrimitiveState { Topology = PrimitiveTopology.TriangleList },
            Fragment = new FragmentState
            {
                Module = module,
                EntryPoint = fragment,
                Targets = new[] { new ColorTargetState { Format = WaveFormat, WriteMask = ColorWriteMask.All } },
            },
        });
        wetLayout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor
        {
            Entries =
            [
                new BindGroupLayoutEntry
                {
                    Binding = 0,
                    Visibility = ShaderStage.Fragment,
                    Buffer = new BufferBindingLayout { Type = BufferBindingType.Uniform, MinBindingSize = 16 },
                },
                Field(1), Field(2),
            ],
        });
        ShaderModule wetModule = device.CreateShaderModuleWGSL(new ShaderModuleWGSLDescriptor { Label = "gta5/water-wet", Code = ViewportRenderer.Module("gta5/water-wet") });
        PipelineLayout wetPipelineLayout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = [wetLayout] });
        RenderPipeline Wet(string fragment, params TextureFormat[] formats) => device.CreateRenderPipelineSync(new RenderPipelineDescriptor
        {
            Layout = wetPipelineLayout,
            Vertex = new VertexState { Module = wetModule, EntryPoint = "vs_water_wet" },
            Primitive = new PrimitiveState { Topology = PrimitiveTopology.TriangleList },
            Fragment = new FragmentState
            {
                Module = wetModule,
                EntryPoint = fragment,
                Targets = [.. formats.Select(format => new ColorTargetState { Format = format, WriteMask = ColorWriteMask.All })],
            },
        });
        wetPipeline = Wet("fs_water_wet", WetFormat);
        foamPipeline = Wet("fs_water_foam", FoamFormat);
        wetUniforms = device.CreateBuffer(new BufferDescriptor { Size = 16, Usage = BufferUsage.Uniform | BufferUsage.CopyDst });
        waveVelocityPipeline = Pass("vs_water_waves", "fs_water_wave_velocity");
        waveHeightPipeline = Pass("vs_water_waves", "fs_water_wave_height");
        waveShorePipeline = Pass("vs_water_wave_quad", "fs_water_wave_shore");
        waveCalmingPipeline = Pass("vs_water_wave_quad", "fs_water_wave_calming");
        waveUniforms = device.CreateBuffer(new BufferDescriptor { Size = WaveUniformBytes, Usage = BufferUsage.Uniform | BufferUsage.CopyDst });
        waveWrap = device.CreateSampler(new SamplerDescriptor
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

    /// <summary>
    /// The waves stepped on by the time since the last frame, their field moved with the camera, with the GTA V sky's
    /// wave textures, weather and quads; false where there are none to step.
    /// </summary>
    internal bool DrawWaterWaves(CommandEncoder encoder)
    {
        WavesShown = false;
        if (Gta?.WorldSky is not { WaveTextures: { } textures } sky || sky.Waves is not { } simulated)
            return false;
        WaveHeightView();
        CreateWaterWavePipelines();
        // The field's corner, and how many cells it moved since last frame.
        Vector3 eye = renderer.Camera.Eye;
        Vector2 corner = WaveCorner();
        Vector2 moved = waveBaseSet ? (corner - waveBase) / WaveCellSize : Vector2.Zero;
        waveBase = corner;
        waveBaseSet = true;
        double now = renderer.SceneTime.TotalSeconds;
        float step = double.IsNaN(waveClock) ? 0 : (float)Math.Clamp(now - waveClock, 0, .1);
        waveClock = now;
        // The game's step is three quarters of the frame's.
        float dt = step * .75f;
        float ms = (float)(now * 1000);
        GameWeatherWater weather = simulated.Weather;
        // The deep ocean, far from the map, swells more: the camera's distance from the map's middle, as a share of
        // the map and its border, to the fourth.
        float deep = 2 * MathF.Max(MathF.Min(MathF.Abs(eye.X - (WorldMinX + WorldMaxX) / 2), (WorldMaxX - WorldMinX + 500) / 2) / (WorldMaxX - WorldMinX + 500),
            MathF.Min(MathF.Abs(eye.Y - (WorldMinY + WorldMaxY) / 2), (WorldMaxY - WorldMinY + 1000) / 2) / (WorldMaxY - WorldMinY + 1000));
        deep *= deep;
        deep *= deep;
        float ocean = weather.OceanWaveMult;
        ocean += (ocean * weather.OceanWaves.DeepScale - ocean) * deep;
        float[] values = waveValues;
        (values[0], values[1], values[2], values[3]) = (dt, ms, (float)(now * 1000 % 4000) * (2 * MathF.PI / 4000 / 64),
            MathF.Max(3 * ocean, weather.OceanWaves.NoiseMin));
        (values[4], values[5], values[6], values[7]) = (.5f, ocean, weather.ShoreWaveMult, waveRandom.NextSingle());
        (values[8], values[9], values[10], values[11]) = (corner.X, corner.Y, moved.X, moved.Y);
        queue.WriteBuffer(waveUniforms!, 0, (ReadOnlySpan<float>)values);

        // The quads over the field this frame.
        int shores = WriteWaveQuads(ref waveShoreQuads, simulated.Waves.Select(quad => (quad.Rectangle, new Vector4(quad.Amplitude, quad.Direction.X, quad.Direction.Y, 0))), corner);
        int calming = WriteWaveQuads(ref waveCalmingQuads, simulated.Calming.Select(quad => (quad.Rectangle, new Vector4(quad.Dampening, 0, 0, 0))), corner);

        if (waveGroups.Count > WaveGroupsKept)
            ForgetWaveGroups();
        BindGroup Group(Texture height, Texture velocity, TextureView texture, Buffer quads)
        {
            if (waveGroups.TryGetValue((height, velocity, texture, quads), out BindGroup? kept))
                return kept;
            return waveGroups[(height, velocity, texture, quads)] = device.CreateBindGroup(new BindGroupDescriptor
            {
                Layout = waveLayout!,
                Entries =
                [
                    new BindGroupEntry { Binding = 0, Buffer = waveUniforms!, Size = WaveUniformBytes },
                    new BindGroupEntry { Binding = 1, TextureView = WaveView(height) },
                    new BindGroupEntry { Binding = 2, TextureView = WaveView(velocity) },
                    new BindGroupEntry { Binding = 3, TextureView = texture },
                    new BindGroupEntry { Binding = 4, Sampler = waveWrap! },
                    new BindGroupEntry { Binding = 5, Buffer = quads },
                ],
            });
        }
        void Draw(Texture target, RenderPipeline pipeline, BindGroup group, bool load, uint vertices = 3, uint instances = 1)
        {
            RenderPassEncoder pass = encoder.BeginRenderPass(new RenderPassDescriptor
            {
                ColorAttachments = [new RenderPassColorAttachment { View = WaveView(target), LoadOp = load ? LoadOp.Load : LoadOp.Clear, StoreOp = StoreOp.Store }],
            });
            pass.SetPipeline(pipeline);
            pass.SetBindGroup(0, group);
            pass.Draw(vertices, instances);
            pass.End();
        }
        void Copy(Texture from, Texture to) => encoder.CopyTextureToTexture(new TexelCopyTextureInfo { Texture = from }, new TexelCopyTextureInfo { Texture = to },
            new Extent3D(WaveCells, WaveCells, 1));

        int read = waveCurrent, written = 1 - read;
        Texture oldHeight = waveHeight[read]!, newHeight = waveHeight[written]!, oldVelocity = waveVelocity[read]!, newVelocity = waveVelocity[written]!;
        Draw(newVelocity, waveVelocityPipeline!, Group(oldHeight, oldVelocity, textures.Ocean, waveShoreQuads!), load: false);
        // The quads read the velocity so far from a copy and write over it where they lie.
        if (shores > 0)
        {
            Copy(newVelocity, oldVelocity);
            Draw(newVelocity, waveShorePipeline!, Group(oldHeight, oldVelocity, textures.Shore, waveShoreQuads!), load: true, 6, (uint)shores);
        }
        if (calming > 0)
        {
            Copy(newVelocity, oldVelocity);
            Draw(newVelocity, waveCalmingPipeline!, Group(oldHeight, oldVelocity, textures.Shore, waveCalmingQuads!), load: true, 6, (uint)calming);
        }
        Draw(newHeight, waveHeightPipeline!, Group(oldHeight, newVelocity, textures.Ocean, waveShoreQuads!), load: false);
        Copy(newHeight, waveHeightOut!);
        // The wet map from the heights, at the frame's whole step and the weather's foam intensity, and the foam from it.
        (wetValues[0], wetValues[1], wetValues[2], wetValues[3]) = (step, weather.OceanFoamIntensity * renderer.Cycle.WaterFoam, moved.X, moved.Y);
        queue.WriteBuffer(wetUniforms!, 0, (ReadOnlySpan<float>)wetValues);
        BindGroup WetGroup(Texture previous)
        {
            if (wetGroups.TryGetValue(previous, out BindGroup? kept))
                return kept;
            return wetGroups[previous] = device.CreateBindGroup(new BindGroupDescriptor
            {
                Layout = wetLayout!,
                Entries =
                [
                    new BindGroupEntry { Binding = 0, Buffer = wetUniforms!, Size = 16 },
                    new BindGroupEntry { Binding = 1, TextureView = WaveView(previous) },
                    new BindGroupEntry { Binding = 2, TextureView = waveHeightOutView! },
                ],
            });
        }
        Draw(waveWet[written]!, wetPipeline!, WetGroup(waveWet[read]!), load: false);
        RenderPassEncoder foamPass = encoder.BeginRenderPass(new RenderPassDescriptor
        {
            ColorAttachments = [new RenderPassColorAttachment { View = waveFoamView!, LoadOp = LoadOp.Clear, StoreOp = StoreOp.Store }],
        });
        foamPass.SetPipeline(foamPipeline!);
        foamPass.SetBindGroup(0, WetGroup(waveWet[written]!));
        foamPass.Draw(3);
        foamPass.End();
        waveCurrent = written;
        WavesShown = true;
        return true;
    }

    // The quads over the field this frame into their buffer, grown as needed; how many.
    private int WriteWaveQuads(ref Buffer? buffer, IEnumerable<(Vector4 Rectangle, Vector4 Values)> quads, Vector2 corner)
    {
        var over = new List<float>();
        foreach (var (rectangle, values) in quads)
            if (rectangle.X < corner.X + WaveExtent && rectangle.Z > corner.X && rectangle.Y < corner.Y + WaveExtent && rectangle.W > corner.Y)
                over.AddRange([rectangle.X, rectangle.Y, rectangle.Z, rectangle.W, values.X, values.Y, values.Z, values.W]);
        int count = over.Count / 8;
        ulong bytes = (ulong)Math.Max(1, count) * WaveQuadBytes;
        if (buffer is null || buffer.GetSize() < bytes)
        {
            // The groups that bound the old buffer go with it.
            ForgetWaveGroups();
            buffer?.Destroy();
            buffer = device.CreateBuffer(new BufferDescriptor { Size = Math.Max(bytes, 64 * WaveQuadBytes), Usage = BufferUsage.Storage | BufferUsage.CopyDst });
        }
        if (count > 0)
            queue.WriteBuffer(buffer, 0, (ReadOnlySpan<float>)over.ToArray());
        return count;
    }

    /// <summary>
    /// The open water near the camera, as the waves raise it: each water.xml quad drawn this frame that overlaps their
    /// square, as a grid of two-metre cells over the part of it in the square, with its own material, after its flat
    /// surface (which leaves the square to it).
    /// </summary>
    internal void DrawWaterGrid(RenderPassEncoder pass)
    {
        if (!WavesShown)
            return;
        renderer.WaterDrawn(waterQuads);
        if (waterQuads.Count == 0)
            return;
        CreateWaterGridPipeline();
        waterPatchDraws.Clear();
        waterPatchMaterials.Clear();
        Vector2 corner = waveBase;
        int patches = 0;
        foreach (var (quad, material) in waterQuads)
        {
            if (patches == MaxWaterPatches)
                break;
            Vector4 r = quad.Rectangle;
            float minX = MathF.Max(r.X, corner.X), minY = MathF.Max(r.Y, corner.Y);
            float maxX = MathF.Min(r.Z, corner.X + WaveExtent), maxY = MathF.Min(r.W, corner.Y + WaveExtent);
            if (minX >= maxX || minY >= maxY)
                continue;
            int across = (int)MathF.Ceiling((maxX - minX) / WaveCellSize), down = (int)MathF.Ceiling((maxY - minY) / WaveCellSize);
            Span<float> values = waterPatchValues.AsSpan(patches * WaterPatchBytes / sizeof(float), WaterPatchBytes / sizeof(float));
            (values[0], values[1], values[2], values[3]) = (minX, minY, maxX, maxY);
            (values[4], values[5], values[6], values[7]) = (r.X, r.Y, r.Z, r.W);
            (values[8], values[9], values[10], values[11]) = (quad.Alphas.X, quad.Alphas.Y, quad.Alphas.Z, quad.Alphas.W);
            (values[12], values[13], values[14], values[15]) = (quad.Height, across, down, 0);
            (values[16], values[17], values[18], values[19]) = (quad.Diagonal.X, quad.Diagonal.Y, quad.Diagonal.Z, 0);
            waterPatchDraws.Add((patches, across * down));
            waterPatchMaterials.Add(material);
            patches++;
        }
        if (patches == 0)
            return;
        queue.WriteBuffer(waterPatches!, 0, (ReadOnlySpan<float>)waterPatchValues.AsSpan(0, patches * WaterPatchBytes / sizeof(float)));
        pass.SetPipeline(waterGridPipeline!);
        pass.SetBindGroup(0, renderer.SceneGroup);
        pass.SetBindGroup(2, renderer.LightGroup!);
        pass.SetBindGroup(3, waterPatchGroup!);
        for (int i = 0; i < waterPatchDraws.Count; i++)
        {
            var (first, cells) = waterPatchDraws[i];
            pass.SetBindGroup(1, waterPatchMaterials[i]);
            pass.Draw((uint)cells * 6, 1, 0, (uint)first);
        }
    }

    // The grid's pipeline: the open water's, its corners made from the patches and the waves, blended over what's
    // behind as the water is.
    private void CreateWaterGridPipeline()
    {
        if (waterGridPipeline is not null)
            return;
        waterPatchLayout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor
        {
            Entries =
            [
                new BindGroupLayoutEntry
                {
                    Binding = 1,
                    Visibility = ShaderStage.Vertex,
                    Buffer = new BufferBindingLayout { Type = BufferBindingType.ReadOnlyStorage, MinBindingSize = WaterPatchBytes },
                },
            ],
        });
        waterPatches = device.CreateBuffer(new BufferDescriptor { Size = MaxWaterPatches * WaterPatchBytes, Usage = BufferUsage.Storage | BufferUsage.CopyDst });
        waterPatchGroup = device.CreateBindGroup(new BindGroupDescriptor
        {
            Layout = waterPatchLayout,
            Entries = [new BindGroupEntry { Binding = 1, Buffer = waterPatches }],
        });
        ShaderModule module = device.CreateShaderModuleWGSL(new ShaderModuleWGSLDescriptor { Label = "world/gta-water", Code = ViewportRenderer.Module("world/gta-water") });
        waterGridPipeline = device.CreateRenderPipelineSync(new RenderPipelineDescriptor
        {
            Layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = [renderer.SceneLayout, renderer.Family<GtaWaterFamily>().Layout, renderer.LightLayout!, waterPatchLayout] }),
            Vertex = new VertexState { Module = module, EntryPoint = "vs_gta_water_grid" },
            Primitive = new PrimitiveState { Topology = PrimitiveTopology.TriangleList, CullMode = CullMode.None },
            Fragment = new FragmentState
            {
                Module = module,
                EntryPoint = "fs_gta_water_grid",
                Targets = ViewportRenderer.HdrTargets(new ColorTargetState
                {
                    Format = ViewportRenderer.HdrFormat,
                    Blend = new BlendState
                    {
                        Color = new BlendComponent { Operation = BlendOperation.Add, SrcFactor = BlendFactor.SrcAlpha, DstFactor = BlendFactor.OneMinusSrcAlpha },
                        Alpha = new BlendComponent { Operation = BlendOperation.Add, SrcFactor = BlendFactor.One, DstFactor = BlendFactor.OneMinusSrcAlpha },
                    },
                    WriteMask = ColorWriteMask.All,
                }),
            },
            DepthStencil = new DepthStencilState { Format = ViewportRenderer.DepthFormat, DepthWriteEnabled = OptionalBool.False, DepthCompare = CompareFunction.GreaterEqual },
        });
    }
}
