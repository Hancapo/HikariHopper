using System.Numerics;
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

    /// <summary>A drawable's shapes, where it's placed; each as <paramref name="draw"/> has it where its file puts it, if it's given.</summary>
    public static SceneCollision Of(string name, Bound bound, Matrix4x4 placed, Vector3 origin, Func<Bound, Matrix4x4, SceneShape>? draw = null)
    {
        draw ??= (each, at) => ShapeOf(each, at, placed, origin);
        var shapes = new List<SceneShape>();
        Add(bound, Matrix4x4.Identity);
        return SceneCollision.Loose(name, shapes, origin);

        void Add(Bound each, Matrix4x4 at)
        {
            if (each is not BoundComposite composite)
                shapes.Add(draw(each, at) with { Slot = shapes.Count, Alone = each == bound });
            else
                foreach (BoundChild child in composite.Children)
                    if (child.Bound is { } inner)
                        Add(inner, (child.Transform?.Matrix ?? Matrix4x4.Identity) * at);
        }
    }

    /// <summary>A fragment's shapes in its physics groups, with what each weighs; none when it has no shapes.</summary>
    public static SceneCollision? Of(string name, PhysicsLod physics, Skeleton? skeleton, Vector3 origin, Func<Bound, Matrix4x4, SceneShape>? draw = null)
    {
        if (physics.CompositeBound is not { } bound)
            return null;
        if (bound is not BoundComposite composite)
            return Of(name, bound, Matrix4x4.Identity, origin, draw);
        draw ??= (each, at) => ShapeOf(each, at, Matrix4x4.Identity, origin);
        (int, string)? BoneOf(int tag) => skeleton?.Bones.Find(bone => bone.Tag == tag) is { } bone ? (tag, bone.Name ?? "") : null;
        var pieces = new List<(int, SceneShape)>();
        // Each child of the physics is the composite's in the same place.
        for (int i = 0; i < composite.Children.Count; i++)
        {
            BoundChild slot = composite.Children[i];
            if (slot.Bound is not { } inner)
                continue;
            PhysicsChild? child = i < physics.Children.Count ? physics.Children[i] : null;
            SceneShape shape = draw(inner, slot.Transform?.Matrix ?? Matrix4x4.Identity);
            pieces.Add((child?.OwnerGroupIndex ?? -1, shape with { Slot = pieces.Count, Mass = child?.UndamagedMass, Bone = child is null ? null : BoneOf(child.BoneId) }));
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

    /// <summary>What a shape is.</summary>
    public static ShapeKind KindOf(Bound bound) => bound switch
    {
        BoundGeometry => ShapeKind.Mesh,
        BoundBox => ShapeKind.Box,
        BoundSphere => ShapeKind.Sphere,
        BoundCapsule => ShapeKind.Capsule,
        BoundCylinder => ShapeKind.Cylinder,
        BoundDisc => ShapeKind.Disc,
        _ => ShapeKind.Other,
    };

    /// <summary>A shape where its file puts it, <paramref name="at"/>, in a drawable that's <paramref name="placed"/>.</summary>
    public static SceneShape ShapeOf(Bound bound, Matrix4x4 at, Matrix4x4 placed, Vector3 origin)
    {
        ShapeKind kind = KindOf(bound);
        Matrix4x4.Decompose(at, out _, out Quaternion turned, out _);
        return new SceneShape(-1, "", kind)
        {
            Says = bound is BoundGeometry mesh ? SceneShape.Mesh(mesh.Polygons.Select(polygon => polygon.Type.ToString())) : kind == ShapeKind.Other ? bound.Type.ToString() : kind.ToString(),
            Position = at.Translation, Rotation = turned, Size = bound.Box.Size,
            Surfaces = bound is BoundGeometry geometry ? [.. Surfaces(geometry).Select(surface => new SceneSurface(CollisionMesh.Name(surface.Type), surface.Faces))] : [new SceneSurface(CollisionMesh.Name(bound.Material.Type), 0)],
        }.Drawn(CollisionMesh.Build(bound, at * placed, origin), origin);
    }

    /// <summary>A mesh's materials and how many faces wear each, those that are alike once, the one most faces wear first.</summary>
    public static (BoundMaterialType Type, int Faces)[] Surfaces(BoundGeometry mesh)
    {
        var faces = new int[mesh.Materials.Count];
        foreach (BoundPolygon polygon in mesh.Polygons)
            if (polygon.MaterialIndex < faces.Length)
                faces[polygon.MaterialIndex]++;
        return [.. mesh.Materials.Select((material, i) => (material, faces: faces[i])).Where(each => each.faces > 0).GroupBy(each => each.material.Type)
            .Select(same => (same.Key, Faces: same.Sum(each => each.faces))).OrderByDescending(surface => surface.Faces)];
    }
}
