using System.Numerics;
using System.Text;
using FiveFury.Bounds;
using FiveFury.Drawables;
using FiveFury.Yft;
using HikariHopper.Rendering;

namespace HikariHopper.Games.Gta5.Rendering;

/// <summary>What GTA V's models collide with, shape by shape: a drawable's own bounds, or a fragment's physics by its groups.</summary>
internal static class GtaCollisions
{
    // A vehicle's whole body as one simple shape, for when it's far or parked.
    private static readonly HashSet<string> StandIns = new(StringComparer.OrdinalIgnoreCase) { "chassis_dummy", "chassis_lowlod" };

    /// <summary>A drawable's shapes, where it's placed.</summary>
    public static SceneCollision Of(string name, Bound bound, Matrix4x4 placed, Vector3 origin)
    {
        var shapes = new List<SceneShape>();
        Add(bound, Matrix4x4.Identity, null);
        return SceneCollision.Loose(name, shapes, origin);

        void Add(Bound each, Matrix4x4 at, BoundTypeIncludeFlags? flags)
        {
            if (each is not BoundComposite composite)
                shapes.Add(ShapeOf(each, at, placed, flags, origin));
            else
                foreach (BoundChild child in composite.Children)
                    if (child.Bound is { } inner)
                        Add(inner, (child.Transform?.Matrix ?? Matrix4x4.Identity) * at, child.Flags);
        }
    }

    /// <summary>A fragment's shapes in its physics groups, with what each weighs; none when it has no shapes.</summary>
    public static SceneCollision? Of(string name, PhysicsLod physics, Skeleton? skeleton, Vector3 origin)
    {
        if (physics.CompositeBound is not { } bound)
            return null;
        if (bound is not BoundComposite composite)
            return Of(name, bound, Matrix4x4.Identity, origin);
        (int, string)? BoneOf(int tag) => skeleton?.Bones.Find(bone => bone.Tag == tag) is { } bone ? (tag, bone.Name ?? "") : null;
        var pieces = new List<(int, SceneShape)>();
        // Each child of the physics is the composite's in the same place.
        for (int i = 0; i < composite.Children.Count; i++)
        {
            BoundChild slot = composite.Children[i];
            if (slot.Bound is not { } inner)
                continue;
            PhysicsChild? child = i < physics.Children.Count ? physics.Children[i] : null;
            SceneShape shape = ShapeOf(inner, slot.Transform?.Matrix ?? Matrix4x4.Identity, Matrix4x4.Identity, slot.Flags, origin);
            pieces.Add((child?.OwnerGroupIndex ?? -1, shape with { Mass = child?.UndamagedMass, Bone = child is null ? null : BoneOf(child.BoneId) }));
        }
        ShapeGroup[] groups = [.. physics.Groups.Select((group, g) =>
        {
            PhysicsChild[] own = [.. physics.Children.Where(child => child.OwnerGroupIndex == g)];
            (int, string Name)? bone = own.Length > 0 ? BoneOf(own[0].BoneId) : null;
            string said = group.Name is { Length: > 0 } given ? given : bone is { Name.Length: > 0 } known ? known.Name : $"Group {g + 1}";
            return new ShapeGroup(said, group.ParentGroupIndex == byte.MaxValue ? -1 : group.ParentGroupIndex, own.Sum(child => child.UndamagedMass), bone);
        })];
        SceneCollision all = SceneCollision.Grouped(name, groups, pieces, origin);
        return new SceneCollision(name, [.. all.Shapes.Select(shape => StandIns.Contains(shape.Name) ? shape with { StandIn = true } : shape)], origin);
    }

    private static SceneShape ShapeOf(Bound bound, Matrix4x4 at, Matrix4x4 placed, BoundTypeIncludeFlags? flags, Vector3 origin)
    {
        ShapeKind kind = bound switch
        {
            BoundGeometry => ShapeKind.Mesh,
            BoundBox => ShapeKind.Box,
            BoundSphere => ShapeKind.Sphere,
            BoundCapsule => ShapeKind.Capsule,
            BoundCylinder => ShapeKind.Cylinder,
            BoundDisc => ShapeKind.Disc,
            _ => ShapeKind.Other,
        };
        Matrix4x4.Decompose(at, out _, out Quaternion turned, out _);
        return new SceneShape(-1, "", kind)
        {
            Says = bound is BoundGeometry mesh ? SceneShape.Mesh(mesh.Polygons.Select(polygon => polygon.Type.ToString())) : kind == ShapeKind.Other ? bound.Type.ToString() : kind.ToString(),
            Position = at.Translation, Rotation = turned, Size = bound.Box.Size,
            Surfaces = bound is BoundGeometry geometry ? Surfaces(geometry) : [Surface(bound.Material, 0)],
            Is = Named(flags?.Type ?? 0), Meets = Named(flags?.Include ?? 0),
        }.Drawn(CollisionMesh.Build(bound, at * placed, origin), origin);
    }

    // Its materials, those that are alike once, the one most faces wear first.
    private static SceneSurface[] Surfaces(BoundGeometry mesh)
    {
        var faces = new int[mesh.Materials.Count];
        foreach (BoundPolygon polygon in mesh.Polygons)
            if (polygon.MaterialIndex < faces.Length)
                faces[polygon.MaterialIndex]++;
        return [.. mesh.Materials.Select((material, i) => (material, faces: faces[i])).Where(each => each.faces > 0).GroupBy(each => each.material.Packed & 0xFF_FFFF_FFFF)
            .Select(same => Surface(same.First().material, same.Sum(each => each.faces))).OrderByDescending(surface => surface.Faces)];
    }

    private static SceneSurface Surface(BoundMaterial material, int faces)
    {
        var marks = new List<string>(Named(material.Flags));
        if (material.ProceduralId > 0)
            marks.Add($"Procedural {material.ProceduralId}");
        if (material.RoomId > 0)
            marks.Add($"Room {material.RoomId}");
        if (material.PedDensity > 0)
            marks.Add($"Ped density {material.PedDensity}");
        return new SceneSurface(CollisionMesh.Name(material.Type), CollisionMesh.Colour(material.Type), faces, marks);
    }

    /// <summary>The flags set, each in words: "Shoot through effects" for ShootThroughFx.</summary>
    internal static string[] Named<T>(T flags) where T : struct, Enum
    {
        ulong set = Convert.ToUInt64(flags);
        return [.. Enum.GetValues<T>().Where(flag => Convert.ToUInt64(flag) is var bit && bit != 0 && (set & bit) == bit).Select(flag => Words(flag.ToString()))];
    }

    private static string Words(string name)
    {
        var words = new StringBuilder();
        foreach (char letter in name)
            words.Append(words.Length > 0 && char.IsUpper(letter) ? $" {char.ToLowerInvariant(letter)}" : letter);
        return string.Join(' ', words.ToString().Split(' ').Select(word => word switch { "fx" => "effects", "ai" => "AI", "bvh" => "BVH", _ => word }));
    }
}
