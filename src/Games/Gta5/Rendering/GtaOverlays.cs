using System.Numerics;
using FiveFury.Bounds;
using FiveFury.Drawables;
using FiveFury.Extensions;
using HikariHopper.Rendering;

namespace HikariHopper.Games.Gta5.Rendering;

/// <summary>GTA V's drawables' overlays: their skeletons, their collision and their lights, as <see cref="DrawableOverlays"/> draws them.</summary>
internal static class GtaOverlays
{
    // The game's light types.
    private const byte SpotLight = 2;

    /// <summary>
    /// The overlays of placed drawables, their crosses sized for a scene of <paramref name="radius"/>. A fragment's
    /// collision is its physics composite, <paramref name="fragmentBound"/>, in place of its drawables' own, and its own
    /// lights, <paramref name="fragmentLights"/>, move with its main drawable's bones. A piece placed at another
    /// drawable's bone (a wheel, in a group) often carries that drawable's skeleton: it is drawn once, by its owner.
    /// </summary>
    public static DrawableOverlays Build(IReadOnlyList<SceneModel> models, Bound? fragmentBound, Vector3 origin, float radius,
        IReadOnlyList<DrawableLight>? fragmentLights = null)
    {
        var drawn = new HashSet<Skeleton>(ReferenceEqualityComparer.Instance);
        var skeleton = new ViewportMesh(origin);
        var lights = new ViewportMesh(origin);
        var solid = new List<ViewportVertex>();
        float joint = Math.Max(radius, .1f) * .012f;
        foreach (SceneModel model in models)
        {
            Drawable drawable = model.Drawable;
            Matrix4x4[]? bones = drawable.Skeleton?.DeriveAbsoluteTransforms();
            if (drawable.Skeleton is { } rig && bones is not null && model.Group is null && drawn.Add(rig))
                for (int i = 0; i < rig.Bones.Count && i < bones.Length; i++)
                {
                    Vector3 at = (bones[i] * model.Transform).Translation;
                    DrawableOverlays.Cross(skeleton, at, joint, DrawableOverlays.BoneColour);
                    int parent = rig.Bones[i].ParentIndex;
                    if (parent >= 0 && parent < bones.Length)
                        skeleton.Line((bones[parent] * model.Transform).Translation, at, DrawableOverlays.BoneColour, DrawableOverlays.Width);
                }
            if (fragmentBound is null && drawable.Bound is { } bound)
                Collision(solid, bound, model.Transform, origin);
            foreach (DrawableLight light in drawable.Lights)
                Light(lights, light.Attributes, BoneOf(drawable, bones, light.Attributes.BoneTag) * model.Transform, joint);
        }
        if (fragmentBound is not null)
            Collision(solid, fragmentBound, Matrix4x4.Identity, origin);
        if (fragmentLights is { Count: > 0 } && models.Count > 0)
        {
            SceneModel main = models[0];
            Matrix4x4[]? bones = main.Drawable.Skeleton?.DeriveAbsoluteTransforms();
            foreach (DrawableLight light in fragmentLights)
                Light(lights, light.Attributes, BoneOf(main.Drawable, bones, light.Attributes.BoneTag) * main.Transform, joint);
        }
        return new DrawableOverlays(skeleton.SegmentArray(), lights.SegmentArray()) { Solid = [.. solid] };
    }

    /// <summary>Where the bone tagged <paramref name="tag"/> is, which a light moves with; the drawable's origin without one.</summary>
    internal static Matrix4x4 BoneOf(Drawable drawable, Matrix4x4[]? bones, short tag) =>
        drawable.Skeleton?.FindBone((ushort)tag) is { } bone && bones is not null && bone.Index < bones.Length ? bones[bone.Index] : Matrix4x4.Identity;

    /// <summary>A collision's triangles, relative to the scene's origin.</summary>
    private static void Collision(List<ViewportVertex> solid, Bound bound, Matrix4x4 transform, Vector3 origin)
    {
        ViewportMesh triangles = CollisionMesh.Build(bound, transform);
        foreach (ViewportVertex corner in triangles.Vertices)
            solid.Add(corner with { Position = corner.Position + triangles.Origin - origin });
    }

    private static void Light(ViewportMesh into, LightAttrDef light, Matrix4x4 transform, float size) =>
        DrawableOverlays.Light(into, Vector3.Transform(light.Position, transform), Vector3.TransformNormal(light.Direction, transform),
            Vector3.TransformNormal(light.Tangent, transform), ViewportMesh.Pack(light.Color.R, light.Color.G, light.Color.B), light.Falloff,
            light.LightType == SpotLight ? light.ConeOuterAngle : null, size);
}
