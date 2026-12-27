using System.Globalization;
using System.Numerics;
using CommonFury.Collisions;
using RedFury.Collisions;
using RedFury.Yft;
using HikariHopper.Rendering;

namespace HikariHopper.Games.Rdr2.Rendering;

/// <summary>
/// What RDR2's models collide with, shape by shape: a drawable's own bounds, or a fragment's physics by its groups. Their
/// materials are named from the game's materials.meta.
/// </summary>
internal static class Rdr2Collisions
{
    /// <summary>The collisions of a fragment, by its physics, or of each drawable that has one, where it's placed.</summary>
    public static List<SceneCollision> Of(IReadOnlyList<Rdr2Scene.Placed> models, Yft? fragment, CollisionMaterialCatalog? catalog, Vector3 origin)
    {
        if (fragment is not null && models.Count > 0 && Physics(fragment) is { CompositeBound: { } whole } physics)
            return [Of(models[0].Name, whole, physics, models[0].Drawable.Skeleton, catalog, origin)];
        var collisions = new List<SceneCollision>();
        // A drawable placed more than once (a fragment's, by what's damaged) has its collision once.
        var seen = new HashSet<Bound>(ReferenceEqualityComparer.Instance);
        foreach (Rdr2Scene.Placed model in models)
            if (model.Drawable.EmbeddedCollision is { } bound && seen.Add(bound))
                collisions.Add(SceneCollision.Loose(model.Name, [.. bound.Instances().Where(each => each.Bound.Kind != BoundKind.Composite)
                    .Select(each => ShapeOf(each.Bound, each.Transform, model.Transform, catalog, origin))], origin));
        collisions.RemoveAll(collision => collision.Count == 0);
        return collisions;
    }

    /// <summary>A fragment's physics; null when it has none that can be read.</summary>
    internal static FragmentPhysicsLod? Physics(Yft fragment)
    {
        try
        {
            return FragmentPhysics.Read(fragment).FirstOrDefault(lod => lod is not null);
        }
        catch (Exception error) when (error is InvalidDataException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    private static SceneCollision Of(string name, Bound whole, FragmentPhysicsLod physics, RedFury.Drawables.Skeleton? skeleton, CollisionMaterialCatalog? catalog, Vector3 origin)
    {
        var pieces = new List<(int, SceneShape)>();
        // Each child of the physics is the composite's in the same place.
        IReadOnlyList<BoundChild?> slots = whole is CompositeBound composite ? composite.ChildSlots : [];
        for (int i = 0; i < slots.Count; i++)
        {
            if (slots[i] is not { } slot)
                continue;
            FragmentPhysicsChild? child = i < physics.Children.Count ? physics.Children[i] : null;
            foreach (BoundInstance inner in slot.Bound.Instances().Where(each => each.Bound.Kind != BoundKind.Composite))
                pieces.Add((child?.OwnerGroupIndex ?? -1, ShapeOf(inner.Bound, inner.Transform * slot.Transform.Matrix, Matrix4x4.Identity, catalog, origin) with { Mass = child?.UndamagedMass }));
        }
        if (whole is not CompositeBound)
            pieces.Add((0, ShapeOf(whole, Matrix4x4.Identity, Matrix4x4.Identity, catalog, origin)));
        return SceneCollision.Grouped(name, [.. physics.Groups.Select((group, g) =>
        {
            RedFury.Drawables.Bone? bone = skeleton?.Bones.FirstOrDefault(each => each.Tag == group.BoneId);
            return new ShapeGroup(group.Name.Length > 0 ? group.Name : bone is { Name.Length: > 0 } ? bone.Name : string.Create(CultureInfo.InvariantCulture, $"Group {g + 1}"),
                group.ParentGroupIndex, physics.Children.Where(child => child.OwnerGroupIndex == g).Sum(child => child.UndamagedMass),
                bone is null ? null : (bone.Tag, bone.Name));
        })], pieces, origin);
    }

    private static SceneShape ShapeOf(Bound bound, Matrix4x4 at, Matrix4x4 placed, CollisionMaterialCatalog? catalog, Vector3 origin)
    {
        ShapeKind kind = bound.Kind switch
        {
            BoundKind.Geometry or BoundKind.GeometryBvh => ShapeKind.Mesh,
            BoundKind.Box => ShapeKind.Box,
            BoundKind.Sphere => ShapeKind.Sphere,
            BoundKind.Capsule => ShapeKind.Capsule,
            BoundKind.Cylinder => ShapeKind.Cylinder,
            _ => ShapeKind.Other,
        };
        Matrix4x4.Decompose(at, out _, out Quaternion turned, out _);
        var geometry = bound as GeometryBound;
        return new SceneShape(-1, "", kind)
        {
            Says = geometry is not null ? SceneShape.Mesh(geometry.Polygons.Select(polygon => polygon.Kind.ToString())) : bound.Kind.ToString(),
            Position = at.Translation, Rotation = turned, Size = bound.BoxMax - bound.BoxMin,
            Surfaces = geometry is null ? [Surface((ushort)bound.MaterialWord1, 0, catalog)]
                : [.. geometry.Polygons.GroupBy(polygon => polygon.MaterialIndex < geometry.Materials.Count ? geometry.Materials[polygon.MaterialIndex].MaterialId : (ushort)0)
                    .OrderByDescending(same => same.Count()).Select(same => Surface(same.Key, same.Count(), catalog))],
        }.Drawn(Rdr2CollisionMesh.Build(bound, at * placed, catalog, origin), origin);
    }

    private static SceneSurface Surface(ushort id, int faces, CollisionMaterialCatalog? catalog)
    {
        (string name, uint colour) = Rdr2CollisionMesh.Material(id, catalog);
        return new SceneSurface(name, colour, faces, []);
    }
}
