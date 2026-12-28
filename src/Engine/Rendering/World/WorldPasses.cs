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
    /// <summary>Whether the game's sky is shown behind the world.</summary>
    internal abstract bool HasSky { get; }

    /// <summary>
    /// What its world's lit by at an hour, the sun and the moon moving along <paramref name="path"/>; null for what the
    /// viewer's day has (DayCycle.Evaluate).
    /// </summary>
    internal virtual KeyLight? KeyAt(float hours, SkyPath? path) => null;

    /// <summary>
    /// The frame's work before the world's HDR pass; false where the sky isn't drawn this frame, and nothing else of the
    /// game's is (DrawSky, DrawOver).
    /// </summary>
    internal abstract bool Prepare(CommandEncoder encoder);

    /// <summary>The sky, first in the HDR pass, covering the frame.</summary>
    internal abstract void DrawSky(RenderPassEncoder pass);

    /// <summary>
    /// Whether the world's surfaces are fogged this frame, before the water (DrawFog, where its game has one).
    /// </summary>
    internal virtual bool Fogs => false;

    /// <summary>Whether DrawWater needs the scene copy even when no water meshes are visible.</summary>
    internal virtual bool HasOpenWater => false;

    /// <summary>
    /// When <see cref="Fogs"/>, before the fog: what it reads, drawn with the HDR pass ended and the scene's depth
    /// copied (GTA V's fog rays).
    /// </summary>
    internal virtual void DrawBeforeFog(CommandEncoder encoder)
    {
    }

    /// <summary>When <see cref="Fogs"/>: the fog over what's drawn so far, in a pass that reads the scene's depth.</summary>
    internal virtual void DrawFog(RenderPassEncoder pass)
    {
    }

    /// <summary>
    /// After the water's surfaces: what the game draws of its water over them (GTA V's open water, as the waves raise
    /// it), leaving the scene's and the light group bound.
    /// </summary>
    internal virtual void DrawWater(RenderPassEncoder pass)
    {
    }

    /// <summary>Whether something is laid over the world's surfaces and water this frame (DrawOverlay).</summary>
    internal virtual bool Overlays => false;

    /// <summary>
    /// What's laid over the world's surfaces and its water, in a pass that reads the world's depth; it may set the
    /// pass's bindings.
    /// </summary>
    internal virtual void DrawOverlay(RenderPassEncoder pass)
    {
    }

    /// <summary>
    /// What's drawn after the water and the overlay, before the world's other blended surfaces (GTA V's cloud hats);
    /// it may end the pass, with the scene's depth copied unless <paramref name="depthCopied"/>, and go on in another,
    /// which it returns.
    /// </summary>
    internal virtual RenderPassEncoder DrawBeforeBlended(RenderPassEncoder pass, CommandEncoder encoder, bool depthCopied) => pass;

    /// <summary>What's drawn over the whole frame after the HDR pass, before the post-process.</summary>
    internal virtual void DrawOver(CommandEncoder encoder)
    {
    }

    /// <summary>After the frame's submitted: what's read back from it may be asked for.</summary>
    internal virtual void Submitted()
    {
    }

    /// <summary>How much of the sun the camera sees, which pushes the exposure (GTA V's lens flare); none by default.</summary>
    internal virtual float SunVisibility => 0;


    /// <summary>
    /// The exposure's settings for the frame (Post/exposure.hlsl's settings past the first), with the viewer's tweak;
    /// false to leave them to the timecycle's.
    /// </summary>
    internal virtual bool WriteExposure(Span<Vector4> values, float tweak) => false;

    /// <summary>The filmic curves the frame is tone-mapped with; null for the timecycle's.</summary>
    internal virtual ToneMapVisuals? ToneMap => null;

    /// <summary>
    /// The bloom's threshold, intensity and one over the range it fades in over (light.hlsl's bloom); null for the
    /// timecycle's.
    /// </summary>
    internal virtual Vector4? Bloom => null;

    /// <summary>
    /// The weight of each level of a bloom of the whole frame, from half the window down, unexposed; null for the
    /// engine's, of the frame's bright parts.
    /// </summary>
    internal virtual float[]? BloomWeights => null;

    /// <summary>
    /// How its frames are anti-aliased over time, in CMAA2's place, its cut-outs then dithered over the frames; null for
    /// CMAA2.
    /// </summary>
    internal virtual TemporalAntialiasing? Temporal => null;

    /// <summary>Whether it draws what the world reflects (<see cref="DrawReflections"/>) rather than leave it to GTA's sky.</summary>
    internal virtual bool HasReflections => false;

    /// <summary>
    /// Its sky and ground over the whole of the reflection map (Scene/reflection_map.hlsl's dual paraboloid), whose mips are
    /// drawn from it.
    /// </summary>
    internal virtual void DrawReflections(RenderPassEncoder pass)
    {
    }

    public abstract void Dispose();
}
