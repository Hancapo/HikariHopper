using System.Numerics;
using RedFury.World;

namespace HikariHopper.Rendering.World;

/// <summary>
/// How a game shows the lights a drawable carries beyond their shape, for each of them by its index, in the order the
/// drawable gives them: when one's on, whether it lights the scene itself, its cone as the game clamps it, and what the
/// game makes of it as a light (GTA V's, GtaDrawableLightRules). A drawable without any has its lights as their
/// definitions say.
/// </summary>
internal abstract class DrawableLightRules
{
    /// <summary>How many lights it has rules for.</summary>
    internal abstract int Count { get; }

    /// <summary>The memory its values take, in bytes.</summary>
    internal abstract long Bytes { get; }

    /// <summary>Whether the light is kept at <paramref name="hour"/> (0 to 23): on at some time during it.</summary>
    internal abstract bool OnDuring(int index, in WorldLightDefinition definition, int hour);

    /// <summary>Whether the light lights the scene itself, rather than only having a corona.</summary>
    internal abstract bool LightsScene(int index, in WorldLightDefinition definition);

    /// <summary>A spot's cone half-angles in degrees, as the game takes them.</summary>
    internal abstract (float Inner, float Outer) Cone(int index, float inner, float outer);

    /// <summary>
    /// The light as the game shows it, placed by <paramref name="transform"/>; <paramref name="inside"/> says whether
    /// its placement is in an interior.
    /// </summary>
    internal abstract LocalLight Apply(int index, LocalLight light, in WorldLightDefinition definition, Matrix4x4 transform, bool inside);
}
