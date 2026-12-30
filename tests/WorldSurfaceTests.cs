using System.Numerics;
using HikariHopper.Rendering;

namespace HikariHopper.Tests;

/// <summary>How an object is put on a surface: by which of its sides, and upright on a wall.</summary>
public sealed class WorldSurfaceTests
{
    private static readonly Vector3 Least = new(-1, -.5f, -2), Most = new(3, .25f, 1);

    private static Vector3 Out(SurfaceSide side) => side switch
    {
        SurfaceSide.Back => Vector3.UnitY, SurfaceSide.Front => -Vector3.UnitY, SurfaceSide.Left => -Vector3.UnitX,
        SurfaceSide.Right => Vector3.UnitX, SurfaceSide.Top => Vector3.UnitZ, _ => -Vector3.UnitZ,
    };

    private static void Near(Vector3 expected, Vector3 actual) => Assert.True(Vector3.Distance(expected, actual) < .001f, $"{actual}, not {expected}.");

    [Fact]
    public void Each_side_goes_against_any_surface_and_the_heading_it_has_there_is_found_again()
    {
        foreach (SurfaceSide side in Enum.GetValues<SurfaceSide>())
            foreach (Vector3 way in new Vector3[] { new(0, 0, 1), new(0, 0, -1), new(1, 0, 0), new(0, -1, 0), new(-1, 2, .3f), new(1, 1, 3), new(.2f, 0, -1) })
            {
                var surface = new WorldSurface(new Vector3(4, 5, 6), Vector3.Normalize(way));
                Vector3 rest = WorldSurface.RestOf(side, Least, Most);
                Matrix4x4 at = surface.Place(.7f, rest, .125f, side);
                Near(-surface.Normal, Vector3.TransformNormal(Out(side), at));
                Near(surface.Position + .125f * surface.Normal, Vector3.Transform(rest, at));
                Assert.Equal(1, at.GetDeterminant(), 3);
                Assert.Equal(.7f, WorldSurface.HeadingOf(at with { Translation = Vector3.Zero }, side), 3);
            }
    }

    [Fact]
    public void It_rests_by_its_pivot_or_by_the_middle_of_a_side_the_pivot_isnt_over()
    {
        // A lamp post with its arm out one way and its footing under the ground, a sofa, a door on its hinge and one
        // modelled away from its pivot.
        Assert.Equal(default, WorldSurface.RestOf(SurfaceSide.Bottom, new(-.2f, -5, -1.2f), new(.2f, .3f, 9)));
        Assert.Equal(new Vector3(0, 0, -.5f), WorldSurface.RestOf(SurfaceSide.Bottom, new(-1.5f, -1, -.5f), new(1.5f, 1, .5f)));
        Near(new Vector3(-.65f, 0, -1), WorldSurface.RestOf(SurfaceSide.Bottom, new(-1.3f, -.1f, -1), new(0, .1f, 1)));
        Near(new Vector3(15, 3, 2), WorldSurface.RestOf(SurfaceSide.Back, new(10, 1, 1), new(20, 3, 3)));
        // By its back, up its side as well.
        Assert.Equal(new Vector3(0, 0, 0), WorldSurface.RestOf(SurfaceSide.Back, new(-.7f, -.3f, -.3f), new(.7f, 0, .6f)));
    }

    [Fact]
    public void It_hangs_upright_whichever_way_the_wall_faces()
    {
        for (int i = 0; i < 8; i++)
        {
            var wall = new WorldSurface(default, new Vector3(MathF.Cos(i), MathF.Sin(i), 0));
            foreach (SurfaceSide side in new[] { SurfaceSide.Back, SurfaceSide.Front, SurfaceSide.Left, SurfaceSide.Right })
                Near(Vector3.UnitZ, Vector3.TransformNormal(Vector3.UnitZ, wall.Place(0, default, 0, side)));
        }
        // One hung from a ceiling isn't upside down.
        Near(Vector3.UnitZ, Vector3.TransformNormal(Vector3.UnitZ, new WorldSurface(default, -Vector3.UnitZ).Place(0, default, 0, SurfaceSide.Top)));
    }

    [Fact]
    public void One_made_for_a_wall_or_a_ceiling_hangs_from_it_and_any_other_stands()
    {
        WorldSurface floor = new(default, Vector3.UnitZ), wall = new(default, -Vector3.UnitY), ceiling = new(default, -Vector3.UnitZ);
        // The boxes of a wall lamp, a clock, a ceiling lamp, a barrel and an electrical box.
        (Vector3 Least, Vector3 Most, SurfaceSide Wall, SurfaceSide Ceiling)[] all =
        [
            (new(-.18f, -.15f, -.08f), new(.18f, 0, .08f), SurfaceSide.Back, SurfaceSide.Bottom),
            (new(-.22f, -.03f, -.22f), new(.22f, .03f, .22f), SurfaceSide.Back, SurfaceSide.Bottom),
            (new(-.43f, -.28f, -.14f), new(.43f, .28f, 0), SurfaceSide.Bottom, SurfaceSide.Top),
            (new(-.28f, -.28f, -.48f), new(.28f, .28f, .48f), SurfaceSide.Bottom, SurfaceSide.Bottom),
            (new(-1.7f, -.6f, 0), new(1.9f, 0, 2.4f), SurfaceSide.Bottom, SurfaceSide.Bottom),
        ];
        foreach (var (least, most, onWall, onCeiling) in all)
            Assert.Equal((SurfaceSide.Bottom, onWall, onCeiling), (floor.SideOf(least, most), wall.SideOf(least, most), ceiling.SideOf(least, most)));
    }
}
