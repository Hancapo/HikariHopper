using System.Numerics;
using CommonFury;

namespace HikariHopper.Rendering.World;

/// <summary>Light parameters in asset-local coordinates; color is byte RGB divided by 255 with no transfer-function conversion.</summary>
internal readonly record struct WorldLightDefinition(Vector3 Position, Vector3 Direction, Vector3 Tangent, Vector3 Color,
    float Intensity, float Falloff, float FalloffExponent, byte LightType, short BoneTag, uint TimeFlags, uint Flags,
    float ConeInnerAngle, float ConeOuterAngle, Vector3 Extents, Vector3 ExtensionOffset,
    byte LightHash = 0, byte Flashiness = 0, byte GroupId = 0, uint Value66657D69 = 0, uint ValueCED22A4C = 0)
{
    /// <summary>Its game's rules on it alone (its index nought), where its definition brings them; none by default.</summary>
    public DrawableLightRules? Rules { get; init; }
}

/// <summary>Immutable primary and secondary light lists.</summary>
internal sealed class WorldLightSet
{
    public static WorldLightSet Empty { get; } = new([], []);
    public IReadOnlyList<WorldLightDefinition> Primary { get; }
    public IReadOnlyList<WorldLightDefinition> Secondary { get; }
    /// <summary>Copies both input spans.</summary>
    public WorldLightSet(ReadOnlySpan<WorldLightDefinition> primary, ReadOnlySpan<WorldLightDefinition> secondary)
    { Primary = Array.AsReadOnly(primary.ToArray()); Secondary = Array.AsReadOnly(secondary.ToArray()); }
}
