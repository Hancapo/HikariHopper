using System.Numerics;
using System.Runtime.InteropServices;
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
// With the camera still, a cascade is cast again only for what its game animates in it: the casters that stay still are cast once
// into a map of their own, copied under those that move at each turn, which then costs what they alone do.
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

    // Each cascade's casters that stay still, once it's cast again for those that move alone; whether they're as the view
    // has them now; whether nothing but what moves changed since the cascade was cast, and whether it hadn't when it's cast now.
    private readonly HikariHopper.Gpu.Texture?[] shadowStill = new HikariHopper.Gpu.Texture?[WorldShadowCascades.Count];
    private readonly TextureView?[] shadowStillViews = new TextureView?[WorldShadowCascades.Count];
    private readonly bool[] shadowStillValid = new bool[WorldShadowCascades.Count];
    private readonly bool[] shadowSame = new bool[WorldShadowCascades.Count];
    private readonly bool[] shadowMovesAlone = new bool[WorldShadowCascades.Count];
    private long shadowSlot;

    // The frames' times added up, in seconds.
    private double shadowClock;
    private (Vector3 Eye, Vector3 Forward, float TanHalf, int Width, int Height, Vector3 Sun, int Resolution) worldShadowView;
    private HikariHopper.Gpu.Texture? shadowCastInto;

    /// <summary>How many cascades have been cast since the view was made.</summary>
    internal long CascadesCast { get; private set; }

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
        bool dirty = worldShadowDirty;
        if (dirty)
        {
            Array.Fill(shadowStale, true);
            worldShadowDirty = false;
        }
        if (dirty || !shadowsValid)
        {
            Array.Clear(shadowSame);
            Array.Clear(shadowStillValid);
        }
        long slot = shadowSlot++;
        // A frame given no time (a picture's, a test's) comes long after the one before.
        shadowClock += FrameSeconds > 0 ? FrameSeconds : 1;
        Vector3 right = Camera.Right, up = Camera.Up;
        Span<float> splits = stackalloc float[WorldShadowCascades.Count];
        Span<float> texels = stackalloc float[WorldShadowCascades.Count];
        Span<float> depths = stackalloc float[WorldShadowCascades.Count];
        for (int c = 0; c < WorldShadowCascades.Count; c++)
        {
            shadowStale[c] |= movingSpheres.Count > 0 && Moving(fitted[c], eye);
            shadowRenderNow[c] = !shadowsValid || shadowStale[c] && (WorldShadowCascades.Due(c, slot) && !Good(c) || Moved(fitted[c], eye));
            ShadowCascade sampled;
            if (shadowRenderNow[c])
            {
                shadowRendered[c] = fitted[c];
                shadowRenderedOrigin[c] = eye;
                shadowRenderedAt[c] = shadowClock;
                shadowStale[c] = false;
                shadowMovesAlone[c] = shadowSame[c];
                shadowSame[c] = true;
                sampled = fitted[c];
                // Cast from the world itself: the cascade's view after the move to the camera it was fitted for.
                Matrix4x4 cast = Matrix4x4.CreateTranslation(-eye) * fitted[c].ViewProjection;
                queue.WriteBuffer(shadowViewBuffers[c], 0, MemoryMarshal.AsBytes(new ReadOnlySpan<Matrix4x4>(in cast)));
                Vector4 caster = new(eye, 0);
                queue.WriteBuffer(shadowViewBuffers[c], 64, MemoryMarshal.AsBytes(new ReadOnlySpan<Vector4>(in caster)));
            }
            else
                sampled = shadowRendered[c].Relocate(eye - shadowRenderedOrigin[c]);
            shadowMatrices[c] = sampled.ViewProjection;
            splits[c] = fitted[c].Split;
            texels[c] = sampled.TexelSize;
            depths[c] = sampled.Depth;
        }
        worldMovedSpheres.Clear();
        shadowsValid = true;
        worldCascades = fitted;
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
        shadowsValid = false;
    }

    /// <summary>The casters of each cascade due this frame into its layer of the shadow map.</summary>
    private void DrawWorldShadows(CommandEncoder encoder)
    {
        for (int c = 0; c < WorldShadowCascades.Count; c++)
        {
            if (!shadowRenderNow[c])
                continue;
            CascadesCast++;
            if (!shadowMovesAlone[c])
            {
                Cast(shadowLayers[c], LoadOp.Clear, ShadowPass + c, MovingShadowPass + c);
                continue;
            }
            if (!shadowStillValid[c])
            {
                Cast(StillShadow(c), LoadOp.Clear, ShadowPass + c);
                shadowStillValid[c] = true;
            }
            encoder.CopyTextureToTexture(
                new TexelCopyTextureInfo { Texture = shadowStill[c]!, Aspect = TextureAspect.All },
                new TexelCopyTextureInfo { Texture = shadowMap!, Origin = new Origin3D(0, 0, (uint)c), Aspect = TextureAspect.All },
                new Extent3D((uint)ShadowResolution, (uint)ShadowResolution, 1));
            Cast(shadowLayers[c], LoadOp.Load, MovingShadowPass + c);
        }

        void Cast(TextureView into, LoadOp load, params ReadOnlySpan<int> casters)
        {
            RenderPassEncoder pass = encoder.BeginRenderPass(new RenderPassDescriptor
            {
                ColorAttachments = [],
                DepthStencilAttachment = new RenderPassDepthStencilAttachment { View = into, DepthLoadOp = load, DepthStoreOp = StoreOp.Store, DepthClearValue = 1 },
            });
            foreach (int which in casters)
                DrawWorldPass(pass, which);
            pass.End();
        }
    }

    // The map of a cascade's casters that stay still, made when it's first needed.
    private TextureView StillShadow(int cascade)
    {
        HikariHopper.Gpu.Texture still = shadowStill[cascade] ??= device.CreateTexture(new TextureDescriptor
        {
            Usage = TextureUsage.RenderAttachment | TextureUsage.CopySrc,
            Dimension = TextureDimension.D2,
            Size = new Extent3D((uint)ShadowResolution, (uint)ShadowResolution, 1),
            Format = DepthFormat,
            MipLevelCount = 1,
            SampleCount = 1,
        });
        return shadowStillViews[cascade] ??= still.CreateView();
    }

    private void ForgetStillShadows()
    {
        foreach (HikariHopper.Gpu.Texture? still in shadowStill)
            still?.Destroy();
        Array.Clear(shadowStill);
        Array.Clear(shadowStillViews);
        Array.Clear(shadowStillValid);
    }
}
