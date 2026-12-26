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
    public void CoverageKeepsRegularNodesThenReadyBatchesInPriorityOrder()
    {
        var grass = new WorldGrass();
        var near = Node(0, 10, 1); var far = Node(1, 10, 70);
        var first = Node(2, 0, 5) with { Grass = null };
        var last = Node(3, 0, 7) with { Grass = null };
        WorldLodNode[] nodes = [far, first, near, last];
        var failed = new HashSet<WorldEntityId>();
        Assert.Equal([first, last], grass.Update(nodes, Vector3.Zero, 20, out int count));
        Assert.Equal(0, count);
        Assert.Same(near, grass.Next(failed));
        Assert.Same(far, grass.Next(new HashSet<WorldEntityId> { near.Id }));

        var a = near with { Grass = null, Instances = new WorldInstance[3] };
        var b = far with { Grass = null, Instances = new WorldInstance[4] };
        Assert.True(grass.Complete(far, b));
        Assert.True(grass.Complete(near, a));
        Assert.Null(grass.Next(failed));
        Assert.Equal([first, last, a, b], grass.Update(nodes, Vector3.Zero, 20, out count));
        Assert.Equal(7, count);
        Assert.Equal([first, last, a], grass.Update(nodes, Vector3.Zero, 10, out count));
        Assert.Equal(3, count);
        Assert.False(grass.Complete(far, b));
    }

    [Fact]
    public void ReplacingOrRemovingADescriptorDiscardsItsExpansionAndRejectsLateResults()
    {
        var grass = new WorldGrass();
        var original = Node(0, 5, 1);
        var replacement = original with { };
        var batch = original with { Grass = null, Instances = new WorldInstance[5] };
        grass.Update([original], Vector3.Zero, 5, out _);
        Assert.True(grass.Complete(original, batch));
        Assert.Empty(grass.Update([replacement], Vector3.Zero, 5, out int count));
        Assert.Equal(0, count);
        Assert.False(grass.Complete(original, batch));
        Assert.Same(replacement, grass.Next(new HashSet<WorldEntityId>()));
        Assert.True(grass.Complete(replacement, batch));
        Assert.Empty(grass.Update([], Vector3.Zero, 5, out count));
        Assert.Equal(0, count);
        Assert.False(grass.Complete(replacement, batch));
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
