using System.Buffers.Binary;
using System.Numerics;
using FiveFury.Rpf;
using HikariHopper.Core;
using HikariHopper.Rendering;

namespace HikariHopper.Tests;

public sealed class GtaTrafficLightsTests
{
    [Fact]
    public void The_games_random_numbers_come_from_a_groups_seed_as_its_generator_makes_them()
    {
        // distantlights_hd.dat's first group's seed, and the four floats the game draws from it for its spacing and speed.
        var random = new GtaTrafficLights.MthRandom(0x0DCC0EA8);
        float[] drawn = [random.Float(), random.Float(), random.Float(), random.Float()];
        Assert.Equal([.38779f, .22389f, .59961f, .69178f], drawn, new Near());
    }

    [Fact]
    public void Counts_too_large_for_the_file_are_refused_rather_than_wrap_round_to_its_size()
    {
        // 6 points × 715,827,884 is 2^32 + 8: in 32 bits, the 8 bytes past the tables this file has.
        const int tables = 8 + 3 * 32 * 32 * 4;
        var points = new byte[tables + 8];
        BinaryPrimitives.WriteInt32BigEndian(points, 715_827_884);
        Assert.Throws<InvalidDataException>(() => GtaTrafficLights.Read(points));

        // A block whose first group and counts add up past int's range, round to a negative.
        var blocks = new byte[tables];
        BinaryPrimitives.WriteInt32BigEndian(blocks.AsSpan(8), int.MaxValue);
        BinaryPrimitives.WriteInt32BigEndian(blocks.AsSpan(8 + 32 * 32 * 4), 1);
        Assert.Throws<InvalidDataException>(() => GtaTrafficLights.Read(blocks));
    }

    // A distantlights_hd.dat of one group: a straight road of the given points, in block (16, 16) (around the origin),
    // with the given properties (density, speed, lanes, two-way) and seed.
    private static byte[] File(Vector3[] points, ushort properties, int seed, float distanceOffset = 0)
    {
        const int table = 32 * 32 * 4;
        var data = new byte[8 + 3 * table + 6 * points.Length + 24];
        BinaryPrimitives.WriteInt32BigEndian(data, points.Length);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(4), 1);
        int block = 16 * 32 + 16;
        // First group 0; no coastal groups; one inland.
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(8 + 2 * table + block * 4), 1);
        int at = 8 + 3 * table;
        foreach (Vector3 point in points)
        {
            BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(at), (short)point.X);
            BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(at + 2), (short)point.Y);
            BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(at + 4), (short)point.Z);
            at += 6;
        }
        Vector3 centre = points.Aggregate(Vector3.Zero, (sum, point) => sum + point) / points.Length;
        BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(at), (short)centre.X);
        BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(at + 2), (short)centre.Y);
        BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(at + 4), (short)centre.Z);
        BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(at + 6), (short)points.Max(point => Vector3.Distance(point, centre)));
        BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(at + 8), 0);
        BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(at + 10), (short)points.Length);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(at + 12), properties);
        BinaryPrimitives.WriteSingleBigEndian(data.AsSpan(at + 16), distanceOffset);
        // The seed as the game reads it: not swapped.
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(at + 20), seed);
        return data;
    }

    private static readonly GtaCoronaVisuals Visuals = new()
    {
        DistantLightHours = new(20, 6),
        TrafficInlandHeight = 0,
        TrafficSpacing = 2,
        TrafficSpeed = 40,
        TrafficHeadlightColour = new(1, .95f, .91f),
        TrafficTaillightColour = new(1, .01f, 0),
    };

    [Fact]
    public void A_road_is_read_with_its_properties_and_its_seed_as_the_game_reads_it()
    {
        GtaTrafficLights traffic = GtaTrafficLights.Read(File([new(0, 2000, 0), new(0, 4000, 0)], 0x0228, 0x0DCC0EA8, 47.75f));
        GtaTrafficLights.Group group = Assert.Single(traffic.Groups);
        Assert.Equal((8, 2, 2, false, 47.75f, 0x0DCC0EA8, true), (group.Density, group.Speed, group.Lanes, group.TwoWay, group.DistanceOffset,
            group.Seed, group.Inland));
        Assert.Equal([new Vector3(0, 2000, 0), new Vector3(0, 4000, 0)], traffic.Points);
        Assert.Equal(new GtaTrafficLights.Block(16, 16, 0, 0, 1), Assert.Single(traffic.Blocks));
    }

    [Fact]
    public void A_roads_lights_are_spaced_along_it_past_the_cars_detail_distance_and_move_with_the_time_and_none_show_by_day()
    {
        // A one-way road of two lanes, density 8, speed class 1, from 600 m to 2 km north of a camera 100 m up.
        GtaTrafficLights traffic = GtaTrafficLights.Read(File([new(0, 600, 0), new(0, 2000, 0)], 0x0218, 0x0DCC0EA8));
        var eye = new Vector3(0, 0, 100);
        var lights = new List<GtaDistantLights.Light>();
        traffic.Layout(lights, Visuals, eye, 50, 23, (_, _) => true);
        Assert.NotEmpty(lights);
        Assert.All(lights, light =>
        {
            Assert.True(Vector3.Distance(light.Position, eye) > GtaTrafficLights.CarLodDistance);
            Assert.InRange(light.Position.Y, 600 - 3, 2000 + 3);
            Assert.Equal(GtaDistantLights.KindTraffic, light.Kind);
            // Going away from the camera: red tail-lights, the hour's fade full.
            Assert.Equal(0xFFFF0200u, light.Rgbi);
        });
        // Two seconds later the cars have moved on north.
        var later = new List<GtaDistantLights.Light>();
        traffic.Layout(later, Visuals, eye, 52, 23, (_, _) => true);
        Assert.NotEqual(lights.Select(light => light.Position), later.Select(light => light.Position));
        traffic.Layout(lights, Visuals, eye, 50, 12, (_, _) => true);
        Assert.Empty(lights);
    }

    [Fact]
    public void Stopped_traffic_keeps_its_lights_where_they_stand()
    {
        // The game's speed setting at nought: the cars stand still, rather than not being placed at all.
        GtaTrafficLights traffic = GtaTrafficLights.Read(File([new(0, 600, 0), new(0, 2000, 0)], 0x0218, 0x0DCC0EA8, 47.75f));
        var eye = new Vector3(0, 0, 100);
        GtaCoronaVisuals stopped = Visuals with { TrafficSpeed = 0 };
        var lights = new List<GtaDistantLights.Light>();
        traffic.Layout(lights, stopped, eye, 50, 23, (_, _) => true);
        Assert.NotEmpty(lights);
        Assert.All(lights, light => Assert.True(float.IsFinite(light.Position.Y)));
        var later = new List<GtaDistantLights.Light>();
        traffic.Layout(later, stopped, eye, 52, 23, (_, _) => true);
        Assert.Equal(lights.Select(light => light.Position), later.Select(light => light.Position));
    }

    [Fact]
    public void The_games_traffic_roads_are_read_from_its_files()
    {
        string root = TestGames.Legacy();
        var keys = new Rpf7Keys(GameKeys.Load(Path.Combine(root, "GTA5.exe")));
        using var game = FiveFury.Assets.GameInstallation.Open(root, FiveFury.GameTarget.Legacy, keys.Crypto,
            new FiveFury.Assets.GameInstallationOptions { DlcLevel = FiveFury.Assets.DlcLevel.Base });
        byte[] data = game.FileSystem.Resolve("common:/data/levels/gta5/distantlights_hd.dat").Value!.ReadStandalone();
        GtaTrafficLights traffic = GtaTrafficLights.Read(data);
        Assert.Equal((8859, 1797), (traffic.Points.Length, traffic.Groups.Length));
        Assert.Equal(1641, traffic.Groups.Count(group => group.Inland));
        Assert.Equal(unchecked((int)0x0DCC0EA8), traffic.Groups[0].Seed);
    }

    private sealed class Near : IEqualityComparer<float>
    {
        public bool Equals(float a, float b) => Math.Abs(a - b) < 1e-4f;
        public int GetHashCode(float value) => 0;
    }
}
