using System.Numerics;
using System.Runtime.InteropServices;
using HikariHopper.Games.Rdr2.Rendering;

namespace HikariHopper.Tests;

/// <summary>How the ambient boxes round the camera are put together for the surfaces to read.</summary>
public class Rdr2AmbientBoxesTests
{
    private static Rdr2AmbientBox Box(Vector3 position, Vector3 half, (int, int, int) size, float heading = 0, int order = 0, bool upper = false) =>
        new(0, "1", position, Matrix4x4.CreateRotationZ(heading), half, Vector3.One, Vector3.One * 1.5f, 2, 0, size, [], upper, order, false, true);

    [Fact]
    public void Boxes_go_in_the_textures_without_overlapping_and_the_furthest_are_left_out_when_they_dont_fit()
    {
        var random = new Random(5);
        (int X, int Y, int Z)[] sizes = [.. Enumerable.Range(0, 400).Select(_ => (random.Next(1, 25), random.Next(1, 25), random.Next(1, 14)))];
        (int X, int Y, int Z)[] places = Rdr2AmbientBoxes.Places(sizes, out int layers);
        Assert.Equal(400, places.Length);
        Assert.InRange(layers, 1, Rdr2AmbientBoxes.Depth);
        var taken = new HashSet<(int, int, int)>();
        for (int i = 0; i < places.Length; i++)
            for (int z = 0; z < sizes[i].Z; z++)
                for (int y = 0; y < sizes[i].Y; y++)
                    for (int x = 0; x < sizes[i].X; x++)
                    {
                        var at = (places[i].X + x, places[i].Y + y, places[i].Z + z);
                        Assert.True(taken.Add(at));
                        Assert.True(at.Item1 < Rdr2AmbientBoxes.Width && at.Item2 < Rdr2AmbientBoxes.Width && at.Item3 < layers);
                    }
        Assert.InRange(Rdr2AmbientBoxes.Places([.. Enumerable.Repeat((60, 60, 40), 9)], out _).Length, 1, 8);
        Assert.Empty(Rdr2AmbientBoxes.Places([], out layers));
        Assert.Equal(0, layers);
    }

    [Fact]
    public void A_box_is_listed_under_the_ground_it_stands_on_with_its_cells_as_light_not_colour()
    {
        // 20 m by 4 m, turned a quarter: its length runs north.
        Rdr2AmbientBox box = Box(new(1000, 500, 40), new(10, 2, 3), (2, 1, 1), MathF.PI / 2, order: 2), under = Box(new(1000, 500, 40), new(1, 1, 1), (2, 1, 1), order: 1);
        byte[] coded = [255, 188, 0, 255, 0, 0, 0, 0];
        Rdr2AmbientBoxes.Packed packed = Rdr2AmbientBoxes.Pack([box, under], new(1000.6f, 500.2f), (_, _) => new Rdr2AmbientCells(2, 1, 1, false, coded));
        Assert.Equal(2, packed.Count);
        float[] head = MemoryMarshal.Cast<byte, float>(packed.List.AsSpan(0, 16)).ToArray();
        Assert.Equal([1000 - 128, 500 - 128, .25f, 2], head);
        uint[] squares = MemoryMarshal.Cast<byte, uint>(packed.List.AsSpan(Rdr2AmbientBoxes.HeadBytes, Rdr2AmbientBoxes.SquareBytes)).ToArray();
        // Its fade reaches 15 m north and south and 3 m east and west, over squares of 4 m.
        uint At(float east, float north) => squares[(int)((north + 128) / 4) * 64 + (int)((east + 128) / 4)] & 255;
        Assert.Equal((2u, 1u, 1u, 0u, 0u), (At(0, 0), At(0, 14), At(0, -14), At(9, 0), At(0, 20)));
        // The one of a later order comes later in the list, which is what goes over the other.
        Vector4[] first = MemoryMarshal.Cast<byte, Vector4>(packed.List.AsSpan(Rdr2AmbientBoxes.HeadBytes + Rdr2AmbientBoxes.SquareBytes, Rdr2AmbientBoxes.BoxBytes)).ToArray();
        Assert.Equal(1, new Vector3(first[0].X, first[0].Y, first[0].Z).Length(), 3);
        // sRGB's full and half as six-bit floats: one is 0x3C0, 0.5 is 0x380.
        uint texel = BitConverter.ToUInt32(packed.Sides);
        Assert.Equal(0x3C0u, texel & 2047);
        Assert.InRange(texel >> 11 & 2047, 0x37Fu, 0x381u);
        Assert.Equal(0u, texel >> 22);
    }

    [Fact]
    public void A_place_is_held_by_a_box_inside_it_less_as_it_fades_and_not_behind_its_planes()
    {
        // 10 m each way along its length, faded out by 15; turned a quarter, so along y.
        Rdr2AmbientBox box = Box(new(100, 50, 0), new(10, 2, 3), (1, 1, 1), MathF.PI / 2);
        Assert.Equal(1, box.Held(new(100, 58, 0)), 4);
        Assert.Equal(.5f, box.Held(new(100, 62.5f, 0)), 4);
        Assert.Equal(0, box.Held(new(100, 66, 0)));
        Assert.Equal(0, box.Held(new(108, 50, 0)));
        Assert.Equal(0, (box with { Planes = [new(0, 1, 0, -60)] }).Held(new(100, 58, 0)));
    }
}
