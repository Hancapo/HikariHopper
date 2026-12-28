using System.Numerics;
using System.Runtime.InteropServices;
using HikariHopper.Gpu;
using HikariHopper.Rendering.World;
using Buffer = HikariHopper.Gpu.Buffer;
using Texture = HikariHopper.Gpu.Texture;

namespace HikariHopper.Rendering;

/// <summary>
/// How a world's frames are blended over time (WorldPasses.Temporal), as Red Dead Redemption 2's visualsettings.dat gives
/// it (temporalaa.*), its own values by default: times in seconds, distances in metres.
/// </summary>
/// <param name="Time">How long a pixel takes to settle, by a factor of e.</param>
/// <param name="TimeFar">The same far away, from <paramref name="FarFrom"/> to <paramref name="FarTo"/>.</param>
/// <param name="WaterTime">The same for water, which moves, up to <paramref name="WaterTimeFar"/> from
/// <paramref name="WaterFrom"/> to <paramref name="WaterTo"/>.</param>
/// <param name="Variance">How many deviations the history may differ from the pixels around, and
/// <paramref name="WaterVariance"/> for water.</param>
/// <param name="FlickerFrom">The difference in luminance a flicker counts from, all of it at <paramref name="FlickerTo"/>.</param>
/// <param name="Sharpen">How much the blended frame is sharpened, up to 1, and <paramref name="SharpenMoving"/> where it moves.</param>
/// <param name="KeptMoving">The most of the history that's kept where it moves.</param>
/// <param name="TimeStill">How long a pixel takes to settle while the view stands still, with <paramref name="VarianceStill"/> times the deviations, and what's past them let go over <paramref name="LetGoTime"/>.</param>
internal sealed record TemporalAntialiasing(float Time = .15f, float TimeFar = 1, float FarFrom = 0, float FarTo = 250, float WaterTime = .05f,
    float WaterTimeFar = .35f, float WaterFrom = 3, float WaterTo = 150, float Variance = 1.25f, float WaterVariance = .9f, float FlickerFrom = .3f,
    float FlickerTo = .4f, float Sharpen = .5f, float SharpenMoving = .8f, float KeptMoving = .9f, float TimeStill = .8f,
    float VarianceStill = 2, float LetGoTime = .15f);

// Temporal anti-aliasing (Post/temporal_aa.hlsl) of a world whose game has it, in CMAA2's place: every frame drawn a part
// of a pixel off, blended over the history once the world is drawn and before it's measured, bloomed and tone-mapped. What
// goes over the frame after (outlines, the gizmo) is drawn with the view as it is, or it would shake.
internal sealed unsafe partial class ViewportRenderer
{
    /// <summary>How many places in the pixel the frames are drawn at, one after another; the game's are the first eight.</summary>
    internal const int TemporalSteps = 16;

    // How far off another distance is, and how much of a flickering pixel's history is kept: the game's own code's.
    private const float TemporalDistance = .5f, TemporalFlickerKept = .98f;

    // The most frames that count alike while nothing moves: what changes then shows within this many.
    private const int TemporalRest = 127;

    private const int TemporalBytes = 64 + 10 * 16;

    private Buffer? steadySceneBuffer, temporalSettings;
    private BindGroup? steadySceneGroup;
    private BindGroupLayout? temporalLayout;
    private Sampler? temporalSampler;
    private RenderPipeline? temporalPipeline, temporalSharpenPipeline;
    private readonly Texture?[] temporalHistory = new Texture?[2];
    private readonly TextureView?[] temporalViews = new TextureView?[2];
    // Reading one history and this frame, to draw the other; and reading the one drawn, with nothing in this frame's
    // place, which is drawn to.
    private readonly BindGroup?[] temporalGroups = new BindGroup?[2], temporalSharpenGroups = new BindGroup?[2];
    private int temporalFrame, temporalNow, temporalRest;
    private float temporalHours;
    private long temporalMoves;
    // The sphere round what's been moved in the world since the last frame, where it was and where it is now.
    private (Vector3 Center, float Radius)? temporalMoved;
    private bool temporalShown, temporalValid;
    private Matrix4x4 temporalBefore;
    private Vector3 temporalOrigin;
    private Vector2 temporalJitter;

    /// <summary>How the world shown is anti-aliased over time; null while it isn't (another game's, or anti-aliasing off).</summary>
    private TemporalAntialiasing? Temporal => Antialiasing && worldShown ? ShownPasses?.Temporal : null;

    /// <summary>Whether the frame is anti-aliased over time, its cut-outs dithered over the frames for it to blend.</summary>
    internal bool TemporalShown => temporalShown;

    /// <summary>The frames blended so far, for tests.</summary>
    internal int TemporalFrames => temporalFrame;

    /// <summary>The scene for what's drawn over the finished frame: the view as it is, not moved for the anti-aliasing.</summary>
    private BindGroup SteadyScene => temporalShown ? steadySceneGroup! : sceneGroup;

    /// <summary>Where in the pixel a frame is drawn, -0.5 to 0.5 from its middle, down and to the right: the Halton sequence of 2 and 3.</summary>
    internal static Vector2 TemporalOffset(int frame)
    {
        static float Halton(int index, int radix)
        {
            float result = 0, share = 1;
            for (; index > 0; index /= radix)
                result += (share /= radix) * (index % radix);
            return result;
        }
        int step = frame % TemporalSteps + 1;
        return new Vector2(Halton(step, 2) - .5f, Halton(step, 3) - .5f);
    }

    /// <summary>
    /// How much each of the 3x3 pixels counts, a row after a row, by how far its sample, which the offset moved, is from
    /// the middle one's middle: a Catmull-Rom filter, which keeps the detail the game's tent softens.
    /// </summary>
    internal static float[] TemporalWeights(Vector2 offset)
    {
        var weights = new float[9];
        static float Weight(float distance)
        {
            float d = MathF.Abs(distance);
            return d < 1 ? (1.5f * d - 2.5f) * d * d + 1 : d < 2 ? ((-.5f * d + 2.5f) * d - 4) * d + 2 : 0;
        }
        for (int i = 0; i < 9; i++)
            weights[i] = Weight(i % 3 - 1 - offset.X) * Weight(i / 3 - 1 - offset.Y);
        float sum = weights.Sum();
        return [.. weights.Select(weight => weight / sum)];
    }

    /// <summary>
    /// The view the frame is drawn with, moved by its part of a pixel, the scene's constants for what's drawn over it
    /// written with the view as it is; the frame's number, from 1, goes to the shaders in the eye's w, 0 without it.
    /// </summary>
    private Matrix4x4 MoveForTemporal(Matrix4x4 view, Span<float> values)
    {
        temporalShown = Temporal is not null;
        if (!temporalShown)
        {
            temporalValid = false;
            temporalMoved = null;
            return view;
        }
        steadySceneBuffer ??= device.CreateBuffer(new BufferDescriptor { Size = SceneBytes, Usage = BufferUsage.Uniform | BufferUsage.CopyDst });
        steadySceneGroup ??= device.CreateBindGroup(new BindGroupDescriptor
        {
            Layout = sceneLayout,
            Entries = [new BindGroupEntry { Binding = 0, Buffer = steadySceneBuffer, Size = SceneBytes }],
        });
        queue.WriteBuffer(steadySceneBuffer, 0, (ReadOnlySpan<float>)values);
        temporalFrame++;
        temporalJitter = TemporalOffset(temporalFrame);
        // Within what every pattern over the frames repeats in.
        values[19] = temporalFrame % 720 + 1;
        return view * Matrix4x4.CreateTranslation(2 * temporalJitter.X / hdrWidth, -2 * temporalJitter.Y / hdrHeight, 0);
    }

    // A placement moved, for the next frame: the sphere grown round it where this transform has it.
    private void MarkMoved(WorldLodNode node, Matrix4x4 original, Matrix4x4 at)
    {
        Vector3 center = Matrix4x4.Invert(original, out Matrix4x4 back) ? Vector3.Transform(Vector3.Transform(node.Center, back), at) : at.Translation;
        float scale = MathF.Max(1, new Vector3(at.M11, at.M12, at.M13).Length() / MathF.Max(new Vector3(original.M11, original.M12, original.M13).Length(), 1e-4f));
        float radius = node.Radius * scale;
        if (temporalMoved is not { } before)
        {
            temporalMoved = (center, radius);
            return;
        }
        float apart = Vector3.Distance(before.Center, center);
        if (apart + radius <= before.Radius)
            return;
        float around = MathF.Max((apart + radius + before.Radius) / 2, radius);
        temporalMoved = (around > radius ? before.Center + (center - before.Center) * ((around - before.Radius) / MathF.Max(apart, 1e-4f)) : center, around);
    }

    private void CreateTemporal()
    {
        temporalSettings = device.CreateBuffer(new BufferDescriptor { Size = TemporalBytes, Usage = BufferUsage.Uniform | BufferUsage.CopyDst });
        temporalSampler = device.CreateSampler(new SamplerDescriptor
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
        static BindGroupLayoutEntry Reads(uint binding, TextureSampleType type) => new()
        {
            Binding = binding,
            Visibility = ShaderStage.Fragment,
            Texture = new TextureBindingLayout { SampleType = type, ViewDimension = TextureViewDimension.D2 },
        };
        temporalLayout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor
        {
            Entries =
            [
                Reads(0, TextureSampleType.Float),
                Reads(1, TextureSampleType.Depth),
                Reads(2, TextureSampleType.Float),
                Reads(3, TextureSampleType.Float),
                new BindGroupLayoutEntry
                {
                    Binding = 4,
                    Visibility = ShaderStage.Fragment,
                    Buffer = new BufferBindingLayout { Type = BufferBindingType.ReadOnlyStorage, MinBindingSize = MeasuredBytes },
                },
                new BindGroupLayoutEntry
                {
                    Binding = 5,
                    Visibility = ShaderStage.Fragment,
                    Buffer = new BufferBindingLayout { Type = BufferBindingType.Uniform, MinBindingSize = TemporalBytes },
                },
                new BindGroupLayoutEntry { Binding = 6, Visibility = ShaderStage.Fragment, Sampler = new SamplerBindingLayout { Type = SamplerBindingType.Filtering } },
            ],
        });
        PipelineLayout layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = [sceneLayout, temporalLayout] });
        Lazy<ShaderModule> shader = new(() => device.CreateShaderModule("post/temporal-aa"));
        RenderPipeline Pipeline(string entry) => gpu.Pipeline($"temporal-aa/{entry}", () => device.CreateRenderPipelineSync(new RenderPipelineDescriptor
        {
            Layout = layout,
            Vertex = new VertexState { Module = shader.Value, EntryPoint = "vs_temporal" },
            Fragment = new FragmentState
            {
                Module = shader.Value,
                EntryPoint = entry,
                Targets = new[] { new ColorTargetState { Format = HdrFormat, WriteMask = ColorWriteMask.All } },
            },
        }));
        temporalPipeline = Pipeline("fs_temporal");
        temporalSharpenPipeline = Pipeline("fs_temporal_sharpen");
    }

    // The two histories, the HDR target's size, made when they're first drawn to.
    private void CreateTemporalTargets()
    {
        for (int i = 0; i < 2; i++)
        {
            temporalHistory[i] = device.CreateTexture(new TextureDescriptor
            {
                Usage = TextureUsage.RenderAttachment | TextureUsage.TextureBinding,
                Dimension = TextureDimension.D2,
                Size = new Extent3D((uint)hdrWidth, (uint)hdrHeight, 1),
                Format = HdrFormat,
                MipLevelCount = 1,
                SampleCount = 1,
            });
            temporalViews[i] = temporalHistory[i]!.CreateView();
        }
        BindGroup Reading(TextureView frame, TextureView history) => device.CreateBindGroup(new BindGroupDescriptor
        {
            Layout = temporalLayout!,
            Entries =
            [
                new BindGroupEntry { Binding = 0, TextureView = frame },
                new BindGroupEntry { Binding = 1, TextureView = hdrDepthView! },
                new BindGroupEntry { Binding = 2, TextureView = history },
                new BindGroupEntry { Binding = 3, TextureView = subSampledView! },
                new BindGroupEntry { Binding = 4, Buffer = measured!, Size = MeasuredBytes },
                new BindGroupEntry { Binding = 5, Buffer = temporalSettings!, Size = TemporalBytes },
                new BindGroupEntry { Binding = 6, Sampler = temporalSampler! },
            ],
        });
        for (int i = 0; i < 2; i++)
        {
            temporalGroups[i] = Reading(hdrView!, temporalViews[i]!);
            temporalSharpenGroups[i] = Reading(clear!, temporalViews[i]!);
        }
        temporalValid = false;
    }

    /// <summary>The histories go with the HDR target they're the size of.</summary>
    private void DropTemporalTargets()
    {
        for (int i = 0; i < 2; i++)
        {
            temporalHistory[i]?.Destroy();
            temporalHistory[i] = null;
            temporalGroups[i] = temporalSharpenGroups[i] = null;
        }
        temporalValid = false;
    }

    /// <summary>The frame just drawn blended over the history, and back into the HDR target.</summary>
    private void BlendTemporal(CommandEncoder encoder)
    {
        if (!temporalShown || ShownPasses?.Temporal is not { } settings)
            return;
        if (temporalLayout is null)
            CreateTemporal();
        if (temporalHistory[0] is null)
            CreateTemporalTargets();
        // A camera that has moved this far in a frame has cut.
        if (Vector3.Distance(origin, temporalOrigin) > ExposureCutDistance)
            temporalValid = false;
        WriteTemporal(settings);
        (temporalBefore, temporalOrigin) = (sceneViewProjection, origin);
        temporalValid = true;

        void Pass(RenderPipeline pipeline, BindGroup source, TextureView target)
        {
            RenderPassEncoder pass = encoder.BeginRenderPass(new RenderPassDescriptor
            {
                ColorAttachments = [new RenderPassColorAttachment { View = target, LoadOp = LoadOp.Clear, StoreOp = StoreOp.Store, ClearValue = new Color(0, 0, 0, 0) }],
            });
            pass.SetPipeline(pipeline);
            pass.SetBindGroup(0, sceneGroup);
            pass.SetBindGroup(1, source);
            pass.Draw(3);
            pass.End();
        }

        int before = temporalNow, now = temporalNow = 1 - temporalNow;
        Pass(temporalPipeline!, temporalGroups[before]!, temporalViews[now]!);
        Pass(temporalSharpenPipeline!, temporalSharpenGroups[now]!, hdrView!);
    }

    private void WriteTemporal(TemporalAntialiasing settings)
    {
        Span<float> values = stackalloc float[TemporalBytes / 4];
        Matrix4x4 previous = Matrix4x4.CreateTranslation(Camera.Eye - temporalOrigin) * temporalBefore;
        MemoryMarshal.Write(MemoryMarshal.AsBytes(values), in previous);
        Span<Vector4> vectors = MemoryMarshal.Cast<float, Vector4>(values[16..]);
        // Without a frame's time (a test's), a 60th of a second's.
        float seconds = FrameSeconds > 0 ? FrameSeconds : 1 / 60f;
        float Kept(float time) => MathF.Exp(-seconds / MathF.Max(time, 1e-4f));
        static float Over(float from, float to) => 1 / MathF.Max(to - from, 1e-4f);
        vectors[0] = new Vector4(hdrWidth, hdrHeight, 1f / hdrWidth, 1f / hdrHeight);
        vectors[1] = new Vector4(Kept(settings.Time), Kept(settings.TimeFar), Kept(settings.WaterTime), Kept(settings.WaterTimeFar));
        vectors[2] = new Vector4(settings.FarFrom, Over(settings.FarFrom, settings.FarTo), settings.WaterFrom, Over(settings.WaterFrom, settings.WaterTo));
        vectors[3] = new Vector4(settings.Variance, settings.WaterVariance, settings.FlickerFrom, settings.FlickerTo);
        vectors[4] = new Vector4(TemporalDistance, TemporalFlickerKept, temporalValid ? 1 : 0, Camera.Near);
        TemporalWeights(temporalJitter).CopyTo(values[36..]);
        values[45] = settings.Sharpen;
        values[46] = settings.SharpenMoving;
        values[47] = settings.KeptMoving;
        // The camera at rest, the hour and what's in the world with it, the frames so far count alike, and the image comes to rest too.
        temporalRest = temporalValid && previous == temporalBefore && sceneViewProjection == temporalBefore && Hours == temporalHours && WorldMovesRevision == temporalMoves
            ? temporalRest + 1 : 0;
        (temporalHours, temporalMoves) = (Hours, WorldMovesRevision);
        vectors[8] = new Vector4(MathF.Max(Kept(settings.TimeStill), 1 - 1f / (Math.Min(temporalRest, TemporalRest) + 1)), settings.VarianceStill, 1 - Kept(settings.LetGoTime), 0);
        vectors[9] = temporalMoved is { } moved ? new Vector4(moved.Center - Camera.Eye, moved.Radius) : Vector4.Zero;
        temporalMoved = null;
        queue.WriteBuffer(temporalSettings!, 0, (ReadOnlySpan<float>)values);
    }
}
