using System.Numerics;
using FiveFury.Extensions;
using HikariHopper.Rendering.World;
using HikariHopper.Textures;
using VectorMath = CommonFury.Numerics.VectorMath;
using HikariHopper.Rendering;

namespace HikariHopper.Games.Gta5.Rendering;

/// <summary>
/// What a GTA V drawable light carries beside RedFury's light values, in the order its drawables give their lights (as
/// <see cref="DrawableLightCorona"/>): its culling plane, in its own coordinates, how far off its light and its
/// specular fade out, in metres (none at nought), and the texture it projects, found by its key in its archetype's
/// dictionaries (none without one, or where they haven't it); and its shadows' blur (0 to 255), how far off they fade
/// out, in metres (never at nought), and how near the light they start.
/// </summary>
internal readonly record struct GtaLightValues(Vector4 CullingPlane, byte LightFadeDistance, byte SpecularFadeDistance,
    DictionaryTexture? ProjectedTexture = null, byte ShadowBlur = 0, byte ShadowFadeDistance = 0, float ShadowNearClip = 0)
{
    public static GtaLightValues From(LightAttrDef light, TextureLookup? lookup = null) =>
        new(light.CullingPlane, light.LightFadeDistance, light.SpecularFadeDistance,
            light.ProjectedTextureKey != 0 ? lookup?.FindHash(light.ProjectedTextureKey) : null,
            light.ShadowBlur, light.ShadowFadeDistance, light.ShadowNearClip);
}

/// <summary>
/// How GTA V shows a drawable's light, beyond its shape (its light entities and the deferred lights' programs):
/// <list type="bullet">
/// <item>A corona-only light, or one only the far LOD lights draw, lights nothing itself.</item>
/// <item>A light lights only the inside of interiors when its placement is in one, and only the outside otherwise; FX,
/// vehicle, cutscene and both-sides lights light both. The light's own interior and exterior flags are replaced.</item>
/// <item>No specular for a light without it, none from a light kept off see-through surfaces on them, its colour times
/// the timecycle's directional light for one made from the sun, and a culling plane it lights the front of.</item>
/// <item>A spot's cone between 1 and 89 degrees, its inner angle at least a degree inside its outer.</item>
/// <item>On at the hours it's on, fading in over the last minute before an hour it comes on at, and out over the last
/// before one it goes off at.</item>
/// <item>Fading out over the last 10 m before its light fade distance, and its specular before its specular one.</item>
/// <item>Flashing by its flashiness (LightFlash).</item>
/// <item>A point or spot light's projected texture across its light, turned by its tangent (a capsule projects none).</item>
/// <item>A point or spot light's shadows of what its flags say it casts them of: what stays where it is, what can move,
/// both, or nothing.</item>
/// </list>
/// </summary>
internal static class GtaLightRules
{
    // The light flags (CLightSource's).
    public const uint InteriorOnly = 1u << 0, ExteriorOnly = 1u << 1, Vehicle = 1u << 3, Fx = 1u << 4, CalcFromSun = 1u << 9,
        NoSpecular = 1u << 13, BothInteriorAndExterior = 1u << 14, CoronaOnly = 1u << 15, UseCullPlane = 1u << 18,
        CastStaticShadows = 1u << 7, CastDynamicShadows = 1u << 8, HighShadows = 1u << 20, OnlyLowShadows = 1u << 21,
        FarLodLight = 1u << 22, DontLightAlpha = 1u << 23, Cutscene = 1u << 25;

    /// <summary>Always on: every hour's bit.</summary>
    public const uint AlwaysOn = (1u << 24) - 1;

    /// <summary>Whether the light lights the scene itself: not a corona alone, nor one only the far LOD lights draw.</summary>
    public static bool LightsScene(uint flags) => (flags & (CoronaOnly | FarLodLight)) == 0;

    /// <summary>Whether the light is on at some time during <paramref name="hour"/> (0 to 23), its last minute included.</summary>
    public static bool OnDuring(uint timeFlags, int hour) => (timeFlags & (1u << hour | 1u << (hour + 1) % 24)) != 0;

    /// <summary>The spot's cone half-angles in degrees, as the game clamps them.</summary>
    public static (float Inner, float Outer) Cone(float inner, float outer)
    {
        float clampedOuter = Math.Clamp(float.IsFinite(outer) ? outer : 89, 1, 89);
        // The game's clamp, its low bound tested first (so a 1-degree cone can't throw).
        float clampedInner = !float.IsFinite(inner) || inner < 1 ? 1 : Math.Min(inner, clampedOuter - 1);
        return (clampedInner, clampedOuter);
    }

    // The most a light's shadows are blurred, at 255: the game's, in texels of its high maps.
    private const float MaximumBlur = 10;

    /// <summary>The shadows a light casts, by its flags: none for a capsule, or one that casts neither what's static nor what isn't.</summary>
    public static LocalLightShadow Shadow(LocalLightType type, uint flags, in GtaLightValues values)
    {
        LocalShadowCasters casters = type == LocalLightType.Capsule ? LocalShadowCasters.None
            : ((flags & CastStaticShadows) != 0 ? LocalShadowCasters.Static : 0) | ((flags & CastDynamicShadows) != 0 ? LocalShadowCasters.Dynamic : 0);
        return casters == LocalShadowCasters.None ? default : new LocalLightShadow(casters, values.ShadowBlur / 255f * MaximumBlur, values.ShadowFadeDistance,
            values.ShadowNearClip, (flags & HighShadows) != 0, (flags & OnlyLowShadows) != 0);
    }

    // The light's tangent placed, as the game turns its projected texture by (its own tangent normalised when longer
    // than a unit); up its y where it has none.
    private static Vector3 Tangent(Vector3 tangent, Matrix4x4 transform)
    {
        if (tangent.LengthSquared() > 1)
            tangent = Vector3.Normalize(tangent);
        Vector3 placed = Vector3.TransformNormal(tangent, transform);
        return placed.LengthSquared() > 1e-12f && VectorMath.IsFinite(placed) ? Vector3.Normalize(placed) : Vector3.UnitY;
    }

    /// <summary>
    /// The light with the game's rules on it: where it's lit (inside or outside, from its placement being in an
    /// interior), its shader flags, its hours, fades and culling plane, placed by <paramref name="transform"/>.
    /// </summary>
    public static LocalLight Apply(LocalLight light, in WorldLightDefinition definition, GtaLightValues values, Matrix4x4 transform, bool inside)
    {
        uint flags = definition.Flags;
        uint shader = 0;
        if ((flags & (Cutscene | Vehicle | Fx | BothInteriorAndExterior)) == 0)
            shader |= inside ? LocalLightFlags.InteriorOnly : LocalLightFlags.ExteriorOnly;
        if ((flags & NoSpecular) != 0)
            shader |= LocalLightFlags.NoSpecular;
        if ((flags & DontLightAlpha) != 0)
            shader |= LocalLightFlags.NoAlpha;
        if ((flags & CalcFromSun) != 0)
            shader |= LocalLightFlags.FromSun;
        Vector4 plane = default;
        // A capsule has none.
        if ((flags & UseCullPlane) != 0 && light.Type != LocalLightType.Capsule)
        {
            Vector3 normal = Vector3.TransformNormal(new Vector3(values.CullingPlane.X, values.CullingPlane.Y, values.CullingPlane.Z), transform);
            if (normal.LengthSquared() > 1e-12f && float.IsFinite(values.CullingPlane.W))
            {
                normal = Vector3.Normalize(normal);
                Vector3 origin = light.Position - normal * values.CullingPlane.W;
                plane = new Vector4(normal, -Vector3.Dot(origin, normal));
            }
        }
        return light with
        {
            Flags = shader,
            TimeFlags = definition.TimeFlags & AlwaysOn,
            FadeDistance = values.LightFadeDistance,
            SpecularFadeDistance = values.SpecularFadeDistance,
            CullPlane = plane,
            Flashiness = definition.Flashiness,
            ProjectedTexture = light.Type == LocalLightType.Capsule ? null : values.ProjectedTexture,
            Tangent = values.ProjectedTexture is null ? default : Tangent(definition.Tangent, transform),
            Shadow = Shadow(light.Type, flags, values),
        };
    }
}

/// <summary>GTA V's rules (<see cref="GtaLightRules"/>) on a drawable's lights, with each one's values.</summary>
internal sealed class GtaDrawableLightRules(IReadOnlyList<GtaLightValues> values) : DrawableLightRules
{
    /// <summary>The rules on a single light with these values.</summary>
    internal static GtaDrawableLightRules Of(GtaLightValues values) => new([values]);

    /// <summary>Each light's values, in the drawable's order.</summary>
    internal IReadOnlyList<GtaLightValues> Values => values;

    internal override int Count => values.Count;

    internal override long Bytes => values.Count * 32L;

    // Kept through the last minute before an hour it comes on at, which it fades in over (LocalLight.TimeFade).
    internal override bool OnDuring(int index, in WorldLightDefinition definition, int hour) => GtaLightRules.OnDuring(definition.TimeFlags, hour);

    internal override bool LightsScene(int index, in WorldLightDefinition definition) => GtaLightRules.LightsScene(definition.Flags);

    internal override (float Inner, float Outer) Cone(int index, float inner, float outer) => GtaLightRules.Cone(inner, outer);

    internal override LocalLight Apply(int index, LocalLight light, in WorldLightDefinition definition, Matrix4x4 transform, bool inside) =>
        GtaLightRules.Apply(light, definition, values[index], transform, inside);
}
