using HikariHopper.Gpu;
using HikariHopper.Textures;

namespace HikariHopper.Rendering;

/// <summary>
/// A game's own part of a renderer's lighting, made with the renderer by its module (GameModule.CreateLighting): its
/// entries in the light group every lit surface is drawn with, past the renderer's own; its values in the light buffer;
/// and what its lights read each frame.
/// </summary>
internal abstract class GameLighting : IDisposable
{
    /// <summary>Its entries in the light group's layout.</summary>
    internal abstract IEnumerable<BindGroupLayoutEntry> LayoutEntries { get; }

    /// <summary>Its entries in a light group, as its targets are now: the groups are made again when they change.</summary>
    internal abstract IEnumerable<BindGroupEntry> GroupEntries();

    /// <summary>The HDR targets were made again (a resize), before the light groups are.</summary>
    internal virtual void HdrResized()
    {
    }

    /// <summary>Its values in the light buffer (Scene/light.wgsl's Light), written each lit frame.</summary>
    internal virtual void WriteLight(Span<float> values)
    {
    }

    /// <summary>Before the frame's local lights are laid out: what they read this frame, drawn with its encoder.</summary>
    internal virtual void BeginFrame(CommandEncoder encoder)
    {
    }

    /// <summary>The layer of the light textures a local light's projected texture is in; null for none.</summary>
    internal virtual Func<DictionaryTexture, int>? TextureLayer => null;

    public abstract void Dispose();
}
