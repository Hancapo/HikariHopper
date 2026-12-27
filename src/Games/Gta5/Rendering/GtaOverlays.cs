using System.Numerics;
using FiveFury;
using FiveFury.Drawables;
using FiveFury.Extensions;
using FiveFury.Yft;
using HikariHopper.Rendering;

namespace HikariHopper.Games.Gta5.Rendering;

/// <summary>GTA V's drawables' overlays: their skeletons, their collision and their lights, as <see cref="DrawableOverlays"/> draws them.</summary>
internal static class GtaOverlays
{
    // The game's light types.
    private const byte SpotLight = 2;

    /// <summary>
    /// The overlays of placed drawables, their crosses sized for a scene of <paramref name="radius"/>. A fragment's
    /// collision is its physics', <paramref name="physics"/>, in place of its drawables' own, and its own lights,
    /// <paramref name="fragmentLights"/>, move with its main drawable's bones. A piece placed at another drawable's bone (a
    /// wheel, in a group) often carries that drawable's skeleton: it is drawn once, by its owner. For a file of a known
    /// edition, <paramref name="target"/>, the collisions can be changed.
    /// </summary>
    public static DrawableOverlays Build(IReadOnlyList<SceneModel> models, PhysicsLod? physics, Vector3 origin, float radius,
        IReadOnlyList<DrawableLight>? fragmentLights = null, GameTarget? target = null)
    {
        var drawn = new HashSet<Skeleton>(ReferenceEqualityComparer.Instance);
        var skeletons = new List<SceneSkeleton>();
        var lights = new ViewportMesh(origin);
        var collisions = new List<SceneCollision>();
        if (physics is not null && models.Count > 0 && GtaCollisions.Of(models[0].Name, physics, models[0].Drawable.Skeleton, origin) is { } whole)
            collisions.Add(target is { } edition ? new GtaCollisionEditing(models[0].Name, physics, models[0].Drawable.Skeleton, edition, origin).Read() : whole);
        float joint = Math.Max(radius, .1f) * .012f;
        foreach (SceneModel model in models)
        {
            Drawable drawable = model.Drawable;
            Matrix4x4[]? bones = drawable.Skeleton?.DeriveAbsoluteTransforms();
            if (drawable.Skeleton is { } rig && bones is not null && model.Group is null && drawn.Add(rig))
                DrawableOverlays.Add(skeletons, new SceneSkeleton(model.Name, [.. rig.Bones.Take(bones.Length).Select((bone, i) =>
                    BoneOf(bone, i, (bones[i] * model.Transform).Translation, drawable.Joints))]));
            if (physics is null && drawable.Bound is { } bound)
                collisions.Add(target is { } edition ? new GtaCollisionEditing(model.Name, drawable, edition, model.Transform, origin).Read()
                    : GtaCollisions.Of(model.Name, bound, model.Transform, origin));
            foreach (DrawableLight light in drawable.Lights)
                Light(lights, light.Attributes, BoneOf(drawable, bones, light.Attributes.BoneTag) * model.Transform, joint);
        }
        if (fragmentLights is { Count: > 0 } && models.Count > 0)
        {
            SceneModel main = models[0];
            Matrix4x4[]? bones = main.Drawable.Skeleton?.DeriveAbsoluteTransforms();
            foreach (DrawableLight light in fragmentLights)
                Light(lights, light.Attributes, BoneOf(main.Drawable, bones, light.Attributes.BoneTag) * main.Transform, joint);
        }
        return new DrawableOverlays(lights.SegmentArray()) { Skeletons = skeletons, Collisions = [.. collisions.Where(collision => collision.Count > 0)] };
    }

    private static SceneBone BoneOf(Bone bone, int index, Vector3 at, DrawableJoints? joints)
    {
        // The flags' channels, three bits each for X, Y and Z with whether they're limited in the fourth.
        BoneFreedom Free(int first, (Vector3 Least, Vector3 Most)? limits)
        {
            int bits = (int)bone.Flags >> first;
            bool limited = (bits & 8) != 0;
            return new BoneFreedom((BoneAxes)(bits & 7), limited, limited ? limits?.Least : null, limited ? limits?.Most : null);
        }
        (Vector3, Vector3)? Of(List<JointVectorLimit>? all) => all?.Find(limit => limit.BoneId == bone.Tag) is { } limit ? (limit.Minimum, limit.Maximum) : null;
        return new SceneBone(index, bone.ParentIndex, bone.Name is { Length: > 0 } name ? name : $"bone_{index}", bone.Tag,
            bone.Translation, bone.Rotation, bone.Scale, at,
            Free(0, joints?.RotationLimits.Find(limit => limit.BoneId == bone.Tag) is { } turn ? Angles(turn) : null),
            Free(4, Of(joints?.TranslationLimits)), Free(8, Of(joints?.ScaleLimits)));
    }

    /// <summary>
    /// How far a joint turns about each axis, in degrees; none for one limited another way. Limits given as angles have
    /// the least about X, Y and Z in the first control point's three numbers, and the most in the second's.
    /// </summary>
    internal static (Vector3 Least, Vector3 Most)? Angles(JointRotationLimit limit)
    {
        const float Degrees = 180 / MathF.PI;
        static Vector3 Of(JointControlPoint point) => new(point.MaxSwing, point.MinTwist, point.MaxTwist);
        if (limit.UseEulerAngles != 0)
            return (Of(limit.ControlPoints[0]) * Degrees, Of(limit.ControlPoints[1]) * Degrees);
        if (limit.DegreesOfFreedom != JointDegreesOfFreedom.One)
            return null;
        Vector3 a = limit.TwistAxis * limit.TwistLimitMinimum * Degrees, b = limit.TwistAxis * limit.TwistLimitMaximum * Degrees;
        return (Vector3.Min(a, b), Vector3.Max(a, b));
    }

    /// <summary>Where the bone tagged <paramref name="tag"/> is, which a light moves with; the drawable's origin without one.</summary>
    internal static Matrix4x4 BoneOf(Drawable drawable, Matrix4x4[]? bones, short tag) =>
        drawable.Skeleton?.FindBone((ushort)tag) is { } bone && bones is not null && bone.Index < bones.Length ? bones[bone.Index] : Matrix4x4.Identity;

    private static void Light(ViewportMesh into, LightAttrDef light, Matrix4x4 transform, float size) =>
        DrawableOverlays.Light(into, Vector3.Transform(light.Position, transform), Vector3.TransformNormal(light.Direction, transform),
            Vector3.TransformNormal(light.Tangent, transform), ViewportMesh.Pack(light.Color.R, light.Color.G, light.Color.B), light.Falloff,
            light.LightType == SpotLight ? light.ConeOuterAngle : null, size);
}
