using System.Numerics;
using CommonFury.Numerics;
using FiveFury.Bounds;
using FiveFury.Drawables;
using FiveFury.Yft;
using HikariHopper.Rendering;

namespace HikariHopper.Tests;

/// <summary>What a model collides with, as shapes: read from GTA V's files, and drawn as lines with the picked one filled.</summary>
public sealed class CollisionShapesTests
{
    private static BoundBox Box(float size = 1)
    {
        var box = new BoundBox(new Aabb3(new Vector3(-size / 2), new Vector3(size / 2)));
        box.Material.Type = (BoundMaterialType)4;
        return box;
    }

    // A car: its body, a door of two boxes with a window on it, a wheel, and the box that stands in for it all.
    internal static PhysicsLod Car()
    {
        var composite = new BoundComposite();
        var physics = new PhysicsLod { CompositeBound = composite };
        void Group(string name, byte parent) => physics.Groups.Add(new PhysicsGroup { Name = name, ParentGroupIndex = parent });
        void Child(byte group, Bound bound, Vector3 at, float mass, ushort bone)
        {
            composite.Children.Add(new BoundChild(bound) { Transform = new BoundTransform(Matrix4x4.CreateTranslation(at)) });
            physics.Children.Add(new PhysicsChild { OwnerGroupIndex = group, UndamagedMass = mass, BoneId = bone });
        }
        Group("chassis", 255);
        Group("door", 0);
        Group("window", 1);
        Group("wheel", 0);
        Group("chassis_dummy", 0);
        Child(0, Box(2), default, 1000, 0);
        Child(1, Box(), new Vector3(3, 0, 0), 10, 10);
        Child(1, Box(), new Vector3(3, 0, 1), 5, 10);
        Child(2, Box(), new Vector3(3, 0, 2), 1, 10);
        Child(3, new BoundDisc(default, .3f, .1f), new Vector3(-3, 0, 0), 20, 0);
        Child(4, Box(12), default, 1100, 0);
        return physics;
    }

    private static Skeleton Bones()
    {
        var skeleton = new Skeleton();
        skeleton.Bones.Add(new Bone { Name = "root", Tag = 0, Index = 0 });
        skeleton.Bones.Add(new Bone { Name = "door_bone", Tag = 10, Index = 1, ParentIndex = 0 });
        return skeleton;
    }

    internal static SceneCollision CarShapes(Vector3 origin = default) => GtaCollisions.Of("car", Car(), Bones(), origin)!;

    [Fact]
    public void A_fragments_shapes_hang_as_its_groups_do()
    {
        SceneCollision car = CarShapes();
        Assert.Equal(["chassis", "door", "Box 1", "Box 2", "window", "wheel", "chassis_dummy"], car.Shapes.Select(shape => shape.Name));
        Assert.Equal([-1, 0, 1, 1, 1, 0, 0], Enumerable.Range(0, car.Count).Select(car.Above));
        Assert.Equal([ShapeKind.Box, ShapeKind.Group, ShapeKind.Box, ShapeKind.Box, ShapeKind.Box, ShapeKind.Disc, ShapeKind.Box], car.Shapes.Select(shape => shape.Kind));
        // A group weighs what its shapes do, and is drawn as them, not as the group that hangs from it.
        Assert.Equal((15f, "2 shapes"), (car.Shapes[1].Mass, car.Shapes[1].Says));
        Assert.Equal([2, 3], car.Drawn(1));
        Assert.Equal([0], car.Drawn(0));
        Assert.Equal((10, "door_bone"), car.Shapes[3].Bone);
        Assert.Equal(new Vector3(3, 0, 1), car.Shapes[3].Position);
        Assert.Equal([6], Enumerable.Range(0, car.Count).Where(i => car.Shapes[i].StandIn));
    }

    [Fact]
    public void A_mesh_says_its_faces_and_its_materials_flags()
    {
        var mesh = new BoundGeometry();
        mesh.Vertices.AddRange([new(0, 0, 0), new(2, 0, 0), new(2, 2, 0), new(0, 2, 0), new(0, 0, 3)]);
        mesh.Materials.Add(new BoundMaterial { Type = (BoundMaterialType)1 });
        mesh.Materials.Add(new BoundMaterial { Type = (BoundMaterialType)4, Flags = BoundMaterialFlags.SeeThrough | BoundMaterialFlags.ShootThroughFx, RoomId = 3 });
        mesh.Polygons.Add(new BoundTriangle(0, 1, 2) { MaterialIndex = 1 });
        mesh.Polygons.Add(new BoundTriangle(0, 2, 3) { MaterialIndex = 1 });
        mesh.Polygons.Add(new BoundPolygonSphere { Center = 4, Radius = 1 });
        var composite = new BoundComposite();
        composite.Children.Add(new BoundChild(mesh) { Flags = new BoundTypeIncludeFlags(BoundCompositeFlags.MapWeapon, BoundCompositeFlags.Ped | BoundCompositeFlags.VehicleNotBvh) });
        SceneShape shape = Assert.Single(GtaCollisions.Of("wall", composite, Matrix4x4.Identity, Vector3.Zero).Shapes);
        Assert.Equal(("Mesh", "Mesh, 2 triangles, 1 sphere"), (shape.Name, shape.Says));
        Assert.Equal([("Tarmac", 2), (CollisionMesh.Name((BoundMaterialType)1), 1)], shape.Surfaces.Select(surface => (surface.Name, surface.Faces)));
        Assert.Equal(["See through", "Shoot through effects", "Room 3"], shape.Surfaces[0].Marks);
        Assert.Equal(["Map weapon"], shape.Is);
        Assert.Equal(["Vehicle not BVH", "Ped"], shape.Meets);
        // The square's four sides, not the line across it, and the sphere's three circles.
        Assert.Equal(4 + 3 * 24, shape.Edges.Length);
    }

    [Fact]
    public void Wheels_and_cylinders_are_drawn_as_wide_as_their_boxes()
    {
        ViewportMesh wheel = CollisionMesh.Build(new FiveFury.Ybn.Ybn(new BoundDisc(default, .3f, .1f)));
        Assert.Empty(wheel.Skipped);
        // Flat across X: a tenth either way, and four tenths out.
        Assert.Equal(new Vector3(.1f, .4f, .4f), Most(wheel), new Near(1e-4f));
        ViewportMesh post = CollisionMesh.Build(new FiveFury.Ybn.Ybn(new BoundCylinder(default, .5f, 4)));
        Assert.Equal(new Vector3(.5f, 2, .5f), Most(post), new Near(1e-4f));

        static Vector3 Most(ViewportMesh mesh) => mesh.Vertices.Select(corner => corner.Position + mesh.Origin).Aggregate(Vector3.Max);
    }

    [Fact]
    public void The_picked_shape_is_filled_in_the_selections_colour_and_the_rest_are_lines()
    {
        var origin = new Vector3(1, 2, 3);
        var shapes = new CollisionShapes([CarShapes(origin)], origin);
        (ViewportVertex[] faces, ViewportSegment[] lines) = shapes.Build(new HashSet<ScenePick>());
        Assert.Empty(faces);
        // Five boxes, and a wheel's two circles and four sides.
        Assert.Equal(5 * 12 + 2 * 24 + 4, lines.Length);
        Assert.DoesNotContain(lines, line => line.Colour == BoneShapes.Picked);

        // The door: its two boxes.
        (faces, lines) = shapes.Build(new HashSet<ScenePick>(), new ScenePick(0, 1));
        Assert.Equal(2 * 12 * 3, faces.Length);
        Assert.All(faces, corner => Assert.Equal(BoneShapes.Picked & 0xFFFFFF, corner.Colour));
        Assert.All(faces, corner => Assert.InRange((corner.Position + origin).X, 2.5f - 1e-3f, 3.5f + 1e-3f));
        Assert.Equal(2 * 12, lines.Count(line => line.Colour == BoneShapes.Picked));

        // Hidden, one isn't drawn, but for as long as it's picked.
        var hidden = new HashSet<ScenePick> { new(0, 6) };
        Assert.Equal(4 * 12 + 2 * 24 + 4, shapes.Build(hidden).Lines.Length);
        Assert.Equal(12 * 3, shapes.Build(hidden, new ScenePick(0, 6)).Faces.Length);
    }

    [Fact]
    public void A_ray_finds_the_nearest_shape_that_shows()
    {
        var origin = new Vector3(1, 2, 3);
        var shapes = new CollisionShapes([CarShapes(origin)], origin);
        var eye = new Vector3(3, -20, 0);
        Assert.Equal(new ScenePick(0, 6), shapes.At(eye, Vector3.UnitY, new HashSet<ScenePick>()));
        var hidden = new HashSet<ScenePick> { new(0, 6) };
        Assert.Equal(new ScenePick(0, 2), shapes.At(eye, Vector3.UnitY, hidden));
        Assert.Null(shapes.At(eye with { X = 5 }, Vector3.UnitY, hidden));
        Assert.Null(shapes.At(eye, -Vector3.UnitY, hidden));
    }

    private sealed class Near(float within) : IEqualityComparer<Vector3>
    {
        public bool Equals(Vector3 a, Vector3 b) => Vector3.Distance(a, b) < within;
        public int GetHashCode(Vector3 value) => 0;
    }
}
