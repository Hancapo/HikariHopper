using System.Numerics;
using HikariHopper.Rendering.World;

namespace HikariHopper.Games.Rdr2.Rendering;

/// <summary>What Red Dead Redemption 2 gives a light beyond its definition's, as its extension has it (CLightAttrDef).</summary>
/// <param name="ExtraFlags">Its extra flags: 0x100, it shines with the sky; 0x200, it fades by the inverse square.</param>
/// <param name="Bias">What's added to the square of the distance it fades by.</param>
/// <param name="InnerHard">How near it there's no light at all.</param>
/// <param name="InnerSoft">How near it the light is whole again.</param>
/// <param name="Wrap">How far round a surface it reaches: at one, to its back.</param>
/// <param name="Spread">How much it lights every side alike: at one, it does.</param>
/// <param name="FadeDistance">How far off it fades out, in metres; nought for never.</param>
/// <param name="SpecularFadeDistance">How far off its specular does.</param>
/// <param name="Plane">What it lights only the front of, by flag 0x40000: its normal and how far behind the light it is.</param>
/// <param name="Sky">How much of the sky's light it takes, and how much of its strength and its colour that gives.</param>
internal readonly record struct Rdr2LightValues(uint ExtraFlags, float Bias, float InnerHard, float InnerSoft, float Wrap, float Spread,
    byte FadeDistance, byte SpecularFadeDistance, Vector4 Plane, Vector3 Sky);

/// <summary>
/// How Red Dead Redemption 2 lights with a lamp, a drawable's or an entity's own, traced from its code: its falloff and
/// wrap, the cone clamped to 1 to 89 degrees, the light of the windows that's the sky's, and which side of the walls it's
/// on. A light's own, its definition carrying it.
/// </summary>
internal sealed class Rdr2LightRules(Rdr2LightValues values) : DrawableLightRules, IEquatable<Rdr2LightRules>
{
    // CLightAttr's flags: only what's in interiors, only what's outside; those that light both without either; no highlight;
    // a culling plane.
    private const uint InteriorOnly = 1, ExteriorOnly = 2, Both = 0x2004018, NoSpecular = 0x2000, UseCullPlane = 0x40000;
    private const uint TimesSky = 0x100, InverseSquare = 0x200;

    public Rdr2LightValues Values { get; } = values;

    internal override int Count => 1;

    internal override long Bytes => 80;

    internal override bool OnDuring(int index, in WorldLightDefinition definition, int hour) => WorldLightBinding.ActiveAt(definition, hour);

    internal override bool LightsScene(int index, in WorldLightDefinition definition) => true;

    internal override (float Inner, float Outer) Cone(int index, float inner, float outer)
    {
        float wide = Math.Clamp(float.IsFinite(outer) ? outer : 1, 1, 89);
        return (inner >= 1 ? Math.Min(wide - 1, inner) : Math.Min(wide, 1), wide);
    }

    internal override LocalLight Apply(int index, LocalLight light, in WorldLightDefinition definition, Matrix4x4 transform, bool inside)
    {
        uint flags = definition.Flags, shown = 0;
        // Its own side of the walls: the one it says, else where it is.
        if ((flags & ExteriorOnly) != 0 && !inside)
            shown |= LocalLightFlags.ExteriorOnly;
        else if ((flags & InteriorOnly) != 0 || inside && (flags & Both) == 0)
            shown |= LocalLightFlags.InteriorOnly;
        else if ((flags & (ExteriorOnly | Both)) is ExteriorOnly or 0)
            shown |= LocalLightFlags.ExteriorOnly;
        if ((flags & NoSpecular) != 0)
            shown |= LocalLightFlags.NoSpecular;
        if ((Values.ExtraFlags & InverseSquare) != 0)
            shown |= LocalLightFlags.InverseSquare;
        Vector3 sky = Values.Sky;
        if ((Values.ExtraFlags & TimesSky) != 0)
            (shown, sky) = (shown | LocalLightFlags.TimesSky, Vector3.One);

        float hard = Values.InnerHard * Values.InnerHard, soft = MathF.Max(Values.InnerSoft, Values.InnerHard);
        float across = 1 / MathF.Max(soft * soft - hard, 1e-6f);
        float whole = 1 / ((1 + Values.Wrap) * (1 + Values.Wrap)), wrapped = Values.Wrap * whole;
        Vector4 plane = default;
        if ((flags & UseCullPlane) != 0)
        {
            Vector3 normal = Vector3.TransformNormal(new(Values.Plane.X, Values.Plane.Y, Values.Plane.Z), transform);
            if (float.IsFinite(normal.LengthSquared()) && normal.LengthSquared() > 1e-12f && float.IsFinite(Values.Plane.W))
                plane = new Vector4(normal, -Vector3.Dot(light.Position - normal * Values.Plane.W, normal));
        }
        return light with
        {
            Flags = shown,
            FadeDistance = Values.FadeDistance,
            SpecularFadeDistance = Values.SpecularFadeDistance,
            CullPlane = plane,
            Shape = new LocalLightShape(Values.Bias, across, -hard * across, whole - Values.Spread * whole,
                (.25f - wrapped) * Values.Spread + wrapped, sky),
        };
    }

    public bool Equals(Rdr2LightRules? other) => other is not null && Values == other.Values;

    public override bool Equals(object? other) => Equals(other as Rdr2LightRules);

    public override int GetHashCode() => Values.GetHashCode();
}
