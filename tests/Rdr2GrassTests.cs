using System.Numerics;
using HikariHopper.Rendering.World;

namespace HikariHopper.Tests;

// RedFury's tests of the grass admission and placement the world copied from it.
public sealed class Rdr2GrassTests
{
    private static WorldLodNode Node(int index, int count, float x) => new(new(1, index), null, new(2, 2),
        Matrix4x4.Identity, new(x, 0, 0), 2, 100, 0, 0) { Grass = new(index, count, Vector3.Zero, 1) };

    [Fact]
    public void GrassAdmissionIsNearestFirstAndBoundedByWholeBatches()
    {
        var near = Node(0, 10, 1); var far = Node(1, 30, 100); var mid = Node(2, 10, 50);
        Assert.Equal(new[] { near, mid }, WorldGrass.Limit([far, mid, near], Vector3.Zero, 20));
        Assert.Empty(WorldGrass.Limit([near], Vector3.Zero, 0));
    }

    [Fact]
    public void NormalGrassIsAdmittedBeforeNearLowPriorityBatches()
    {
        var near = Node(0, 10, 1) with { EntityFlags = 2 }; var far = Node(1, 10, 50);
        Assert.Equal(new[] { far }, WorldGrass.Limit([near, far], Vector3.Zero, 10));
        Assert.Equal(new[] { far, near }, WorldGrass.Limit([near, far], Vector3.Zero, 20));
    }

    [Fact]
    public void GrassTransformUsesTerrainUpAndOwnPosition()
    {
        var v = new RedFury.Ymap.DecodedGrassInstance(new(10,20,30), Vector3.Normalize(new(0,1,1)), Vector3.One, 2, 1, 0);
        var t = Rdr2Grass.Transform(v, 1);
        Assert.Equal(new Vector3(10,20,30), t.Translation);
        Assert.True(Vector3.Distance(Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitZ,t)),v.TerrainNormal)<.0001f);
        Assert.Equal(new Vector3(0,0,2),Vector3.TransformNormal(Vector3.UnitZ,Rdr2Grass.Transform(v,0)));
    }
}
