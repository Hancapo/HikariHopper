using System.Numerics;
using CommonFury.Vertices;
using FiveFury.Drawables;
using HikariHopper.Rendering.Animation;

namespace HikariHopper.Games.Gta5.Rendering;

/// <summary>
/// Which of a scene's vertices follow the bones of its main drawable, the first: its models', bound whole to a bone or
/// skinned to several; and those of a fragment's pieces, each at one of its bones. Not those only drawn damaged, nor its
/// cloth, which moves on its own.
/// </summary>
internal static class GtaRig
{
    /// <param name="placed">The geometries built, with where each one's vertices begin.</param>
    public static SceneRig? Of(IReadOnlyList<SceneModel> models, IReadOnlyList<(DrawableGeometry Geometry, SkeletonBinding Binding, int Model, int FirstVertex)> placed)
    {
        if (models.Count == 0 || models[0].Drawable.Skeleton is not { Bones.Count: > 0 } skeleton)
            return null;
        Matrix4x4[] rest = skeleton.DeriveAbsoluteTransforms();
        Matrix4x4? Back(int bone) => Matrix4x4.Invert(rest[bone], out Matrix4x4 back) ? back : null;
        Matrix4x4? Bind(int bone)
        {
            if (skeleton.CumulativeInverseTransforms.Count != rest.Length)
                return Back(bone);
            // Its fourth column has something else of the bone's.
            Matrix4x4 back = skeleton.CumulativeInverseTransforms[bone];
            (back.M14, back.M24, back.M34, back.M44) = (0, 0, 0, 1);
            return back;
        }

        // What is bound whole to a bone rests where the bone does; what is skinned, the file keeps an inverse of its own for.
        var rig = new SceneRigBuilder(models[0].Name, [.. skeleton.Bones.Select(bone => new RigBone(bone.ParentIndex, bone.Tag, bone.Translation, bone.Rotation, bone.Scale))], Back, Bind);
        foreach (var (geometry, binding, index, first) in placed)
        {
            SceneModel model = models[index];
            if (model.Variant == HikariHopper.Rendering.ModelVariant.Damaged || model.Bone < 0 && !ReferenceEquals(model.Drawable.Skeleton, skeleton))
                continue;
            if (model.Bone >= 0 || binding.HasSkin == 0)
            {
                rig.Bound(model.Bone >= 0 ? model.Bone : binding.BoneIndex, first, geometry.Vertices.Count);
                continue;
            }
            if (!geometry.Vertices.Layout.TryFind(VertexSemantic.BlendIndices, out VertexElement table) || !geometry.Vertices.Layout.TryFind(VertexSemantic.BlendWeights, out _))
                continue;
            // Indices are kept as bytes, read back as they are or over 255.
            float scale = table.Format == VertexElementFormat.UNorm8x4 ? 255 : 1;
            int Of(float entry)
            {
                int at = (int)MathF.Round(entry * scale);
                return geometry.BoneIndices.Count == 0 ? at : (uint)at < (uint)geometry.BoneIndices.Count ? geometry.BoneIndices[at] : 0;
            }
            rig.Skinned(first, geometry.Vertices.Count, i =>
            {
                Vector4 entries = geometry.Vertices.ReadElement(i, VertexSemantic.BlendIndices);
                return (Of(entries.X), Of(entries.Y), Of(entries.Z), Of(entries.W), geometry.Vertices.ReadElement(i, VertexSemantic.BlendWeights));
            });
        }
        return rig.Build();
    }
}
