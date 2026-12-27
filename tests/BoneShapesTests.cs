using System.Numerics;
using CommonFury.Numerics;
using HikariHopper.Rendering;

namespace HikariHopper.Tests;

public sealed class BoneShapesTests
{
    private static SceneSkeleton Skeleton(params (int Parent, Vector3 At)[] bones) =>
        new("rig", [.. bones.Select((bone, i) => new SceneBone(i, bone.Parent, $"bone{i}", i, Vector3.Zero, Quaternion.Identity, Vector3.One, bone.At))]);

    // A spine up from the hips, two arms' ends at its top.
    private static readonly SceneSkeleton Rig = Skeleton((-1, Vector3.Zero), (0, new(0, 0, 1)), (1, new(0, 0, 2)), (2, new(1, 0, 2)), (2, new(-.5f, 0, 2)));

    private static readonly Aabb3 Box = new(new Vector3(-1, -1, 0), new Vector3(1, 1, 2));

    [Fact]
    public void A_bone_goes_to_those_that_go_on_or_the_furthest_where_it_ends()
    {
        var shapes = new BoneShapes([Rig], Box, Vector3.Zero);
        Assert.Equal([1], shapes.Reaches(Rig, 0));
        Assert.Equal([2], shapes.Reaches(Rig, 1));
        Assert.Equal([3], shapes.Reaches(Rig, 2));
        // Picked, to all of them.
        Assert.Equal([3, 4], shapes.Reaches(Rig, 2, picked: true));
        Assert.Empty(shapes.Reaches(Rig, 3));
        (ViewportVertex[] triangles, ViewportSegment[] links) = shapes.Build();
        // Eight faces each: three bones and the two that end.
        Assert.Equal(5 * 8 * 3, triangles.Length);
        Assert.Equal((new Vector3(0, 0, 2), new Vector3(-.5f, 0, 2)), (Assert.Single(links).A, links[0].B));
    }

    [Fact]
    public void Every_face_looks_out()
    {
        (ViewportVertex[] triangles, _) = new BoneShapes([Skeleton((-1, Vector3.Zero), (0, new(0, 0, 1)))], Box, Vector3.Zero).Build();
        foreach (ViewportVertex[] face in triangles[..24].Chunk(3))
        {
            Vector3 normal = Vector3.Normalize(Vector3.Cross(face[1].Position - face[0].Position, face[2].Position - face[0].Position));
            Assert.True(Vector3.Dot(normal, face[0].Normal) > .99f);
            Vector3 middle = (face[0].Position + face[1].Position + face[2].Position) / 3;
            Assert.True(Vector3.Dot(normal, middle - new Vector3(0, 0, middle.Z)) > 0);
        }
    }

    [Theory]
    [InlineData(.1f)]
    [InlineData(1)]
    [InlineData(10)]
    public void A_bone_is_as_thick_for_its_length_whatever_the_models_size(float scale)
    {
        // A radar's is ten metres long, and was a needle.
        SceneSkeleton skeleton = Skeleton((-1, Vector3.Zero), (0, new(0, 0, scale)));
        ViewportVertex[] bone = new BoneShapes([skeleton], new Aabb3(Box.Minimum * scale, Box.Maximum * scale), Vector3.Zero).Build().Shapes[..24];
        Assert.Equal(.1f, bone.Max(corner => new Vector2(corner.Position.X, corner.Position.Y).Length()) / scale, .001f);
    }

    [Fact]
    public void The_one_picked_and_those_below_it_are_lit()
    {
        ViewportVertex[] triangles = new BoneShapes([Rig], Box, Vector3.Zero).Build(new BoneShapes.Pick(0, 2)).Shapes;
        Assert.Contains(triangles, corner => corner.Colour == BoneShapes.Picked);
        Assert.Equal(2 * 24, triangles.Count(corner => corner.Colour == BoneShapes.Below));
        Assert.Equal(2 * 24, triangles.Count(corner => corner.Colour == BoneShapes.Colour));
    }

    [Fact]
    public void One_far_outside_the_model_is_left_out()
    {
        // As a vehicle's helpers, metres away from it.
        SceneSkeleton skeleton = Skeleton((-1, Vector3.Zero), (0, new(0, 0, 1)), (0, new(40, 0, 0)), (2, new(40, 0, 1)));
        (ViewportVertex[] triangles, ViewportSegment[] links) = new BoneShapes([skeleton], Box, Vector3.Zero).Build();
        Assert.All(triangles, corner => Assert.True(corner.Position.X < 2));
        Assert.All(links, link => Assert.True(link.B.X < 2));
    }

    [Fact]
    public void A_hub_has_lines_to_what_hangs_from_it_in_place_of_shapes()
    {
        SceneSkeleton car = Skeleton([(-1, Vector3.Zero), .. Enumerable.Range(1, 30).Select(i => (0, new Vector3(i * .03f, .2f, .5f)))]);
        (ViewportVertex[] triangles, ViewportSegment[] links) = new BoneShapes([car], Box, Vector3.Zero).Build();
        Assert.Equal(31 * 24, triangles.Length);
        Assert.Equal(30, links.Length);
    }

    [Fact]
    public void A_ray_finds_the_bone_it_passes_nearest()
    {
        var shapes = new BoneShapes([Rig], Box, Vector3.Zero);
        Assert.Equal(new BoneShapes.Pick(0, 1), shapes.At(new Vector3(.01f, -5, 1.5f), Vector3.UnitY));
        Assert.Equal(new BoneShapes.Pick(0, 2), shapes.At(new Vector3(.5f, -5, 2), Vector3.UnitY));
        Assert.Equal(new BoneShapes.Pick(0, 4), shapes.At(new Vector3(-.5f, -5, 2), Vector3.UnitY));
        Assert.Null(shapes.At(new Vector3(.5f, -5, 1), Vector3.UnitY));
        // Behind it.
        Assert.Null(shapes.At(new Vector3(0, -5, 1), -Vector3.UnitY));
    }

    [Fact]
    public void Bones_that_hang_from_none_there_or_from_themselves_are_roots()
    {
        SceneSkeleton skeleton = Skeleton((-1, Vector3.Zero), (99, Vector3.One), (3, Vector3.One), (2, Vector3.Zero), (0, Vector3.One));
        Assert.Equal([0, 1, 2, 3], skeleton.Roots);
        Assert.Equal([4], skeleton.Below(0));
        Assert.Equal(-1, skeleton.Above(2));
    }
}
