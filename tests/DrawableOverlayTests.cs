using System.Numerics;
using CommonFury.Numerics;
using FiveFury.Bounds;
using FiveFury.Drawables;
using HikariHopper.Rendering;

namespace HikariHopper.Tests;

public sealed class DrawableOverlayTests
{
    // A root bone and an arm two metres above it, a box of collision two metres across, a spot light on the arm and a
    // point light at the root.
    private static Drawable Rig()
    {
        var skeleton = new Skeleton();
        skeleton.Bones.Add(new Bone { Name = "root", Tag = 0, Index = 0 });
        skeleton.Bones.Add(new Bone { Name = "arm", Tag = 10, Index = 1, ParentIndex = 0, Translation = new Vector3(0, 0, 2) });
        var drawable = new Drawable { Skeleton = skeleton, Bound = new BoundBox(new Aabb3(new Vector3(-1), new Vector3(1))) };
        var spot = new DrawableLight();
        spot.Attributes.LightType = 2;
        spot.Attributes.Falloff = 4;
        spot.Attributes.ConeOuterAngle = 30;
        spot.Attributes.BoneTag = 10;
        spot.Attributes.Position = new Vector3(0, 1, 0);
        spot.Attributes.Color = new FiveFury.Colors.Rgb24(255, 200, 100);
        var point = new DrawableLight();
        point.Attributes.LightType = 1;
        point.Attributes.Falloff = 2;
        drawable.Lights.Add(spot);
        drawable.Lights.Add(point);
        return drawable;
    }

    private static readonly Vector3 Origin = new(0, 0, 1);

    private static DrawableOverlays Build(FiveFury.Yft.PhysicsLod? physics = null) =>
        GtaOverlays.Build([new SceneModel("rig", Rig(), Matrix4x4.CreateTranslation(5, 0, 0))], physics, Origin, 2);

    [Fact]
    public void A_skeleton_has_its_bones_as_the_file_has_them_and_where_the_drawable_is_placed()
    {
        SceneSkeleton skeleton = Assert.Single(Build().Skeletons);
        Assert.Equal(["root", "arm"], skeleton.Bones.Select(bone => bone.Name));
        Assert.Equal((10, 1, 0), (skeleton.Bones[1].Tag, skeleton.Bones[1].Index, skeleton.Bones[1].Parent));
        Assert.Equal(new Vector3(0, 0, 2), skeleton.Bones[1].Position);
        Assert.Equal(new Vector3(5, 0, 2), skeleton.Bones[1].At);
        Assert.Equal([0], skeleton.Roots);
        Assert.Equal([1], skeleton.Under(0));
    }

    [Fact]
    public void A_bones_flags_say_what_it_can_do_and_its_joint_how_far()
    {
        Drawable rig = Rig();
        rig.Skeleton!.Bones[1].Flags = BoneFlags.RotateZ | BoneFlags.RotateX | BoneFlags.LimitRotation | BoneFlags.TranslateY | BoneFlags.LimitTranslation;
        var limit = new JointRotationLimit { BoneId = 10, UseEulerAngles = 1 };
        (limit.ControlPoints[0], limit.ControlPoints[1]) = (Angles(-10, 0, -72), Angles(20, 0, 0));
        rig.Joints = new DrawableJoints();
        rig.Joints.RotationLimits.Add(limit);
        SceneBone arm = Assert.Single(GtaOverlays.Build([new SceneModel("rig", rig, Matrix4x4.Identity)], null, Origin, 2).Skeletons).Bones[1];
        Assert.Equal((BoneAxes.X | BoneAxes.Z, true), (arm.Rotates.Axes, arm.Rotates.Limited));
        Assert.True(Vector3.Distance(new Vector3(-10, 0, -72), arm.Rotates.Least!.Value) < .001f);
        Assert.True(Vector3.Distance(new Vector3(20, 0, 0), arm.Rotates.Most!.Value) < .001f);
        // Limited, but the file doesn't say by how much.
        Assert.Equal(new BoneFreedom(BoneAxes.Y, true), arm.Slides);
        Assert.Equal(default, arm.Scales);

        static JointControlPoint Angles(float x, float y, float z) => new() { MaxSwing = x * MathF.PI / 180, MinTwist = y * MathF.PI / 180, MaxTwist = z * MathF.PI / 180 };
    }

    [Fact]
    public void Pieces_with_the_same_bones_have_one_skeleton()
    {
        // As a character's head and torso, each with a skeleton of its own.
        // The other head calls its bones another way, with the same tags: the first head's names are kept.
        Drawable other = Rig();
        other.Skeleton!.Bones[1].Name = "arm_001";
        DrawableOverlays overlays = GtaOverlays.Build([new SceneModel("head_001", other, Matrix4x4.Identity), new SceneModel("head_000", Rig(), Matrix4x4.Identity)], null, Vector3.Zero, 2);
        Assert.Equal(("head_000", "arm"), (Assert.Single(overlays.Skeletons).Name, overlays.Skeletons[0].Bones[1].Name));
        // Another's bones aren't.
        Drawable tail = Rig();
        tail.Skeleton!.Bones[1].Tag = 11;
        Assert.Equal(2, GtaOverlays.Build([new SceneModel("a", Rig(), Matrix4x4.Identity), new SceneModel("b", tail, Matrix4x4.Identity)], null, Vector3.Zero, 2).Skeletons.Count);
    }

    [Fact]
    public void A_collision_is_its_shapes_where_the_drawable_is_placed()
    {
        SceneShape shape = Assert.Single(Assert.Single(Build().Collisions).Shapes);
        Assert.Equal(("Box", ShapeKind.Box, new Vector3(2)), (shape.Name, shape.Kind, shape.Size));
        // Twelve triangles, and as many edges: those across its faces aren't drawn.
        Assert.Equal(12, shape.Edges.Length);
        ViewportVertex[] solid = shape.Faces;
        Assert.Equal(12 * 3, solid.Length);
        Assert.All(solid, corner =>
        {
            Assert.InRange(corner.Position.X + Origin.X, 4 - 1e-4f, 6 + 1e-4f);
            Assert.InRange(corner.Position.Z + Origin.Z, -1 - 1e-4f, 1 + 1e-4f);
        });
    }

    [Fact]
    public void A_fragments_physics_are_drawn_in_place_of_its_drawables_bounds()
    {
        ViewportVertex[] solid = Assert.Single(Assert.Single(Build(new FiveFury.Yft.PhysicsLod { CompositeBound = new BoundBox(new Aabb3(new Vector3(-.5f), new Vector3(.5f))) }).Collisions).Shapes).Faces;
        Assert.Equal(12 * 3, solid.Length);
        // The fragment's composite is where the fragment is, not moved with a drawable.
        Assert.All(solid, corner => Assert.InRange(corner.Position.X + Origin.X, -.5f - 1e-4f, .5f + 1e-4f));
    }

    [Fact]
    public void Lights_draw_where_they_shine_from_in_their_colour_with_their_reach()
    {
        ViewportSegment[] lights = Build().Lights;
        // The spot: a cross, the cone's rim and four lines to it. The point light: a cross and three circles.
        Assert.Equal(3 + 32 + 4 + 3 + 3 * 32, lights.Length);
        Assert.Equal(ViewportMesh.Pack(255, 200, 100), lights[0].Colour);
        // On the arm's bone: placed, up two metres, and its own metre along Y.
        Assert.Equal(new Vector3(5, 1, 2) - Origin, (lights[0].A + lights[0].B) / 2);
        // The point light's circles are its reach from where it is, the drawable's origin.
        ViewportSegment rim = lights[^1];
        Assert.Equal(2, Vector3.Distance(rim.B + Origin, new Vector3(5, 0, 0)), 0.001);
    }

    [Fact]
    public void A_piece_placed_at_a_bone_with_its_owners_skeleton_does_not_draw_it_again()
    {
        Drawable owner = Rig();
        // A wheel: placed at a bone, in a group, carrying the vehicle's skeleton as wheels do.
        var wheel = new Drawable { Skeleton = owner.Skeleton };
        DrawableOverlays overlays = GtaOverlays.Build(
            [new SceneModel("car", owner, Matrix4x4.Identity), new SceneModel("wheel_lf", wheel, Matrix4x4.CreateTranslation(1, 1, 0), "Wheels")],
            null, Vector3.Zero, 2);
        Assert.Equal("car", Assert.Single(overlays.Skeletons).Name);
    }

    [Fact]
    public void A_fragments_own_lights_move_with_its_main_drawables_bones()
    {
        var light = new DrawableLight();
        light.Attributes.BoneTag = 10;
        light.Attributes.Position = new Vector3(0, 1, 0);
        DrawableOverlays overlays = GtaOverlays.Build([new SceneModel("car", Rig(), Matrix4x4.Identity)], null, Vector3.Zero, 2, [light]);
        // The rig's two lights, then the fragment's: a cross on the arm, with no reach.
        ViewportSegment[] lights = overlays.Lights;
        Assert.Equal(3 + 32 + 4 + 3 + 3 * 32 + 3, lights.Length);
        Assert.Equal(new Vector3(0, 1, 2), (lights[^1].A + lights[^1].B) / 2);
    }

    [Fact]
    public void A_drawable_without_them_has_no_overlays()
    {
        DrawableOverlays overlays = GtaOverlays.Build([new SceneModel("plain", new Drawable(), Matrix4x4.Identity)], null, Vector3.Zero, 1);
        Assert.Empty(overlays.Skeletons);
        Assert.Empty(overlays.Collisions);
        Assert.Empty(overlays.Lights);
    }
}
