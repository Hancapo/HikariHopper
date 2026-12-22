using System.Buffers.Binary;
using System.Numerics;
using DogsFury.Worlds;
using HikariHopper.Games.WatchDogs;

namespace HikariHopper.Tests;

public sealed class WatchDogsTerrainTests
{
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
