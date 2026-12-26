using System.Numerics;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;

namespace HikariHopper.Tests;

/// <summary>The World side's move gizmo, the cull set's moved placements, and the session's undo and redo.</summary>
public sealed class WorldMoveGizmoTests
{
    private const float Width = 1600, Height = 900;

    // A camera ten metres south of the origin, a little up, looking north at it.
    private static OrbitCamera Camera()
    {
        var camera = new OrbitCamera();
        Vector3 eye = new(0, -10, 2);
        Vector3 look = Vector3.Normalize(-eye);
        camera.Place(eye, MathF.Atan2(-look.Y, -look.X), MathF.Asin(-look.Z));
        return camera;
    }

    private static Vector2 Screen(OrbitCamera camera, Vector3 point)
    {
        Vector4 clip = Vector4.Transform(new Vector4(point - camera.Eye, 1), camera.ViewProjection(Width / Height, camera.Eye));
        return new Vector2((clip.X / clip.W * .5f + .5f) * Width, (1 - (clip.Y / clip.W * .5f + .5f)) * Height);
    }

    [Fact]
    public void The_gizmo_keeps_its_size_on_screen_and_its_axes_follow_the_placement_when_local()
    {
        OrbitCamera camera = Camera();
        Assert.True(Vector3.Distance(camera.Forward, Vector3.Normalize(new Vector3(0, 10, -2))) < 1e-3f);
        MoveGizmo near = MoveGizmo.For(Matrix4x4.Identity, local: false, camera, Height);
        MoveGizmo far = MoveGizmo.For(Matrix4x4.CreateTranslation(0, 90, 0), local: false, camera, Height);
        // About ScreenLength pixels long, near or far.
        float onScreen = Vector2.Distance(Screen(camera, near.Origin), Screen(camera, near.Origin + near.X * near.Length));
        Assert.InRange(onScreen, GizmoShapes.ScreenLength * .9f, GizmoShapes.ScreenLength * 1.1f);
        Assert.True(far.Length > near.Length * 5);

        Matrix4x4 turned = Matrix4x4.CreateRotationZ(MathF.PI / 2) * Matrix4x4.CreateTranslation(3, 4, 5);
        MoveGizmo world = MoveGizmo.For(turned, local: false, camera, Height), local = MoveGizmo.For(turned, local: true, camera, Height);
        Assert.Equal(new Vector3(3, 4, 5), world.Origin);
        Assert.Equal(Vector3.UnitX, world.X);
        Assert.True(Vector3.Distance(local.X, Vector3.UnitY) < 1e-5f);
        Assert.True(Vector3.Distance(local.Y, -Vector3.UnitX) < 1e-5f);
    }

    [Fact]
    public void The_pointer_takes_the_handle_it_is_on_and_a_drag_moves_along_it_in_steps_with_snap()
    {
        OrbitCamera camera = Camera();
        MoveGizmo gizmo = MoveGizmo.For(Matrix4x4.Identity, local: false, camera, Height);
        Vector2 onX = Screen(camera, gizmo.X * gizmo.Length * .7f), onZ = Screen(camera, gizmo.Z * gizmo.Length * .7f);
        Vector2 inXZ = Screen(camera, (gizmo.X + gizmo.Z) * gizmo.Length * .32f);
        Assert.Equal(GizmoHandle.X, gizmo.HandleAt(camera, Width, Height, onX));
        Assert.Equal(GizmoHandle.Z, gizmo.HandleAt(camera, Width, Height, onZ + new Vector2(4, 0)));
        Assert.Equal(GizmoHandle.XZ, gizmo.HandleAt(camera, Width, Height, inXZ));
        Assert.Equal(GizmoHandle.None, gizmo.HandleAt(camera, Width, Height, onX + new Vector2(0, 40)));
        // The ring at the centre moves in the view's plane: a drag there follows the pointer across the view.
        Vector2 centre = Screen(camera, Vector3.Zero);
        Assert.Equal(GizmoHandle.View, gizmo.HandleAt(camera, Width, Height, centre + new Vector2(3, -2)));
        Vector3 from = gizmo.PointOn(GizmoHandle.View, camera, Width, Height, centre)!.Value;
        Vector3 across = gizmo.PointOn(GizmoHandle.View, camera, Width, Height, centre + new Vector2(80, 0))!.Value;
        Assert.True(Vector3.Distance(from, Vector3.Zero) < .02f);
        Assert.True(MathF.Abs(Vector3.Dot(across - from, camera.Forward)) < 1e-3f);
        Assert.True(gizmo.Offset(GizmoHandle.View, from, across, null).X > 0);

        // The pointer's ray meets the X axis where it points: a drag from there along it moves along X only.
        Vector3 pressed = gizmo.PointOn(GizmoHandle.X, camera, Width, Height, onX)!.Value;
        Assert.True(Vector3.Distance(pressed, gizmo.X * gizmo.Length * .7f) < .02f);
        Vector3 now = gizmo.PointOn(GizmoHandle.X, camera, Width, Height, Screen(camera, new Vector3(2.3f, 0, 0)) + new Vector2(0, 15))!.Value;
        Vector3 offset = gizmo.Offset(GizmoHandle.X, pressed, now, null);
        Assert.Equal(0, offset.Y, 4);
        Assert.Equal(0, offset.Z, 4);
        Assert.Equal(2.3f - pressed.X, offset.X, 1);
        // With snap, in whole half metres.
        Vector3 snapped = gizmo.Offset(GizmoHandle.X, pressed, now, 0.5f);
        Assert.Equal(MathF.Round((2.3f - pressed.X) / .5f) * .5f, snapped.X, 4);
        GizmoPress press = gizmo.Press(GizmoHandle.X, camera, Width, Height, onX)!.Value;
        Vector2 target = Screen(camera, pressed + new Vector3(.32f, 0, 0));
        Matrix4x4 quarter = gizmo.Drag(press, Matrix4x4.Identity, camera, Width, Height, target, snap: .25f)!.Value;
        Assert.Equal(.25f, quarter.Translation.X, 4);
        // In a plane, both its axes, and nothing across it.
        Vector3 planar = gizmo.Offset(GizmoHandle.XZ, Vector3.Zero, new Vector3(1.26f, 7, -0.74f), 0.5f);
        Assert.Equal(new Vector3(1.5f, 0, -0.5f), planar);
    }

    [Fact]
    public void The_rotate_gizmo_turns_about_the_ring_taken_by_the_angle_gone_round_it_in_15_degree_steps_with_snap()
    {
        OrbitCamera camera = Camera();
        RotateGizmo gizmo = RotateGizmo.For(Matrix4x4.Identity, local: false, camera, Height);
        // Looking north: the Y ring faces the camera and the Z ring is seen from a little above; the X ring, edge-on, is hidden.
        Vector2 onY = Screen(camera, Vector3.UnitX * gizmo.Length * .8f);
        Assert.Equal(GizmoHandle.Y, gizmo.HandleAt(camera, Width, Height, onY));
        Assert.Equal(GizmoHandle.View, gizmo.HandleAt(camera, Width, Height, Screen(camera, camera.Up * gizmo.Length * .98f)));
        Assert.Equal(GizmoHandle.None, gizmo.HandleAt(camera, Width, Height, Screen(camera, Vector3.Zero)));

        // Going 32° round the centre on screen turns it 30° with snap, about Y; the other way about the view's axis.
        Vector2 centre = Screen(camera, Vector3.Zero);
        Vector2 Round(float degrees)
        {
            float a = degrees * MathF.PI / 180;
            Vector2 from = onY - centre;
            return centre + new Vector2(from.X * MathF.Cos(a) + from.Y * MathF.Sin(a), -from.X * MathF.Sin(a) + from.Y * MathF.Cos(a));
        }
        GizmoPress press = gizmo.Press(GizmoHandle.Y, camera, Width, Height, onY)!.Value;
        Matrix4x4 turned = gizmo.Drag(press, Matrix4x4.Identity, camera, Width, Height, Round(32), snap: 15)!.Value;
        Vector3 x = Vector3.TransformNormal(Vector3.UnitX, turned);
        Assert.Equal(0, x.Y, 4);
        Assert.Equal(30, MathF.Acos(Math.Clamp(x.X, -1, 1)) * 180 / MathF.PI, 2);
        // Counter-clockwise on screen, with Y pointing away from the camera: X turns up (towards +Z).
        Assert.True(x.Z > 0);
        Matrix4x4 custom = gizmo.Drag(press, Matrix4x4.Identity, camera, Width, Height, Round(32), snap: 45)!.Value;
        Assert.Equal(45, float.RadiansToDegrees(MathF.Acos(custom.M11)), 2);
        Matrix4x4 free = gizmo.Drag(press, Matrix4x4.Identity, camera, Width, Height, Round(32), snap: null)!.Value;
        Assert.Equal(32, MathF.Acos(Math.Clamp(Vector3.TransformNormal(Vector3.UnitX, free).X, -1, 1)) * 180 / MathF.PI, 1);
        // It turns about its origin: a placement elsewhere stays where it is.
        RotateGizmo away = RotateGizmo.For(Matrix4x4.CreateTranslation(5, 0, 0), local: false, camera, Height);
        Matrix4x4 there = away.Drag(new GizmoPress(GizmoHandle.Z, Vector3.UnitZ, 0), Matrix4x4.CreateTranslation(5, 0, 0), camera, Width, Height,
            Screen(camera, new Vector3(5, 0, 0)) + new Vector2(0, -50), snap: null)!.Value;
        Assert.True(Vector3.Distance(there.Translation, new Vector3(5, 0, 0)) < 1e-4f);
    }

    [Fact]
    public void The_scale_gizmo_scales_X_and_Y_together_Z_alone_and_evenly_from_its_ring()
    {
        OrbitCamera camera = Camera();
        Matrix4x4 placed = Matrix4x4.CreateScale(1.5f, 1.5f, 2) * Matrix4x4.CreateTranslation(0, 0, 0);
        ScaleGizmo gizmo = ScaleGizmo.For(placed, camera, Height);
        Vector2 centre = Screen(camera, Vector3.Zero);
        Vector2 onX = Screen(camera, Vector3.UnitX * gizmo.Length * .6f), onZ = Screen(camera, Vector3.UnitZ * gizmo.Length * .6f);
        Assert.Equal(GizmoHandle.X, gizmo.HandleAt(camera, Width, Height, onX));
        Assert.Equal(GizmoHandle.Z, gizmo.HandleAt(camera, Width, Height, onZ));
        Assert.Equal(GizmoHandle.View, gizmo.HandleAt(camera, Width, Height, centre));

        static Vector3 Scale(Matrix4x4 m) { Matrix4x4.Decompose(m, out Vector3 s, out _, out _); return s; }
        // Twice as far out along X: X and Y twice, Z as it was.
        GizmoPress x = gizmo.Press(GizmoHandle.X, camera, Width, Height, onX)!.Value;
        Vector3 wider = Scale(gizmo.Drag(x, placed, camera, Width, Height, centre + (onX - centre) * 2, snap: null)!.Value);
        Assert.Equal(new Vector3(3, 3, 2), new Vector3(MathF.Round(wider.X, 3), MathF.Round(wider.Y, 3), MathF.Round(wider.Z, 3)));
        // Z alone, in tenths with snap.
        GizmoPress z = gizmo.Press(GizmoHandle.Z, camera, Width, Height, onZ)!.Value;
        Vector3 taller = Scale(gizmo.Drag(z, placed, camera, Width, Height, centre + (onZ - centre) * 1.33f, snap: .1f)!.Value);
        Assert.Equal(1.5f, taller.X, 4);
        Assert.Equal(2.7f, taller.Z, 4);
        Vector3 coarse = Scale(gizmo.Drag(z, placed, camera, Width, Height, centre + (onZ - centre) * 1.33f, snap: .4f)!.Value);
        Assert.Equal(1.5f, coarse.X, 4);
        Assert.Equal(2.8f, coarse.Z, 4);
        // The ring: all of it, evenly.
        GizmoPress ring = gizmo.Press(GizmoHandle.View, camera, Width, Height, centre + new Vector2(10, 0))!.Value;
        Vector3 half = Scale(gizmo.Drag(ring, placed, camera, Width, Height, centre + new Vector2(5, 0), snap: null)!.Value);
        Assert.Equal(new Vector3(.75f, .75f, 1), new Vector3(MathF.Round(half.X, 3), MathF.Round(half.Y, 3), MathF.Round(half.Z, 3)));
    }

    [Fact]
    public void A_moved_placement_is_prepared_where_it_now_stands_and_its_node_is_culled_around_it()
    {
        WorldLodNode node = new(new(1, 0), null, new(1, 2), Matrix4x4.CreateTranslation(10, 0, 0), new(10, 0, 1), 2, 100, 0, 0);
        WorldLodNode batch = new(new(2, 0), null, new(2, 2), Matrix4x4.Identity, Vector3.Zero, 5, 100, 0, 0)
        {
            Instances = [Instance(-1), Instance(1)],
        };
        var moves = new Dictionary<(WorldEntityId, int), Matrix4x4> { [(node.Id, -1)] = Matrix4x4.CreateTranslation(10, 30, 0) };
        var set = new WorldCullSet { Moves = (node, instance, _) => moves.TryGetValue((node.Id, instance), out Matrix4x4 moved) ? moved : null };
        set.Update([node, batch]);
        // Prepared where it was moved to: its matrix, its sphere carried along, its node's sphere grown around it.
        Assert.Equal(new Vector3(10, 30, 0), set.Blocks[0].World[0].Translation);
        Assert.Equal((10f, 30f, 1f), (set.X[0], set.Y[0], set.Z[0]));
        Assert.True(Vector3.Distance(set.Center[0], new Vector3(10, 30, 1)) + 2 <= set.Radius[0] + 1e-4f);
        Assert.Equal(batch.Center, set.Center[1]);

        // One of a batch's instances moved while covered: only its entry changes, in place.
        moves[(batch.Id, 1)] = Matrix4x4.CreateTranslation(1, 0, 4);
        WorldCullSet.PreparedNode? block = set.Move(batch);
        Assert.NotNull(block);
        Assert.Same(block, set.Blocks[1]);
        Assert.Equal((-1f, 0f), (set.X[1], set.Z[1]));
        Assert.Equal((1f, 4f), (set.X[2], set.Z[2]));
        // Back where it was: as before.
        moves.Clear();
        set.Move(node);
        Assert.Equal(new Vector3(10, 0, 0), set.Blocks[0].World[0].Translation);
        Assert.Equal(node.Center, set.Center[0]);
        Assert.Null(set.Move(new WorldLodNode(new(9, 0), null, new(9, 2), Matrix4x4.Identity, Vector3.Zero, 1, 1, 0, 0)));
    }

    [Fact]
    public void Several_placements_move_turn_and_scale_round_their_middle()
    {
        static Matrix4x4 At(float x, float y, float degrees = 0, float scale = 1) =>
            Matrix4x4.CreateScale(scale) * Matrix4x4.CreateRotationZ(degrees * MathF.PI / 180) * Matrix4x4.CreateTranslation(x, y, 0);
        static void Same(Matrix4x4 expected, Matrix4x4 actual)
        {
            foreach (Vector3 corner in new[] { Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ })
                Assert.True(Vector3.Distance(Vector3.Transform(corner, expected), Vector3.Transform(corner, actual)) < .001f, $"{expected} isn't {actual}");
        }
        Matrix4x4 one = At(0, 0, scale: 3), other = At(4, 0, 90);
        Assert.Equal(one, TransformGizmos.Middle([one]));
        // In the middle, at no scale of its own, turned as the last.
        Matrix4x4 middle = TransformGizmos.Middle([one, other]);
        Same(At(2, 0, 90), middle);

        Matrix4x4 moved = middle * Matrix4x4.CreateTranslation(1, 2, 0);
        Same(At(1, 2, scale: 3), TransformGizmos.With(one, middle, moved, scales: false));
        Same(At(5, 2, 90), TransformGizmos.With(other, middle, moved, scales: false));
        // A quarter turn round the middle takes one below it, the other above.
        Matrix4x4 turned = middle * Matrix4x4.CreateTranslation(-2, 0, 0) * Matrix4x4.CreateRotationZ(MathF.PI / 2) * Matrix4x4.CreateTranslation(2, 0, 0);
        Same(At(2, -2, 90, 3), TransformGizmos.With(one, middle, turned, scales: false));
        Same(At(2, 2, 180), TransformGizmos.With(other, middle, turned, scales: false));
        // Twice the size, each is, and twice as far apart.
        Matrix4x4 larger = Matrix4x4.CreateScale(2) * middle;
        Same(At(-2, 0, scale: 6), TransformGizmos.With(one, middle, larger, scales: true));
        Same(At(6, 0, 90, 2), TransformGizmos.With(other, middle, larger, scales: true));
    }

    [Fact]
    public void Undo_takes_a_move_back_and_redo_makes_it_again_until_a_new_move()
    {
        WorldLodNode node = new(new(1, 0), null, new(1, 2), Matrix4x4.Identity, Vector3.Zero, 1, 100, 0, 0);
        var history = new WorldEditHistory();
        Assert.False(history.CanUndo);
        Assert.Null(history.Undo());
        var first = new WorldEdit(node, -1, null, Matrix4x4.CreateTranslation(1, 0, 0));
        var second = new WorldEdit(node, -1, first.After, Matrix4x4.CreateTranslation(2, 0, 0));
        history.Add(first);
        history.Add(second);
        Assert.Same(second, Assert.Single(history.Undo()!));
        Assert.True(history.CanRedo);
        Assert.Same(second, Assert.Single(history.Redo()!));
        Assert.Same(second, Assert.Single(history.Undo()!));
        // A new move forgets what was undone.
        history.Add(new WorldEdit(node, -1, first.After, Matrix4x4.CreateTranslation(0, 3, 0)));
        Assert.False(history.CanRedo);
        Assert.Null(history.Redo());
        history.Clear();
        Assert.False(history.CanUndo);
    }

    private static WorldInstance Instance(float x) => new(new(new(1, 0, 0, x), new(0, 1, 0, 0), new(0, 0, 1, 0)), new(x, 0, 0), 1);
}
