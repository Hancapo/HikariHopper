using System.Numerics;
using Avalonia.Headless.XUnit;
using Hikari;
using CommonFury.Numerics;
using FiveFury;
using FiveFury.Bounds;
using FiveFury.Drawables;
using FiveFury.Yft;
using HikariHopper.Core;
using HikariHopper.Rendering;
using HikariHopper.ViewModels;
using HikariHopper.Views;

namespace HikariHopper.Tests;

/// <summary>What a model collides with, changed: in the file's own shapes, in the viewer's list to undo, and saved.</summary>
public sealed class CollisionEditingTests
{
    private static GtaCollisionEditing Editing(PhysicsLod physics) => new("car", physics, null, GameTarget.Legacy, default);

    // A square of two triangles of one material and a third of another, standing at a place.
    private static Drawable Wall()
    {
        var mesh = new BoundGeometry();
        mesh.Vertices.AddRange([new(0, 0, 0), new(2, 0, 0), new(2, 2, 0), new(0, 2, 0), new(0, 0, 3)]);
        mesh.Materials.Add(new BoundMaterial { Type = (BoundMaterialType)1 });
        mesh.Materials.Add(new BoundMaterial { Type = (BoundMaterialType)4 });
        mesh.Polygons.Add(new BoundTriangle(0, 1, 2) { MaterialIndex = 1 });
        mesh.Polygons.Add(new BoundTriangle(0, 2, 3) { MaterialIndex = 1 });
        mesh.Polygons.Add(new BoundTriangle(0, 1, 4) { MaterialIndex = 0 });
        mesh.RecalculateQuantization();
        mesh.RecalculateMetrics();
        var composite = new BoundComposite();
        composite.Children.Add(new BoundChild(mesh) { Transform = new BoundTransform(Matrix4x4.CreateTranslation(5, 0, 0)) });
        composite.RecalculateMetrics();
        return new Drawable { Bound = composite };
    }

    private static GtaCollisionEditing Editing(Drawable drawable) => new("wall", drawable, GameTarget.Legacy, Matrix4x4.Identity, default);

    [Fact]
    public void A_shape_is_made_another_kind_in_the_box_it_filled()
    {
        PhysicsLod car = CollisionShapesTests.Car();
        GtaCollisionEditing editing = Editing(car);
        object before = editing.Capture();
        Bound chassis = ((BoundComposite)car.CompositeBound!).Children[0].Bound!;
        foreach (ShapeKind kind in editing.Kinds)
        {
            Assert.True(editing.Change(0, new ShapeEdit.Kind(kind)));
            SceneShape shape = editing.Read().Shapes[0];
            Assert.Equal((kind, "Tarmac", 1000f), (shape.Kind, Assert.Single(shape.Surfaces).Name, shape.Mass));
            Assert.Equal(2, shape.Size.Y, 3);
            Assert.NotEmpty(shape.Faces);
            editing.Restore(before);
        }
        // Put back, it's the file's own.
        Assert.Same(chassis, ((BoundComposite)car.CompositeBound!).Children[0].Bound);
        Assert.False(editing.Change(0, new ShapeEdit.Kind(ShapeKind.Mesh)));
        Assert.False(editing.Change(40, new ShapeEdit.Kind(ShapeKind.Box)));
    }

    [Fact]
    public void A_round_shapes_width_is_the_same_both_ways()
    {
        GtaCollisionEditing editing = Editing(CollisionShapesTests.Car());
        editing.Change(1, new ShapeEdit.Kind(ShapeKind.Cylinder));
        Assert.True(editing.Change(1, new ShapeEdit.Size(0, .5f)));
        Assert.True(editing.Change(1, new ShapeEdit.Size(1, 4)));
        Assert.Equal(new Vector3(.5f, 4, .5f), editing.Read().Shapes[2].Size);
        // A capsule is no shorter than it's wide.
        editing.Change(1, new ShapeEdit.Kind(ShapeKind.Capsule));
        Assert.True(editing.Change(1, new ShapeEdit.Size(1, .25f)));
        Assert.Equal(new Vector3(.25f), editing.Read().Shapes[2].Size);
    }

    [Fact]
    public void The_boxes_and_masses_of_what_holds_a_shape_follow_it()
    {
        PhysicsLod car = CollisionShapesTests.Car();
        car.Groups[1].TotalUndamagedMass = 15;
        car.UndamagedArchetype = new PhysicsDampArchetype { Bound = car.CompositeBound, Mass = 2136, InverseMass = 1 / 2136f };
        car.LinkAttachments = new PhysicsTransforms();
        car.LinkAttachments.Matrices.AddRange(((BoundComposite)car.CompositeBound!).Children.Select(child => child.Transform!.Value.Matrix));
        // A door is a piece of its own too, that collides as the same shape.
        car.Children[1].UndamagedDrawable = new FragmentDrawable(new Drawable()) { Bound = ((BoundComposite)car.CompositeBound).Children[1].Bound };
        GtaCollisionEditing editing = Editing(car);
        object before = editing.Capture();

        Assert.True(editing.Change(1, new ShapeEdit.Position(0, 20)));
        Assert.Equal(new Vector3(20, 0, 0), editing.Read().Shapes[2].Position);
        Assert.Equal(20.5f, car.CompositeBound.Box.Maximum.X, 3);
        Assert.Equal(new Vector3(20, 0, 0), car.LinkAttachments.Matrices[1].Translation);

        Quaternion turn = EulerAngles.Rotation(new Vector3(0, 0, 45));
        Assert.True(editing.Change(1, new ShapeEdit.Rotation(turn)));
        Assert.Equal(45, EulerAngles.Of(editing.Read().Shapes[2].Rotation).Z, 2);
        Assert.Equal(20 + MathF.Sqrt(.5f), car.CompositeBound.Box.Maximum.X, 3);

        Assert.True(editing.Change(1, new ShapeEdit.Mass(110)));
        Assert.Equal((110f, 115f, 2236f), (car.Children[1].UndamagedMass, car.Groups[1].TotalUndamagedMass, car.UndamagedArchetype.Mass));
        Assert.Equal(1 / 2236f, car.UndamagedArchetype.InverseMass, 7);

        Assert.True(editing.Change(1, new ShapeEdit.Kind(ShapeKind.Sphere)));
        Assert.Same(((BoundComposite)car.CompositeBound).Children[1].Bound, car.Children[1].UndamagedDrawable!.Bound);

        editing.Restore(before);
        Assert.Equal((10f, 15f, 2136f), (car.Children[1].UndamagedMass, car.Groups[1].TotalUndamagedMass, car.UndamagedArchetype.Mass));
        Assert.Equal(new Vector3(3, 0, 0), car.LinkAttachments.Matrices[1].Translation);
        Assert.IsType<BoundBox>(car.Children[1].UndamagedDrawable!.Bound);
    }

    [Fact]
    public void A_mesh_is_stretched_and_its_materials_changed_one_by_one()
    {
        GtaCollisionEditing editing = Editing(Wall());
        SceneShape wall = editing.Read().Shapes[0];
        Assert.Equal([("Tarmac", 2), (CollisionMesh.Name((BoundMaterialType)1), 1)], wall.Surfaces.Select(surface => (surface.Name, surface.Faces)));
        Assert.Equal([0, 0, 1], wall.Worn);
        int to = editing.Materials.ToList().IndexOf(CollisionMesh.Name((BoundMaterialType)7));
        Assert.True(editing.Change(0, new ShapeEdit.Material(1, to)));
        Assert.Equal([("Tarmac", 2), (editing.Materials[to], 1)], editing.Read().Shapes[0].Surfaces.Select(surface => (surface.Name, surface.Faces)));
        Assert.True(editing.Change(0, new ShapeEdit.Size(2, wall.Size.Z * 2)));
        SceneShape taller = editing.Read().Shapes[0];
        Assert.Equal(wall.Size.Z * 2, taller.Size.Z, 2);
        Assert.Equal((wall.Size.X, wall.Size.Y), (taller.Size.X, taller.Size.Y));
        // One the game has nowhere to place stays where it is.
        GtaCollisionEditing alone = Editing(new Drawable { Bound = new BoundBox(new Aabb3(-Vector3.One, Vector3.One)) });
        Assert.True(Assert.Single(alone.Read().Shapes).Alone);
        Assert.False(alone.Change(0, new ShapeEdit.Position(0, 3)));
        Assert.True(alone.Change(0, new ShapeEdit.Size(0, 3)));
        Assert.Equal(new Vector3(3, 2, 2), alone.Read().Shapes[0].Size);
    }

    [Fact]
    public void Only_the_faces_of_the_material_pointed_at_are_filled()
    {
        SceneCollision wall = Editing(Wall()).Read();
        var shapes = new CollisionShapes([wall], default);
        var none = new HashSet<ScenePick>();
        Assert.Equal(9, shapes.Build(none, new ScenePick(0, 0)).Faces.Length);
        Assert.Equal(6, shapes.Build(none, new ScenePick(0, 0), "Tarmac").Faces.Length);
        Assert.Equal(3, shapes.Build(none, new ScenePick(0, 0), wall.Shapes[0].Surfaces[1].Name).Faces.Length);
        Assert.Empty(shapes.Build(none, new ScenePick(0, 0), "Water").Faces);
    }

    [Fact]
    public void A_drag_is_one_step_and_a_model_read_again_keeps_the_changes()
    {
        var steps = new List<(Func<bool> Undo, Func<bool> Redo)>();
        var edits = new CollisionEdits((undo, redo) => steps.Add((undo, redo)));
        edits.Use([Editing(CollisionShapesTests.Car()).Read()]);
        var door = new ScenePick(0, 2);
        float At() => edits.Collisions[0].Shapes[2].Position.X;
        Assert.True(edits.Change(door, new ShapeEdit.Position(0, 4), DragStep.First));
        Assert.True(edits.Change(door, new ShapeEdit.Position(0, 5), DragStep.Next));
        Assert.True(edits.Change(door, new ShapeEdit.Position(0, 6), DragStep.Next));
        Assert.Single(steps);
        edits.Close();
        Assert.True(edits.Change(door, new ShapeEdit.Position(0, 7), DragStep.Next));
        Assert.Equal((2, 7f, true), (steps.Count, At(), edits.Dirty));
        edits.MarkSaved(edits.Mark);
        Assert.False(edits.Dirty);
        Assert.True(steps[1].Undo());
        Assert.Equal((6f, true), (At(), edits.Dirty));
        // Read again, the file's own takes what was changed; and what's undone after is undone there.
        edits.Use([Editing(CollisionShapesTests.Car()).Read()]);
        Assert.Equal(6f, At());
        Assert.True(steps[0].Undo());
        Assert.Equal(3f, At());
        Assert.True(steps[0].Redo());
        Assert.True(steps[1].Redo());
        Assert.Equal((7f, false), (At(), edits.Dirty));
        // A group, or a collision that can only be looked at, isn't changed.
        Assert.False(edits.Change(new ScenePick(0, 1), new ShapeEdit.Mass(3)));
        edits.Use([CollisionShapesTests.CarShapes()]);
        Assert.False(edits.Change(door, new ShapeEdit.Mass(3)));
        Assert.Equal(2, steps.Count);
    }

    [Fact]
    public void A_mesh_dragged_is_only_shown_stretched_until_the_drag_ends()
    {
        Drawable wall = Wall();
        Bound Mesh() => ((BoundComposite)wall.Bound!).Children[0].Bound!;
        Bound own = Mesh();
        var edits = new CollisionEdits((_, _) => { });
        edits.Use([Editing(wall).Read()]);
        var pick = new ScenePick(0, 0);
        Assert.True(edits.Change(pick, new ShapeEdit.Size(1, 3), DragStep.First));
        Assert.True(edits.Change(pick, new ShapeEdit.Size(1, 4), DragStep.Next));
        SceneShape shown = edits.Collisions[0].Shapes[0];
        Assert.Equal(4, shown.Size.Y, 3);
        Assert.Same(own, Mesh());
        Assert.True(edits.Dirty);
        edits.Close();
        Assert.NotSame(own, Mesh());
        SceneShape made = edits.Collisions[0].Shapes[0];
        Assert.Equal(shown.Size.Y, made.Size.Y, 3);
        Assert.All(shown.Faces.Zip(made.Faces), pair =>
        {
            Assert.True(Vector3.Distance(pair.First.Position, pair.Second.Position) < 1e-3f);
            Assert.True(Vector3.Dot(pair.First.Normal, pair.Second.Normal) > .999f);
        });
    }

    [Fact]
    public void Only_the_shape_changed_is_drawn_again_and_one_moved_is_as_if_it_were()
    {
        var origin = new Vector3(1, 2, 3);
        PhysicsLod car = CollisionShapesTests.Car();
        var editing = new GtaCollisionEditing("car", car, null, GameTarget.Legacy, origin);
        SceneCollision before = editing.Read();
        editing.Change(1, new ShapeEdit.Rotation(EulerAngles.Rotation(new Vector3(20, 30, 40))));
        editing.Change(1, new ShapeEdit.Position(1, -7));
        SceneCollision after = editing.Read();
        Assert.Same(before.Shapes[0].Faces, after.Shapes[0].Faces);
        Assert.Same(before.Shapes[3].Edges, after.Shapes[3].Edges);
        SceneShape moved = after.Shapes[2], anew = new GtaCollisionEditing("car", car, null, GameTarget.Legacy, origin).Read().Shapes[2];
        Assert.Equal((anew.Position, anew.Rotation, anew.Size), (moved.Position, moved.Rotation, moved.Size));
        Assert.All(anew.Faces.Zip(moved.Faces), pair => Assert.True(Vector3.Distance(pair.First.Position, pair.Second.Position) < 1e-4f && Vector3.Dot(pair.First.Normal, pair.Second.Normal) > .9999f));
        Assert.All(moved.Edges, line => Assert.Contains(anew.Edges, other => Vector3.Distance(line.A, other.A) + Vector3.Distance(line.B, other.B) < .01f || Vector3.Distance(line.A, other.B) + Vector3.Distance(line.B, other.A) < .01f));
    }

    private static void Type(ScrubField field, string value)
    {
        field.StartTyping();
        field.Editor!.Text = value;
        field.FinishTyping(keep: true);
    }

    [AvaloniaFact]
    public void The_viewer_changes_a_shape_undoes_it_and_saves_it()
    {
        byte[]? written = null;
        var viewer = new ModelViewer(new ModelFile("tri.ydr", TestDrawables.Triangle(bound: true)) { SaveTarget = new SaveTarget(bytes => written = bytes) });
        TestWait.Until(() => viewer.Reading.IsCompleted, "the model read");
        viewer.SetPartsShown(true);
        try
        {
            viewer.Details.Show(DetailsTab.Collision);
            CollisionPanel panel = viewer.Details.Collision;
            panel.Pick(new ScenePick(0, 0));
            Type(panel.Properties.Numbers.Size[2], "3");
            Assert.Equal(3, panel.PickedShape!.Size.Z);
            Assert.True(viewer.Dirty);
            Assert.Contains(viewer.Viewport.Overlays, line => Math.Abs(line.A.Z - line.B.Z) > 2.9f);
            Assert.True(viewer.Undo());
            Assert.Equal((1f, false), (panel.PickedShape!.Size.Z, viewer.Dirty));
            Assert.Equal("1", panel.Properties.Numbers.Size[2].Text);
            Assert.True(viewer.Redo());
            // However far the pointer goes in a frame, it's drawn once.
            int drawn = 0;
            viewer.CollisionEdits.Changed += () => drawn++;
            ScrubField wide = panel.Properties.Numbers.Size[0];
            wide.BeginDrag();
            foreach (int far in new[] { 20, 40, 100 })
                wide.Drag(far, fine: false, continuing: true);
            Assert.Equal((1f, 0), (panel.PickedShape!.Size.X, drawn));
            viewer.FlushEdits();
            Assert.Equal((2f, 1), (panel.PickedShape!.Size.X, drawn));
            // Undone before the next frame, what's still to draw isn't lost, nor drawn after.
            wide.Drag(200, fine: false, continuing: true);
            Assert.True(viewer.Undo());
            viewer.FlushEdits();
            Assert.Equal(new Vector3(1, 1, 3), panel.PickedShape!.Size);
            Assert.True(viewer.Command('S'));
            TestWait.Until(() => viewer.Saving.IsCompleted, "the file saved");
            Assert.True(viewer.Saving.Result);
            Assert.False(viewer.Dirty);
            Assert.Equal(3, FiveFury.Ydr.Ydr.Read(written!).Drawable.Bound!.Box.Size.Z, 3);
        }
        finally
        {
            viewer.Details.Show(DetailsTab.Parts);
            viewer.Discard();
        }
    }
}
