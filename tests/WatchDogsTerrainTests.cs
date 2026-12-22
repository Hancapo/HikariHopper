using System.Buffers.Binary;
using System.Numerics;
using DogsFury.Worlds;
using HikariHopper.Games.WatchDogs;

namespace HikariHopper.Tests;

public sealed class WatchDogsTerrainTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_cutout_keeps_its_one_metre_outline_at_both_detail_levels(bool detailed)
    {
        var sector = new TerrainSector();
        var data = new byte[TerrainPatch.DataLength];
        for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++)
                data[339 + 4 * (y * 65 + x)] = 0xE0;
        sector.Patches[0] = new TerrainPatch(data);
        // Leave just the south-east and north-west corners of a two-metre square.
        data[339 + 4 * (2 * 65 + 3)] = 0;
        data[339 + 4 * (3 * 65 + 2)] = 0;
        sector.Patches[1] = new TerrainPatch(data);
        sector.Patches[2] = new TerrainPatch(new byte[TerrainPatch.DataLength]);
        var paints = new[] { "empty", "cut", "solid" }.Select(name => WatchDogsSurface.PlainSurface(name)).ToArray();
        var scene = WatchDogsScene.ReadTerrain("test", sector, Vector2.Zero, paints, detailed);

        Assert.Equal(2, scene.Parts.Count);
        var cut = scene.Parts[0];
        Assert.Same(paints[1], scene.Materials[cut.Material]);
        Assert.Equal(12u, cut.IndexCount);
        Vector3 Corner(int index) => scene.Vertices[cut.BaseVertex + scene.Indices[index]].Position + scene.Origin;
        Assert.Equal(new Vector3(67, 2, 0), Corner(0));
        Assert.Equal(new Vector3(68, 3, 0), Corner(2));
        Assert.Equal(new Vector3(66, 3, 0), Corner(6));
        Assert.Equal(new Vector3(67, 4, 0), Corner(8));
        var solid = scene.Parts[1];
        Assert.Same(paints[2], scene.Materials[solid.Material]);
        Assert.Equal(new Vector3(128, 0, 0), scene.Vertices[solid.BaseVertex].Position + scene.Origin);
    }

    [Fact]
    public void FineGroundKeepsInteriorSamplesAndMeetsTheCoarseSectorAtItsEdge()
    {
        var sector = new TerrainSector();
        var heights = new TerrainPatch(new byte[TerrainPatch.DataLength]);
        sector.Patches[0] = heights;
        void Height(int x, int y, ushort metres) =>
            BinaryPrimitives.WriteUInt16LittleEndian(heights.Data[(336 + 4 * (y * 65 + x))..], (ushort)(metres * 128));
        Height(0, 0, 10);
        Height(2, 0, 14);
        Height(1, 1, 19);
        var paint = WatchDogsSurface.PlainSurface("test");
        var fine = WatchDogsScene.ReadTerrain("test", sector, Vector2.Zero, [paint], true);
        var coarse = WatchDogsScene.ReadTerrain("test", sector, Vector2.Zero, [paint], false);
        Assert.Equal(19, (fine.Vertices[66].Position + fine.Origin).Z);
        Assert.Equal(Vector3.Lerp(coarse.Vertices[0].Position, coarse.Vertices[1].Position, .5f) + coarse.Origin,
            fine.Vertices[1].Position + fine.Origin);
    }

    [Fact]
    public void SparsePatchesKeepTheirPaintAndShareNormalsAlongTheirCommonEdge()
    {
        var sector = new TerrainSector();
        sector.Patches[5] = new TerrainPatch(new byte[TerrainPatch.DataLength]);
        var right = sector.Patches[6] = new TerrainPatch(new byte[TerrainPatch.DataLength]);
        BinaryPrimitives.WriteUInt16LittleEndian(right.Data[(336 + 4 * (65 + 1))..], 128);
        var paints = Enumerable.Range(0, 16).Select(i => WatchDogsSurface.PlainSurface($"patch{i}")).ToArray();
        var scene = WatchDogsScene.ReadTerrain("test", sector, Vector2.Zero, paints, true);
        Assert.Same(paints[5], scene.Materials[scene.Parts[0].Material]);
        Assert.Same(paints[6], scene.Materials[scene.Parts[1].Material]);
        var a = scene.Vertices[65 + 64];
        var b = scene.Vertices[65 * 65 + 65];
        Assert.Equal(a.Position, b.Position);
        Assert.Equal(a.Normal, b.Normal);
        Assert.True(a.Normal.X < 0);
    }
}
