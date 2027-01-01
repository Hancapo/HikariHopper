using System.Numerics;
using HikariHopper.Games.Gta5.World;
using HikariHopper.Rendering.World;
using Xunit;

namespace HikariHopper.Tests;

public class GtaScriptMapsTests
{
    private static readonly Vector3 City = new(200, 300, 0), Island = new(4800, -5000, 0);

    [Fact]
    public void Maps_not_on_at_the_start_are_unused_but_in_a_place_scripts_bring_whole()
    {
        // In the city: a house as it starts with its LOD, burnt with its LOD, a stall by day, and a map of nothing. On the
        // island, a place scripts bring, where one thing is always there.
        var scripted = new Dictionary<uint, (uint, Vector3)>
        {
            [1] = (2, City), [2] = (0, City), [3] = (4, City), [4] = (0, City), [5] = (0, City), [6] = (0, City), [7] = (8, Island), [8] = (0, Island), [9] = (0, Island),
        };
        (uint, Vector3)[] placed = [.. Enumerable.Repeat((100u, City), 50), .. new uint[] { 1, 2, 3, 4, 5 }.Select(map => (map, City)),
            (100u, Island), .. Enumerable.Repeat((7u, Island), 10), (8u, Island)];
        Assert.Equal(new uint[] { 3, 4, 6 }, GtaScriptMaps.Unused(new HashSet<uint> { 1, 999 }, scripted, [5u], placed).Order());
        // One over two places goes by where most of it is.
        Assert.DoesNotContain(3u, GtaScriptMaps.Unused(new HashSet<uint> { 1 }, scripted, [5u], [.. placed, .. Enumerable.Repeat((3u, Island), 2)]));
    }

    [Fact]
    public void Lod_maps_keep_the_times_of_the_maps_under_them()
    {
        // Two stalls under one LOD map, under another; and a map under one that's always there.
        var scripted = new Dictionary<uint, (uint, Vector3)> { [1] = (3, default), [2] = (3, default), [3] = (4, default), [4] = (0, default), [5] = (100, default) };
        var schedules = new Dictionary<uint, WorldMapSchedule> { [1] = new(0b0011, [7]), [2] = new(0b0110, [8]), [5] = new(0b1000, null) };
        GtaScriptMaps.ScheduleLods(schedules, scripted);
        Assert.Equal(new uint[] { 1, 2, 3, 4, 5 }, schedules.Keys.Order());
        Assert.All(new uint[] { 3, 4 }, lod =>
        {
            Assert.Equal(0b0111u, schedules[lod].Hours);
            Assert.Equal(new uint[] { 7, 8 }, schedules[lod].Weathers!.Order());
        });
    }
}
