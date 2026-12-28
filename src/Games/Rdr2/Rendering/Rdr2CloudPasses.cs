using System.Numerics;
using HikariHopper.Gpu;
using HikariHopper.Rendering;
using HikariHopper.Textures;
using Buffer = HikariHopper.Gpu.Buffer;
using Texture = HikariHopper.Gpu.Texture;

namespace HikariHopper.Games.Rdr2.Rendering;

/// <summary>
/// Red Dead Redemption 2's clouds over its world (Rdr2/clouds.hlsl): the weather's map of them, then the clouds marched at
/// half the frame's size and blended over the frames before, ahead of the world's HDR pass; and laid over the sky and what
/// stands behind them once the world is drawn.
/// </summary>
internal sealed class Rdr2CloudPasses : IDisposable
{
    /// <summary>The constants' size: Rdr2/clouds.hlsl's Rdr2Clouds.</summary>
    internal const int Vectors = 29, Bytes = Vectors * 16;

    /// <summary>The size of what the surfaces read of the shadow's place: Rdr2/ambient_light.hlsl's Rdr2CloudShadow.</summary>
    internal const int ShadowBytes = 2 * 16;

    // Where the constants the camera and the frame give begin.
    internal const int Frame = 20;

    // The weather map's texels and the shadow map's; how far the latter reaches across, in metres (the game's
    // misc.fog.cloud_shadow_coverage); and how often it's made again while only the wind moves it, in frames.
    private const int MapSize = 512, ShadowEvery = 8;
    // The clouds all round are marched so many rows a frame, and again after so many frames; at once while the hour moves.
    private const int RoundRows = 32, RoundEvery = 64;
    private const float ShadowSpan = 10000;

    // How much of the frames before is kept; less while the camera moves, or they'd soften, and while the hour does, and
    // their light with it.
    private const float Kept = .92f, KeptMoving = .8f, KeptChanging = .6f;

    private readonly ViewportRenderer renderer;
    private readonly Device device;
    private readonly List<Texture> owned = [];
    private readonly Texture map, shadow;
    private readonly Buffer constants;
    private readonly BindGroup inputs, mapOut, shadowOut;
    private readonly BindGroup? roundOut;
    private readonly TextureView mapView;
    private readonly BindGroup nothing;
    private readonly BindGroupLayout marchLayout, shownLayout;
    private readonly ComputePipeline mapPipeline, marchPipeline, shadowPipeline, roundPipeline;
    private readonly RenderPipeline shownPipeline;
    private readonly Vector4[] values = new Vector4[Vectors];
    // The clouds and how far away they are, this frame's and the one before's, then the cirrus; and the groups to march and show each.
    private readonly Texture?[] drawn = new Texture?[5];
    private readonly BindGroup?[] marches = new BindGroup?[2], showns = new BindGroup?[2];
    private TextureView? shownDepth;
    private (uint Width, uint Height) size;
    private int now;
    private uint frame;
    private bool valid;
    private int round;
    private float hoursBefore;
    private Vector3 eyeBefore;
    private readonly Vector4[] cameraBefore = new Vector4[3];

    /// <summary>How much of the key light the clouds take over the ground round the camera, and where that's of.</summary>
    internal TextureView Shadow { get; }

    /// <summary>The clouds as last marched, their light and how much is seen through them, read back by the tests.</summary>
    internal Texture? Marched => drawn[now];

    /// <summary>The shadow's map itself, read back by the tests.</summary>
    internal Texture ShadowMap => shadow;

    internal Buffer ShadowPlace { get; }

    /// <summary>Whether the clouds all round were whole again with the last frame.</summary>
    internal bool Turned { get; private set; }

    internal Rdr2CloudPasses(ViewportRenderer renderer, Rdr2Clouds clouds, BindGroupLayout nothingLayout, BindGroup nothing, BindGroupLayout domeLayout,
        TextureView air, TextureView haze, TextureView? allRound)
    {
        this.renderer = renderer;
        this.nothing = nothing;
        device = renderer.Device;
        constants = device.CreateBuffer(new BufferDescriptor { Size = Bytes, Usage = BufferUsage.Uniform | BufferUsage.CopyDst });
        TextureView Own(DictionaryTexture? source)
        {
            if (source is null || renderer.CreateTexture(source) is not var (texture, block))
                return renderer.Clear;
            for (int level = 0; level < source.MipCount; level++)
                renderer.WriteLevel(source, texture, block, level);
            owned.Add(texture);
            return texture.CreateView();
        }
        const int Side = Rdr2Clouds.NoiseSize;
        Texture noise = device.CreateTexture(new TextureDescriptor
        {
            Usage = TextureUsage.TextureBinding | TextureUsage.CopyDst,
            Dimension = TextureDimension.D3,
            Size = new Extent3D(Side, Side, Side),
            Format = TextureFormat.R8Unorm,
            MipLevelCount = 1,
            SampleCount = 1,
        });
        owned.Add(noise);
        renderer.Queue.WriteTexture(new TexelCopyTextureInfo { Texture = noise, Aspect = TextureAspect.All }, clouds.Noise,
            new TexelCopyBufferLayout { BytesPerRow = Side, RowsPerImage = Side }, new Extent3D(Side, Side, Side));
        map = Made(MapSize, MapSize);
        owned.Add(map);
        mapView = map.CreateView();
        shadow = Made(MapSize, MapSize);
        owned.Add(shadow);
        Shadow = shadow.CreateView();
        ShadowPlace = device.CreateBuffer(new BufferDescriptor { Size = ShadowBytes, Usage = BufferUsage.Uniform | BufferUsage.CopyDst });

        const ShaderStage Both = ShaderStage.Compute | ShaderStage.Fragment;
        BindGroupLayout Layout(params BindGroupLayoutEntry[] entries) => device.CreateBindGroupLayout(new BindGroupLayoutDescriptor { Entries = entries });
        static BindGroupLayoutEntry Read(uint binding, TextureViewDimension dimension = TextureViewDimension.D2, ShaderStage stage = ShaderStage.Compute) => new()
        {
            Binding = binding,
            Visibility = stage,
            Texture = new TextureBindingLayout { SampleType = TextureSampleType.Float, ViewDimension = dimension },
        };
        static BindGroupLayoutEntry Written(uint binding) => new()
        {
            Binding = binding,
            Visibility = ShaderStage.Compute,
            StorageTexture = new StorageTextureBindingLayout
                { Access = StorageTextureAccess.WriteOnly, Format = TextureFormat.RGBA16Float, ViewDimension = TextureViewDimension.D2 },
        };
        BindGroupLayout inputLayout = Layout(new BindGroupLayoutEntry
        {
            Binding = 0,
            Visibility = Both,
            Buffer = new BufferBindingLayout { Type = BufferBindingType.Uniform, MinBindingSize = Bytes },
        }, Read(1, TextureViewDimension.D3), Read(2), Read(3), Read(4), Read(5), Read(6), Read(7, TextureViewDimension.D3), Read(8, TextureViewDimension.D3));
        static BindGroupEntry View(uint binding, TextureView view) => new() { Binding = binding, TextureView = view };
        inputs = device.CreateBindGroup(new BindGroupDescriptor
        {
            Layout = inputLayout,
            Entries =
            [
                new BindGroupEntry { Binding = 0, Buffer = constants, Size = Bytes }, View(1, noise.CreateView()), View(2, Own(clouds.Atlas)),
                View(3, Own(clouds.Swirl)), View(4, Own(clouds.Cirrus)), View(5, Own(clouds.MapNoise)), View(6, Own(clouds.Dither)), View(7, air),
                View(8, haze),
            ],
        });
        BindGroupLayout mapLayout = Layout(Written(0));
        mapOut = device.CreateBindGroup(new BindGroupDescriptor { Layout = mapLayout, Entries = [View(0, mapView)] });
        BindGroupLayout shadowLayout = Layout(Read(0), Written(3));
        shadowOut = device.CreateBindGroup(new BindGroupDescriptor { Layout = shadowLayout, Entries = [View(0, mapView), View(3, Shadow)] });
        roundOut = allRound is null ? null
            : device.CreateBindGroup(new BindGroupDescriptor { Layout = shadowLayout, Entries = [View(0, mapView), View(3, allRound)] });
        marchLayout = Layout(Read(0), Read(1), Read(2), Written(3), Written(4), Written(5));
        shownLayout = Layout(new BindGroupLayoutEntry
        {
            Binding = 9,
            Visibility = ShaderStage.Fragment,
            Texture = new TextureBindingLayout { SampleType = TextureSampleType.Depth, ViewDimension = TextureViewDimension.D2 },
        }, Read(10, stage: ShaderStage.Fragment), Read(11, stage: ShaderStage.Fragment), Read(12, stage: ShaderStage.Fragment));
        Lazy<ShaderModule> module = new(() => device.CreateShaderModule("rdr2/clouds"));
        ComputePipeline Pass(string entry, BindGroupLayout output) => renderer.GpuDevice.Compute($"rdr2-clouds/{entry}", () =>
            device.CreateComputePipelineSync(new ComputePipelineDescriptor
            {
                Layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = [nothingLayout, domeLayout, inputLayout, output] }),
                Compute = new ComputeState { Module = module.Value, EntryPoint = entry },
            }));
        mapPipeline = Pass("cs_rdr2_cloud_weather", mapLayout);
        marchPipeline = Pass("cs_rdr2_clouds", marchLayout);
        shadowPipeline = Pass("cs_rdr2_cloud_shadow", shadowLayout);
        roundPipeline = Pass("cs_rdr2_clouds_round", shadowLayout);
        // Over the frame by how much of it is seen through them, its cover kept.
        shownPipeline = renderer.GpuDevice.Pipeline("rdr2-clouds/shown", () => device.CreateRenderPipelineSync(new RenderPipelineDescriptor
        {
            Layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = [renderer.SceneLayout, domeLayout, shownLayout] }),
            Vertex = new VertexState { Module = module.Value, EntryPoint = "vs_rdr2_clouds" },
            Primitive = new PrimitiveState { Topology = PrimitiveTopology.TriangleList, CullMode = CullMode.None },
            Fragment = new FragmentState
            {
                Module = module.Value,
                EntryPoint = "fs_rdr2_clouds",
                Targets = ViewportRenderer.HdrTargets(new ColorTargetState
                {
                    Format = ViewportRenderer.HdrFormat,
                    Blend = new BlendState
                    {
                        Color = new BlendComponent { Operation = BlendOperation.Add, SrcFactor = BlendFactor.One, DstFactor = BlendFactor.SrcAlpha },
                        Alpha = new BlendComponent { Operation = BlendOperation.Add, SrcFactor = BlendFactor.Zero, DstFactor = BlendFactor.One },
                    },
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
    }

    private Texture Made(uint width, uint height) => device.CreateTexture(new TextureDescriptor
    {
        Usage = TextureUsage.TextureBinding | TextureUsage.StorageBinding | TextureUsage.CopySrc,
        Dimension = TextureDimension.D2,
        Size = new Extent3D(width, height, 1),
        Format = TextureFormat.RGBA16Float,
        MipLevelCount = 1,
        SampleCount = 1,
    });

    /// <summary>
    /// The clouds as the camera sees them, for the frame about to be drawn: <paramref name="write"/> puts the weather's
    /// constants in, <paramref name="dome"/> is the sky's group, <paramref name="toward"/> the way to the light the world's lit by. After the sky's light and the aerial perspective.
    /// </summary>
    internal void Prepare(CommandEncoder encoder, Action<Span<Vector4>> write, BindGroup dome, float hours, Vector3 toward)
    {
        var (width, height) = renderer.HdrSize;
        (uint Width, uint Height) half = (((uint)width + 1) / 2, ((uint)height + 1) / 2);
        if (half != size)
            Resize(half);
        OrbitCamera camera = renderer.Camera;
        // A camera that has moved this far in a frame has cut.
        if (Vector3.Distance(camera.Eye, eyeBefore) > ViewportRenderer.ExposureCutDistance)
            valid = false;
        write(values);
        frame++;
        Vector4 forward = new(camera.Forward, 0), right = new(camera.Right / (renderer.Aspect * camera.TanHalf), 0), up = new(camera.Up / camera.TanHalf, 0);
        float kept = !valid ? 0 : hours != hoursBefore ? KeptChanging : camera.Eye != eyeBefore || forward != cameraBefore[0] || right != cameraBefore[1] ? KeptMoving : Kept;
        values[Frame] = values[Frame] with { Z = frame % 1024 * .61803399f % 1, W = kept };
        cameraBefore.CopyTo(values, Frame + 1);
        values[Frame + 4] = new Vector4(camera.Eye - eyeBefore, 0);
        values[Frame + 5] = new Vector4(half.Width, half.Height, 1f / half.Width, 1f / half.Height);
        bool shaded = !valid || hours != hoursBefore || frame % ShadowEvery == 0;
        if (shaded)
        {
            // Lower than this the light's way through the clouds is longer than the map: it's drawn as from here.
            Vector2 way = new Vector2(toward.X, toward.Y) / MathF.Max(toward.Z, .1f);
            const float Texel = ShadowSpan / MapSize;
            Vector2 middle = new Vector2(camera.Eye.X, camera.Eye.Y) - way * camera.Eye.Z;
            Vector2 corner = new Vector2(MathF.Round(middle.X / Texel), MathF.Round(middle.Y / Texel)) * Texel - new Vector2(ShadowSpan / 2);
            values[Frame + 7] = new Vector4(corner, Texel, 0);
            values[Frame + 8] = new Vector4(way, MathF.Sqrt(1 + way.LengthSquared()), 0);
            renderer.Queue.WriteBuffer(ShadowPlace, 0, (ReadOnlySpan<Vector4>)[new Vector4(corner, 1 / ShadowSpan, 0), new Vector4(way, 0, 0)]);
        }
        int row = round * RoundRows;
        bool marched = roundOut is not null && row < Rdr2AmbientMap.ReflectionTexels;
        round = !marched && (hours != hoursBefore || round >= RoundEvery) ? 0 : round + 1;
        Turned = marched && row + RoundRows >= Rdr2AmbientMap.ReflectionTexels;
        values[Frame + 8].W = row;
        renderer.Queue.WriteBuffer(constants, 0, (ReadOnlySpan<Vector4>)values);
        (eyeBefore, hoursBefore, valid) = (camera.Eye, hours, true);
        (cameraBefore[0], cameraBefore[1], cameraBefore[2]) = (forward, right, up);
        now = 1 - now;
        ComputePassEncoder pass = encoder.BeginComputePass();
        pass.SetPipeline(mapPipeline);
        pass.SetBindGroup(0, nothing);
        pass.SetBindGroup(1, dome);
        pass.SetBindGroup(2, inputs);
        pass.SetBindGroup(3, mapOut);
        pass.DispatchWorkgroups(MapSize / 8, MapSize / 8, 1);
        if (shaded)
        {
            pass.SetPipeline(shadowPipeline);
            pass.SetBindGroup(3, shadowOut);
            pass.DispatchWorkgroups(MapSize / 8, MapSize / 8, 1);
        }
        if (marched)
        {
            pass.SetPipeline(roundPipeline);
            pass.SetBindGroup(3, roundOut!);
            pass.DispatchWorkgroups(Rdr2AmbientMap.ReflectionTexels / 8, RoundRows / 8, 1);
        }
        pass.SetPipeline(marchPipeline);
        pass.SetBindGroup(3, marches[now]!);
        pass.DispatchWorkgroups((half.Width + 7) / 8, (half.Height + 7) / 8, 1);
        pass.End();
    }

    private void Resize((uint Width, uint Height) half)
    {
        size = half;
        valid = false;
        shownDepth = null;
        for (int i = 0; i < drawn.Length; i++)
        {
            drawn[i]?.Destroy();
            drawn[i] = Made(half.Width, half.Height);
        }
        for (int i = 0; i < 2; i++)
            marches[i] = device.CreateBindGroup(new BindGroupDescriptor
            {
                Layout = marchLayout,
                Entries =
                [
                    new BindGroupEntry { Binding = 0, TextureView = mapView },
                    new BindGroupEntry { Binding = 1, TextureView = drawn[1 - i]!.CreateView() },
                    new BindGroupEntry { Binding = 2, TextureView = drawn[3 - i]!.CreateView() },
                    new BindGroupEntry { Binding = 3, TextureView = drawn[i]!.CreateView() },
                    new BindGroupEntry { Binding = 4, TextureView = drawn[2 + i]!.CreateView() },
                    new BindGroupEntry { Binding = 5, TextureView = drawn[4]!.CreateView() },
                ],
            });
    }

    /// <summary>The clouds over the frame, in a pass that reads the world's depth.</summary>
    internal void Draw(RenderPassEncoder pass, BindGroup dome)
    {
        if (marches[now] is null)
            return;
        TextureView depth = renderer.HdrDepthView!;
        if (!ReferenceEquals(shownDepth, depth))
        {
            shownDepth = depth;
            for (int i = 0; i < 2; i++)
                showns[i] = device.CreateBindGroup(new BindGroupDescriptor
                {
                    Layout = shownLayout,
                    Entries =
                    [
                        new BindGroupEntry { Binding = 9, TextureView = depth },
                        new BindGroupEntry { Binding = 10, TextureView = drawn[i]!.CreateView() },
                        new BindGroupEntry { Binding = 11, TextureView = drawn[2 + i]!.CreateView() },
                        new BindGroupEntry { Binding = 12, TextureView = drawn[4]!.CreateView() },
                    ],
                });
        }
        pass.SetPipeline(shownPipeline);
        pass.SetBindGroup(0, renderer.SceneGroup);
        pass.SetBindGroup(1, dome);
        pass.SetBindGroup(2, showns[now]!);
        pass.Draw(3);
    }

    public void Dispose()
    {
        foreach (Texture? texture in owned.Concat(drawn))
            texture?.Destroy();
        constants.Destroy();
        ShadowPlace.Destroy();
    }
}
