using System.Numerics;
using HikariHopper.Gpu;
using Buffer = HikariHopper.Gpu.Buffer;

namespace HikariHopper.Rendering.World;

/// <summary>
/// A game's own passes in its world's frame, each called at its place in the frame the renderer draws: the work before
/// the HDR pass, its sky behind the world, what it lays over the world's surfaces and water, and how the frame is
/// exposed. Shown by the game's world environment (ViewportRenderer.ShowWorldPasses) and let go with the world, its GPU
/// memory with it.
/// </summary>
internal abstract class WorldPasses : IDisposable
{
    /// <summary>
    /// The size of the sky's light on the world the exposure reads its cube from: the key light's illuminance and the
    /// ambient cube's six faces.
    /// </summary>
    internal const int SkyLightBytes = 7 * 16;

    /// <summary>The frame's work before the world's HDR pass; false where the sky isn't drawn this frame.</summary>
    internal abstract bool Prepare(CommandEncoder encoder);

    /// <summary>The sky, first in the HDR pass, covering the frame.</summary>
    internal abstract void DrawSky(RenderPassEncoder pass);

    /// <summary>Whether something is laid over the world's surfaces and water this frame (DrawOverlay).</summary>
    internal virtual bool Overlays => false;

    /// <summary>
    /// What's laid over the world's surfaces and its water, in a pass that reads the world's depth; it may set the
    /// pass's bindings.
    /// </summary>
    internal virtual void DrawOverlay(RenderPassEncoder pass)
    {
    }

    /// <summary>The sky's light on the world (SkyLightBytes), which the exposure reads its cube from; null for none.</summary>
    internal virtual Buffer? SkyLight => null;

    /// <summary>
    /// The exposure's settings for the frame (Post/exposure.wgsl's settings past the first), with the viewer's tweak;
    /// false to leave them to the timecycle's.
    /// </summary>
    internal virtual bool WriteExposure(Span<Vector4> values, float tweak) => false;

    /// <summary>The filmic curves the frame is tone-mapped with; null for the timecycle's.</summary>
    internal virtual GtaToneMapVisuals? ToneMap => null;

    public abstract void Dispose();
}
