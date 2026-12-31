using System.Numerics;
using System.Runtime.InteropServices;
using HikariHopper.Rendering.Animation;
using HikariHopper.Rendering.World;
using HikariHopper.Gpu;

namespace HikariHopper.Rendering;

// The sun's shadow over the world (first written for RedFury's world prototype, with its schedule), into the viewer's shadow map and read
// by Scene/light.hlsl as a drawable's is. The cascades follow the view, so any move makes them all stale, and casting every
// caster into every cascade each frame would cost most of a moving frame: while stale, the nearest cascade is cast
// every frame, the second every other and the far pair every fourth, in turn. A cascade waiting its turn is read with
// the view it was cast with, moved to the camera as it is now, so it stays right; slices that turned out of it only lose
// distant shadow for three frames at most. Drawn faster than 90 times a second, a cascade the view hasn't turned out of
// waits by the clock too (WorldShadowCascades.GoodFor), or an unlocked frame rate would cast hundreds a second. A cascade holding a placement moved in the session is cast in the frame it moves.
//
// A cascade holding something its game animates has the casters that stay still in a map of their own, copied under those that
// move, so that these alone are cast again as they move: in the very frame they do where they're drawn themselves, or they'd be
// shadowed by themselves where they stood, and elsewhere at the cascade's turn. The view it was cast with stays.
internal sealed unsafe partial class ViewportRenderer
{
    private readonly ShadowCascade[] shadowRendered = new ShadowCascade[WorldShadowCascades.Count];
    private readonly Vector3[] shadowRenderedOrigin = new Vector3[WorldShadowCascades.Count];
    private readonly double[] shadowRenderedAt = new double[WorldShadowCascades.Count];
    private readonly bool[] shadowStale = new bool[WorldShadowCascades.Count];
    private readonly bool[] shadowRenderNow = new bool[WorldShadowCascades.Count];

    // The cascades whose casters' lists came from the latest visibility update.
    private readonly bool[] cascadeListsValid = new bool[WorldShadowCascades.Count];
    private ShadowCascade[] worldCascades = new ShadowCascade[WorldShadowCascades.Count];
    private bool shadowsValid, worldShadowDirty = true;

    // Each cascade's casters that stay still, when it holds some that move; whether they're those it was cast with; whether
    // those that move are cast again alone in this frame, and when they last were.
    private readonly HikariHopper.Gpu.Texture?[] shadowStill = new HikariHopper.Gpu.Texture?[WorldShadowCascades.Count];
    private readonly TextureView?[] shadowStillViews = new TextureView?[WorldShadowCascades.Count];
    private readonly bool[] shadowStillValid = new bool[WorldShadowCascades.Count];
    private readonly bool[] shadowMovesNow = new bool[WorldShadowCascades.Count];
    private readonly double[] shadowMovedAt = new double[WorldShadowCascades.Count];

    // The squares of each cascade's clip space its moving casters were last drawn in, which are put back before they're drawn
    // again: copying the whole map each time cost far more than they do. Past so many, it's copied.
    private const int StillSquares = 256;
    private readonly List<Vector4>[] shadowMovedIn = [.. Enumerable.Range(0, WorldShadowCascades.Count).Select(_ => new List<Vector4>())];
    private readonly Matrix4x4[] shadowCast = new Matrix4x4[WorldShadowCascades.Count];
    private readonly BindGroup?[] shadowStillGroups = new BindGroup?[WorldShadowCascades.Count];
    private BindGroupLayout? shadowStillLayout;
    private RenderPipeline? shadowStillPipeline;
    private HikariHopper.Gpu.Buffer? shadowSquares;
    private long shadowSlot;

    // The frames' times added up, in seconds.
    private double shadowClock;
    private (Vector3 Eye, Vector3 Forward, float TanHalf, int Width, int Height, Vector3 Sun, int Resolution) worldShadowView;
    private HikariHopper.Gpu.Texture? shadowCastInto;

    /// <summary>How many cascades have been cast since the view was made.</summary>
    internal long CascadesCast { get; private set; }

    /// <summary>How many times what moves in a cascade has been cast again alone.</summary>
    internal long CascadesMoved { get; private set; }

    /// <summary>
    /// Fits the world's cascades to the view and picks those cast this frame (from <see cref="WriteLight"/>): the light
    /// reads each at the view it was cast with, moved to where the camera is now.
    /// </summary>
    private void FitWorldShadows()
    {
        Vector3 eye = Camera.Eye, forward = Camera.Forward;
        var view = (eye, forward, Camera.TanHalf, width, height, key.Direction, ShadowResolution);
        // A new view, or what's covered or uploaded changing, makes every cascade stale; a new map holds nothing.
        if (worldShadowView != view || worldVisibilityDirty)
            worldShadowDirty = true;
        worldShadowView = view;
        if (!ReferenceEquals(shadowCastInto, shadowMap))
        {
            shadowCastInto = shadowMap;
            shadowsValid = false;
            ForgetStillShadows();
        }
        ShadowCascade[] fitted = WorldShadowCascades.Compute(eye, forward, Camera.TanHalf, Aspect, key.Direction, ShadowResolution);
        if (worldShadowDirty)
        {
            Array.Fill(shadowStale, true);
            worldShadowDirty = false;
        }
        long slot = shadowSlot++;
        // A frame given no time (a picture's, a test's) comes long after the one before.
        shadowClock += FrameSeconds > 0 ? FrameSeconds : 1;
        Vector3 right = Camera.Right, up = Camera.Up;
        Span<float> splits = stackalloc float[WorldShadowCascades.Count];
        Span<float> texels = stackalloc float[WorldShadowCascades.Count];
        Span<float> depths = stackalloc float[WorldShadowCascades.Count];
        var read = new ShadowCascade[WorldShadowCascades.Count];
        for (int c = 0; c < WorldShadowCascades.Count; c++)
        {
            // One without its still casters apart is cast with them so at its turn.
            shadowStale[c] |= !shadowStillValid[c] && Moving(fitted[c], eye);
            shadowRenderNow[c] = !shadowsValid || shadowStale[c] && (WorldShadowCascades.Due(c, slot) && !Good(c) || Moved(fitted[c], eye));
            ShadowCascade sampled;
            if (shadowRenderNow[c])
            {
                shadowRendered[c] = fitted[c];
                shadowRenderedOrigin[c] = eye;
                shadowRenderedAt[c] = shadowClock;
                shadowMovedAt[c] = shadowClock;
                shadowStale[c] = shadowStillValid[c] = shadowMovesNow[c] = false;
                sampled = fitted[c];
                // Cast from the world itself: the cascade's view after the move to the camera it was fitted for.
                Matrix4x4 cast = Matrix4x4.CreateTranslation(-eye) * fitted[c].ViewProjection;
                shadowCast[c] = cast;
                queue.WriteBuffer(shadowViewBuffers[c], 0, MemoryMarshal.AsBytes(new ReadOnlySpan<Matrix4x4>(in cast)));
                Vector4 caster = new(eye, 0);
                queue.WriteBuffer(shadowViewBuffers[c], 64, MemoryMarshal.AsBytes(new ReadOnlySpan<Vector4>(in caster)));
            }
            else
            {
                sampled = shadowRendered[c].Relocate(eye - shadowRenderedOrigin[c]);
                shadowMovesNow[c] = shadowStillValid[c] && MotionDue && Moving(sampled, eye)
                    && (MovesIn(forward, c == 0 ? 0 : fitted[c - 1].Split, fitted[c].Split) || WorldShadowCascades.Due(c, slot) && shadowClock - shadowMovedAt[c] >= WorldShadowCascades.GoodFor(c));
                if (shadowMovesNow[c])
                    shadowMovedAt[c] = shadowClock;
            }
            read[c] = sampled;
            shadowMatrices[c] = sampled.ViewProjection;
            splits[c] = fitted[c].Split;
            texels[c] = sampled.TexelSize;
            depths[c] = sampled.Depth;
        }
        worldMovedSpheres.Clear();
        shadowsValid = true;
        worldCascades = read;
        shadowSplits = new Vector4(splits[0], splits[1], splits[2], splits[3]);
        shadowTexels = new Vector4(texels[0], texels[1], texels[2], texels[3]);
        shadowDepths = new Vector4(depths[0], depths[1], depths[2], depths[3]);

        // Whether a cascade can miss its turn: cast lately, and all of its slice is in it still.
        bool Good(int c) => shadowClock - shadowRenderedAt[c] < WorldShadowCascades.GoodFor(c)
            && WorldShadowCascades.Covers(shadowRendered[c].Relocate(eye - shadowRenderedOrigin[c]), c, forward, right, up, Camera.TanHalf, Aspect, ShadowResolution);
    }

    // Whether a cascade holds a placement moved since the last frame, where it was or where it is: it's cast now, whatever
    // its turn, so what's dragged through it isn't shadowed by itself where it stood.
    private bool Moved(ShadowCascade cascade, Vector3 eye)
    {
        foreach (var (center, radius) in worldMovedSpheres)
            if (cascade.Intersects(center - eye, radius))
                return true;
        return false;
    }

    /// <summary>No world shadow this frame (they're off, or the sun is down): every cascade is cast again when there is.</summary>
    private void SkipWorldShadows()
    {
        worldMovedSpheres.Clear();
        Array.Clear(shadowRenderNow);
        Array.Clear(shadowMovesNow);
        shadowsValid = false;
    }

    /// <summary>The casters of each cascade due this frame into its layer of the shadow map.</summary>
    private void DrawWorldShadows(CommandEncoder encoder)
    {
        for (int c = 0; c < WorldShadowCascades.Count; c++)
        {
            if (shadowRenderNow[c])
            {
                CascadesCast++;
                if (!Moving(worldCascades[c], Camera.Eye))
                {
                    Cast(shadowLayers[c], LoadOp.Clear, 0, c, ShadowPass + c, MovingShadowPass + c);
                    continue;
                }
                Cast(StillShadow(c), LoadOp.Clear, 0, c, ShadowPass + c);
                shadowStillValid[c] = true;
            }
            else if (shadowMovesNow[c])
                CascadesMoved++;
            else
                continue;
            List<Vector4> squares = shadowMovedIn[c];
            bool all = shadowRenderNow[c] || squares.Count > StillSquares;
            if (!all && squares.Count > 0)
                queue.WriteBuffer(shadowSquares!, (ulong)(c * StillSquares * sizeof(Vector4)), (ReadOnlySpan<Vector4>)CollectionsMarshal.AsSpan(squares));
            if (all)
                encoder.CopyTextureToTexture(
                    new TexelCopyTextureInfo { Texture = shadowStill[c]!, Aspect = TextureAspect.All },
                    new TexelCopyTextureInfo { Texture = shadowMap!, Origin = new Origin3D(0, 0, (uint)c), Aspect = TextureAspect.All },
                    new Extent3D((uint)ShadowResolution, (uint)ShadowResolution, 1));
            Cast(shadowLayers[c], LoadOp.Load, all ? 0 : squares.Count, c, MovingShadowPass + c);
            ListMovingSquares(c);
        }

        void Cast(TextureView into, LoadOp load, int squares, int cascade, params ReadOnlySpan<int> casters)
        {
            RenderPassEncoder pass = encoder.BeginRenderPass(new RenderPassDescriptor
            {
                ColorAttachments = [],
                DepthStencilAttachment = new RenderPassDepthStencilAttachment { View = into, DepthLoadOp = load, DepthStoreOp = StoreOp.Store, DepthClearValue = 1 },
            });
            if (squares > 0)
            {
                pass.SetPipeline(shadowStillPipeline!);
                pass.SetBindGroup(0, shadowStillGroups[cascade]!);
                pass.SetVertexBuffer(0, shadowSquares!, (ulong)(cascade * StillSquares * sizeof(Vector4)), (ulong)(squares * sizeof(Vector4)));
                pass.Draw(6, (uint)squares);
            }
            foreach (int which in casters)
                DrawWorldPass(pass, which);
            pass.End();
        }
    }

    // Where a cascade has what moves of its casters: a square round the box each one's stays in.
    private void ListMovingSquares(int cascade)
    {
        List<Vector4> squares = shadowMovedIn[cascade];
        squares.Clear();
        WorldCullSet set = worldCull;
        var edge = new Vector2(4f / ShadowResolution);
        foreach (int n in worldNodesMoving)
        {
            WorldGpuAsset asset = worldNodeAsset[n]!;
            for (int i = 0; i < set.Count[n] && !asset.MovesWithin.IsEmpty; i++)
            {
                Matrix4x4 cast = asset.Sources.Matrices[(worldNodeRow[n] + i) * 2] * shadowCast[cascade];
                Vector2 least = new(float.MaxValue), most = new(float.MinValue);
                for (int corner = 0; corner < 8; corner++)
                {
                    Vector2 at = Vector3.Transform(asset.MovesWithin.Corner(corner), cast).AsVector2();
                    (least, most) = (Vector2.Min(least, at), Vector2.Max(most, at));
                }
                (least, most) = (Vector2.Max(least - edge, -Vector2.One), Vector2.Min(most + edge, Vector2.One));
                if (least.X < most.X && least.Y < most.Y)
                    squares.Add(new Vector4(least, most.X, most.Y));
                if (squares.Count > StillSquares)
                    return;
            }
        }
    }

    // The map of a cascade's casters that stay still, made when it's first needed.
    private TextureView StillShadow(int cascade)
    {
        HikariHopper.Gpu.Texture still = shadowStill[cascade] ??= device.CreateTexture(new TextureDescriptor
        {
            Usage = TextureUsage.RenderAttachment | TextureUsage.TextureBinding | TextureUsage.CopySrc,
            Dimension = TextureDimension.D2,
            Size = new Extent3D((uint)ShadowResolution, (uint)ShadowResolution, 1),
            Format = DepthFormat,
            MipLevelCount = 1,
            SampleCount = 1,
        });
        TextureView view = shadowStillViews[cascade] ??= still.CreateView();
        shadowStillLayout ??= device.CreateBindGroupLayout(new BindGroupLayoutDescriptor
        {
            Entries =
            [
                new BindGroupLayoutEntry
                {
                    Binding = 0,
                    Visibility = ShaderStage.Fragment,
                    Texture = new TextureBindingLayout { SampleType = TextureSampleType.Depth, ViewDimension = TextureViewDimension.D2 },
                },
            ],
        });
        shadowStillPipeline ??= gpu.Pipeline("world-shadow-still", () => device.CreateRenderPipelineSync(new RenderPipelineDescriptor
        {
            Layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = [shadowStillLayout] }),
            Vertex = new VertexState
            {
                Module = device.CreateShaderModule("world/shadow-still"),
                EntryPoint = "vs_shadow_still",
                Buffers =
                [
                    new VertexBufferLayout
                    {
                        ArrayStride = (ulong)sizeof(Vector4),
                        StepMode = VertexStepMode.Instance,
                        Attributes = [new VertexAttribute { ShaderLocation = 0, Offset = 0, Format = VertexFormat.Float32x4 }],
                    },
                ],
            },
            Primitive = new PrimitiveState { Topology = PrimitiveTopology.TriangleList, FrontFace = FrontFace.CCW, CullMode = CullMode.None },
            DepthStencil = new DepthStencilState { Format = DepthFormat, DepthWriteEnabled = OptionalBool.True, DepthCompare = CompareFunction.Always },
            Fragment = new FragmentState { Module = device.CreateShaderModule("world/shadow-still"), EntryPoint = "fs_shadow_still", Targets = [] },
        }));
        shadowSquares ??= device.CreateBuffer(new BufferDescriptor { Size = (ulong)(WorldShadowCascades.Count * StillSquares * sizeof(Vector4)), Usage = BufferUsage.Vertex | BufferUsage.CopyDst });
        shadowStillGroups[cascade] ??= device.CreateBindGroup(new BindGroupDescriptor { Layout = shadowStillLayout, Entries = [new BindGroupEntry { Binding = 0, TextureView = view }] });
        return view;
    }

    private void ForgetStillShadows()
    {
        foreach (HikariHopper.Gpu.Texture? still in shadowStill)
            still?.Destroy();
        Array.Clear(shadowStill);
        Array.Clear(shadowStillViews);
        Array.Clear(shadowStillGroups);
        Array.Clear(shadowStillValid);
    }
}
