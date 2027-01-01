using System.Numerics;
using HikariHopper.Games.Gta5.World;
using HikariHopper.Rendering.World;
using Xunit;

namespace HikariHopper.Tests;

public class GtaScriptMapsTests
{
    private static readonly Vector3 City = new(200, 300, 0), Island = new(4800, -5000, 0);

    [Fact]
    public void Maps_not_on_at_the_start_are_told_apart_by_the_place_scripts_bring()
    {
        // In the city: a house as it starts with its LOD, burnt with its LOD, a stall by day, and a map of nothing. On the
        // island, a place scripts bring, where one thing is always there: Cayo Perico's pack's maps, one of them of nothing,
        // the base game's, and another pack's. And one of the pack's in the city.
        var scripted = new Dictionary<uint, GtaScriptMap>
        {
            [1] = new(2, City, null), [2] = new(0, City, null), [3] = new(4, City, null), [4] = new(0, City, null), [5] = new(0, City, null), [6] = new(0, City, null),
            [7] = new(8, Island, "mpheist4"), [8] = new(0, Island, "mpheist4"), [9] = new(0, Island, "mpheist4"), [10] = new(0, Island, null), [11] = new(0, Island, "mpheist"),
            [12] = new(0, City, "mpheist4"),
        };
        (uint, Vector3)[] placed = [.. Enumerable.Repeat((100u, City), 50), .. new uint[] { 1, 2, 3, 4, 5 }.Select(map => (map, City)),
            (100u, Island), .. Enumerable.Repeat((7u, Island), 10), (8u, Island), (10u, Island), (11u, Island), (12u, City)];
        Dictionary<uint, GtaMapGroup> unused = GtaScriptMaps.Unused(new HashSet<uint> { 1, 999 }, scripted, [5u], placed);
        uint[] Of(GtaMapGroup group) => [.. unused.Where(map => map.Value == group).Select(map => map.Key).Order()];
        Assert.Equal(new uint[] { 3, 4, 6, 11, 12 }, Of(GtaMapGroup.Script));
        Assert.Equal(new uint[] { 7, 8, 9 }, Of(GtaMapGroup.CayoPerico));
        Assert.Equal(new uint[] { 10 }, Of(GtaMapGroup.NorthYankton));
        // One over two places goes by where most of it is.
        Assert.Equal(GtaMapGroup.NorthYankton, GtaScriptMaps.Unused(new HashSet<uint> { 1 }, scripted, [5u], [.. placed, .. Enumerable.Repeat((3u, Island), 2)])[3]);
    }

    [Theory]
    [InlineData(@"D:\Grand Theft Auto V\update\x64\dlcpacks\mpheist4\dlc.rpf!/x64/levels/gta5/h4_beach.ymap", "mpheist4")]
    [InlineData(@"D:\Grand Theft Auto V\update\update.rpf!/dlc_patch/mpHeist4/x64/h4_beach.ymap", "mpheist4")]
    [InlineData(@"D:\Grand Theft Auto V\x64c.rpf!/levels/gta5/_prologue/plg_01.rpf!/prologue01i_lod.ymap", null)]
    public void A_file_s_pack_is_known_by_where_it_is(string source, string? pack) => Assert.Equal(pack, GtaScriptMaps.PackOf(source));

    [Fact]
    public void Lod_maps_keep_the_times_of_the_maps_under_them()
    {
        // Two stalls under one LOD map, under another; and a map under one that's always there.
        var scripted = new Dictionary<uint, GtaScriptMap> { [1] = new(3, default, null), [2] = new(3, default, null), [3] = new(4, default, null), [4] = default, [5] = new(100, default, null) };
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
