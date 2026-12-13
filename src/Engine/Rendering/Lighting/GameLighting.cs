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

    /// <summary>
    /// The tone map module it grades its world's frame with (Post/tonemap.wgsl and the file with its grade); null to
    /// leave it to the engine's (Post/grade_none.wgsl). Drawn with while <see cref="PostShown"/>, with its own
    /// entries.
    /// </summary>
    internal virtual string? ToneMapModule => null;

    /// <summary>
    /// The exposure module it meters its world's frame with (Post/exposure.wgsl and the file with its meter); null to
    /// leave it to the engine's (Post/meter_none.wgsl). Measured with while <see cref="PostShown"/>, with its own
    /// entries.
    /// </summary>
    internal virtual string? ExposureModule => null;

    /// <summary>Whether its world is shown, so the frame is graded and metered with its modules.</summary>
    internal virtual bool PostShown => false;

    /// <summary>
    /// Its entries in its tone map group's layout (<see cref="ToneMapModule"/>'s group 1), past the engine's.
    /// </summary>
    internal virtual IEnumerable<BindGroupLayoutEntry> ToneMapLayoutEntries => [];

    /// <summary>Its entries in its tone map group, made again with the HDR targets.</summary>
    internal virtual IEnumerable<BindGroupEntry> ToneMapGroupEntries() => [];

    /// <summary>What the tone map reads of it this frame, written before it's drawn.</summary>
    internal virtual void WriteToneMap()
    {
    }

    /// <summary>
    /// Its entries in its exposure group's layout (<see cref="ExposureModule"/>'s group 1), past the engine's.
    /// </summary>
    internal virtual IEnumerable<BindGroupLayoutEntry> ExposureLayoutEntries => [];

    /// <summary>
    /// Its entries in its exposure group, made again with the HDR targets and when <see cref="ExposureGroupStale"/>.
    /// </summary>
    internal virtual IEnumerable<BindGroupEntry> ExposureGroupEntries() => [];

    /// <summary>Whether what its exposure entries bind has changed since the group was made.</summary>
    internal virtual bool ExposureGroupStale => false;

    /// <summary>
    /// Its exposure module's pipeline layout and shader were made: its own exposure's pipelines are made from them, so
    /// its first frame doesn't wait for them.
    /// </summary>
    internal virtual void ExposureCreated(PipelineLayout layout, Lazy<ShaderModule> shader)
    {
    }

    /// <summary>
    /// While <see cref="PostShown"/>: its exposure, worked out after the frame's luminance is summed over
    /// <paramref name="tiles"/> by its meter, in the measurement's pass.
    /// </summary>
    internal virtual void MeasureOwn(ComputePassEncoder pass, (uint X, uint Y) tiles)
    {
    }

    public abstract void Dispose();
}
