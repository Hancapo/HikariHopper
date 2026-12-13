using System.Numerics;
using HikariHopper.Gpu;
using HikariHopper.Rendering.World;
using HikariHopper.Textures;

namespace HikariHopper.Rendering;

/// <summary>
/// A game's own part of a renderer's lighting, made with the renderer by its module (GameModule.CreateLighting): its
/// entries in the light group every lit surface is drawn with, past the renderer's own; its values in the light buffer;
/// what its lights read each frame; and its part of the exposure and the tone map, past the renderer's own entries in
/// their groups.
/// </summary>
internal abstract class GameLighting : IDisposable
{
    /// <summary>Its entries in the light group's layout.</summary>
    internal virtual IEnumerable<BindGroupLayoutEntry> LayoutEntries => [];

    /// <summary>Its entries in a light group, as its targets are now: the groups are made again when they change.</summary>
    internal virtual IEnumerable<BindGroupEntry> GroupEntries() => [];

    /// <summary>The HDR targets were made again (a resize), before the light groups are.</summary>
    internal virtual void HdrResized()
    {
    }

    /// <summary>
    /// Its block of the light buffer's game vectors (Scene/light.wgsl's light.game), where its shaders read it; none by
    /// default. The games' blocks don't overlap (checked as the renderer is made).
    /// </summary>
    internal virtual Range LightBlock => 0..0;

    /// <summary>Whether the GPU writes its block (a world's sky's light) rather than <see cref="WriteLight"/>.</summary>
    internal virtual bool LightBlockOnGpu => false;

    /// <summary>Its block of the light buffer (<see cref="LightBlock"/>), written each lit frame.</summary>
    internal virtual void WriteLight(Span<Vector4> block)
    {
    }

    /// <summary>Before the frame's local lights are laid out: what they read this frame, drawn with its encoder.</summary>
    internal virtual void BeginFrame(CommandEncoder encoder)
    {
    }

    /// <summary>
    /// The frame's local lights were laid out: <paramref name="drawn"/>, those it draws, for a camera whose near plane is
    /// <paramref name="near"/>, relative to <paramref name="relativeTo"/>; for its own lights to be laid out by them.
    /// </summary>
    internal virtual void LocalLightsLaidOut(ReadOnlySpan<LocalLight> drawn, float near, Vector3 relativeTo)
    {
    }

    /// <summary>The layer of the light textures a local light's projected texture is in; null for none.</summary>
    internal virtual Func<DictionaryTexture, int>? TextureLayer => null;

    /// <summary>Its entries in the tone map group's layout (Post/tonemap.wgsl's group 1).</summary>
    internal virtual IEnumerable<BindGroupLayoutEntry> ToneMapLayoutEntries => [];

    /// <summary>Its entries in the tone map group, made again with the HDR targets.</summary>
    internal virtual IEnumerable<BindGroupEntry> ToneMapGroupEntries() => [];

    /// <summary>What the tone map reads of it this frame, written before it's drawn.</summary>
    internal virtual void WriteToneMap()
    {
    }

    /// <summary>Its entries in the exposure group's layout (Post/exposure.wgsl's group 1).</summary>
    internal virtual IEnumerable<BindGroupLayoutEntry> ExposureLayoutEntries => [];

    /// <summary>Its entries in the exposure group, made again with the HDR targets and when <see cref="ExposureGroupStale"/>.</summary>
    internal virtual IEnumerable<BindGroupEntry> ExposureGroupEntries() => [];

    /// <summary>Whether what its exposure entries bind has changed since the group was made.</summary>
    internal virtual bool ExposureGroupStale => false;

    /// <summary>
    /// The exposure's pipeline layout and shader were made: its own exposure's pipelines are made from them, so its first
    /// frame doesn't wait for them.
    /// </summary>
    internal virtual void ExposureCreated(PipelineLayout layout, Lazy<ShaderModule> shader)
    {
    }

    /// <summary>
    /// When the shown world's passes expose the frame their own way (WorldPasses.WriteExposure): its exposure, worked
    /// out after the frame's luminance is summed over <paramref name="tiles"/>, in the measurement's pass.
    /// </summary>
    internal virtual void MeasureOwn(ComputePassEncoder pass, (uint X, uint Y) tiles)
    {
    }

    public abstract void Dispose();
}
