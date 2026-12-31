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
        var slots = new List<RigSlot>();
        // A bone's slot for what is bound whole to it, which rests where the bone does; and for what is skinned, which the
        // file keeps its own inverse for.
        var rigid = new Dictionary<int, int>();
        var skinned = new Dictionary<int, int>();
        int Slot(Dictionary<int, int> of, int bone, Func<int, Matrix4x4?> inverse)
        {
            if (of.TryGetValue(bone, out int known))
                return known;
            int slot = -1;
            if ((uint)bone < (uint)rest.Length && inverse(bone) is { } back)
            {
                slot = slots.Count;
                slots.Add(new RigSlot(bone, back));
            }
            return of[bone] = slot;
        }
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

        var runs = new List<RigRun>();
        var influences = new List<RigInfluence>();
        foreach (var (geometry, binding, index, first) in placed)
        {
            SceneModel model = models[index];
            if (model.Variant == HikariHopper.Rendering.ModelVariant.Damaged || model.Bone < 0 && !ReferenceEquals(model.Drawable.Skeleton, skeleton))
                continue;
            if (model.Bone >= 0 || binding.HasSkin == 0)
            {
                if (Slot(rigid, model.Bone >= 0 ? model.Bone : binding.BoneIndex, Back) is >= 0 and var slot)
                    runs.Add(new RigRun(first, geometry.Vertices.Count, slot));
                continue;
            }
            if (!geometry.Vertices.Layout.TryFind(VertexSemantic.BlendIndices, out VertexElement table) || !geometry.Vertices.Layout.TryFind(VertexSemantic.BlendWeights, out _))
                continue;
            runs.Add(new RigRun(first, geometry.Vertices.Count, -1, influences.Count));
            // Indices are kept as bytes, read back as they are or over 255.
            float scale = table.Format == VertexElementFormat.UNorm8x4 ? 255 : 1;
            int Of(float entry)
            {
                int at = (int)MathF.Round(entry * scale);
                int bone = geometry.BoneIndices.Count == 0 ? at : (uint)at < (uint)geometry.BoneIndices.Count ? geometry.BoneIndices[at] : 0;
                return Math.Max(0, Slot(skinned, bone, Bind));
            }
            for (int i = 0; i < geometry.Vertices.Count; i++)
            {
                Vector4 entries = geometry.Vertices.ReadElement(i, VertexSemantic.BlendIndices), weights = geometry.Vertices.ReadElement(i, VertexSemantic.BlendWeights);
                float sum = weights.X + weights.Y + weights.Z + weights.W;
                influences.Add(new RigInfluence(Of(entries.X), Of(entries.Y), Of(entries.Z), Of(entries.W), sum > 0 ? weights / sum : Vector4.UnitX));
            }
        }
        return runs.Count == 0 || slots.Count == 0 ? null : new SceneRig(models[0].Name,
            [.. skeleton.Bones.Select(bone => new RigBone(bone.ParentIndex, bone.Tag, bone.Translation, bone.Rotation, bone.Scale))],
            [.. slots], [.. runs], [.. influences]);
    }
}
