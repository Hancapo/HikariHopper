using System.Numerics;
using HikariHopper.Rendering.World;

namespace HikariHopper.Tests;

// What the frames drawn say is hidden (WorldOcclusion), without a GPU: a frame of 64 by 32 tiles looking north from the
// origin, and the order the rest is drawn in (WorldNearFirst).
public sealed class WorldOcclusionTests
{
    private const int Across = 64, Down = 32;
    private const float Near = .1f;

    private static OcclusionView At(Vector3 eye, float yaw = 0) => new(eye, new Vector3(MathF.Sin(yaw), MathF.Cos(yaw), 0),
        new Vector3(MathF.Cos(yaw), -MathF.Sin(yaw), 0), Vector3.UnitZ, 1, .5f);

    // A wall ten metres north, as wide as the frame but for the tiles from `from` to `to`, which see the sky.
    private static WorldOcclusion Wall(int from = 0, int to = 0)
    {
        var depths = new float[Across * Down];
        for (int i = 0; i < depths.Length; i++)
            depths[i] = i % Across >= from && i % Across < to ? 0 : Near / 10;
        var occlusion = new WorldOcclusion();
        occlusion.Take(depths, Near, Across, Down, At(Vector3.Zero));
        return occlusion;
    }

    [Fact]
    public void What_is_behind_the_wall_is_hidden_and_what_is_before_it_or_through_it_is_not()
    {
        WorldOcclusion occlusion = Wall();
        Assert.False(occlusion.Ready);
        occlusion.Project(At(Vector3.Zero));
        Assert.True(occlusion.Ready);
        Assert.True(occlusion.Hides(new Vector3(0, 20, 0), 1));
        Assert.True(occlusion.Hides(new Vector3(15, 20, 5), 2));
        Assert.False(occlusion.Hides(new Vector3(0, 5, 0), 1));
        Assert.False(occlusion.Hides(new Vector3(0, 11, 0), 2));
        // Around the camera.
        Assert.False(occlusion.Hides(new Vector3(0, 20, 0), 30));
    }

    [Fact]
    public void What_shows_through_a_gap_of_one_tile_is_not_hidden()
    {
        WorldOcclusion occlusion = Wall(32, 33);
        foreach (Vector3 eye in new[] { Vector3.Zero, new Vector3(.02f, 0, 0), new Vector3(0, .05f, .01f) })
        {
            occlusion.Project(At(eye));
            Assert.False(occlusion.Hides(new Vector3(.3f, 20, 0), .5f));
            Assert.False(occlusion.Hides(new Vector3(0, 200, 0), 50));
            Assert.True(occlusion.Hides(new Vector3(-8, 20, 0), .5f));
        }
    }

    [Fact]
    public void What_comes_out_from_behind_the_wall_as_the_camera_moves_is_not_hidden()
    {
        // The wall's left half only: its edge is straight ahead.
        WorldOcclusion occlusion = Wall(32, 64);
        var behind = new Vector3(-3, 30, 0);
        occlusion.Project(At(Vector3.Zero));
        Assert.True(occlusion.Hides(behind, .5f));
        // From two metres to the right the line to it passes the wall a third of a metre past its edge; from the left it
        // doesn't.
        occlusion.Project(At(new Vector3(2, 0, 0)));
        Assert.False(occlusion.Hides(behind, .5f));
        occlusion.Project(At(new Vector3(-2, 0, 0)));
        Assert.True(occlusion.Hides(behind, .5f));
    }

    [Fact]
    public void What_the_frame_did_not_see_hides_nothing()
    {
        WorldOcclusion occlusion = Wall();
        // Turned a quarter right: only the frame's right edge is still in view, on the left.
        occlusion.Project(At(Vector3.Zero, MathF.PI / 2));
        Assert.False(occlusion.Hides(new Vector3(20, 0, 0), 1));
        // Nor does a frame drawn far from here, or one forgotten.
        occlusion.Project(At(new Vector3(0, -40, 0)));
        Assert.False(occlusion.Ready);
        occlusion.Project(At(Vector3.Zero));
        Assert.True(occlusion.Ready);
        occlusion.Clear();
        occlusion.Project(At(Vector3.Zero));
        Assert.False(occlusion.Ready);
    }

    [Fact]
    public void The_entries_left_keep_their_order_and_are_drawn_nearest_first()
    {
        const int count = 5000;
        var set = new WorldCullSet { X = new float[count], Y = new float[count], Z = new float[count], R = new float[count] };
        for (int i = 0; i < count; i++)
            (set.Y[i], set.R[i]) = (i % 2 == 0 ? 5 : 20 + i, .5f);
        WorldOcclusion occlusion = Wall();
        occlusion.Project(At(Vector3.Zero));
        List<int> entries = [.. Enumerable.Range(0, count)];
        occlusion.Cull(set, entries);
        Assert.Equal(Enumerable.Range(0, count).Where(i => i % 2 == 0), entries);

        for (int i = 0; i < count; i++)
            set.Y[i] = (i * 7919 % count) * 3;
        entries = [.. Enumerable.Range(0, count)];
        new WorldNearFirst().Order(set, entries, Vector3.Zero);
        Assert.Equal(Enumerable.Range(0, count), entries.Order());
        // In bands: never one after another more than an eighth of a doubling nearer.
        float furthest = 0;
        foreach (int entry in entries)
        {
            Assert.True(set.Y[entry] <= 1 || set.Y[entry] > furthest / 1.2f, $"{set.Y[entry]} m after {furthest} m");
            furthest = Math.Max(furthest, set.Y[entry]);
        }
    }
}
