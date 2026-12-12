using System.Numerics;
using HikariHopper.Rendering.World;

namespace HikariHopper.Tests;

// RedFury's tests of the time-of-day filter the world copied from it.
public sealed class WorldTimeFilterTests
{
    // Night-only hours of most retail time archetypes: 21:00 through 06:59.
    private const uint Night = 0x0100007F | 0xE00000;

    private static WorldLodNode Node(uint map, int index, WorldEntityId? parent, int children = 0, uint time = WorldTimeFlags.AllHours) =>
        new(new(map, index), parent, new((uint)(map * 10 + index), 2), Matrix4x4.Identity, new(map * 100, 0, 0), 10, 1000, 100, children)
        { TimeFlags = time };

    [Fact]
    public void OutOfHoursTimeArchetypesAndTheirSubtreesAreNeitherRequestedNorDrawn()
    {
        var root = Node(1, 0, null, 1, Night); var child = Node(2, 0, root.Id, 0, Night); var day = Node(3, 0, null);
        var graph = new WorldLodGraph([root, child, day]);
        var filter = new WorldTimeFilter { Hour = 12 };
        filter.BeginSelection();
        var noon = graph.Select(Vector3.Zero, _ => true, active: filter.IsActive);
        Assert.Equal(new[] { day.Id }, noon.Coverage.Select(n => n.Id));
        Assert.Equal(new[] { day.Asset }, noon.Requested);
        filter.Hour = 22; filter.BeginSelection();
        var night = graph.Select(Vector3.Zero, _ => true, active: filter.IsActive);
        Assert.Contains(child.Id, night.Coverage.Select(n => n.Id));
        Assert.DoesNotContain(graph.Plan(Vector3.Zero, keys => keys.Count(), 100, active: n => WorldTimeFilter.ActiveAt(n, 12)), id => id == root.Id);
        Assert.Contains(root.Id, graph.Plan(Vector3.Zero, keys => keys.Count(), 100, active: n => WorldTimeFilter.ActiveAt(n, 22)));
        Assert.True(WorldTimeFilter.ActiveAt(day, 3));
    }

    [Fact]
    public void InactiveChildCountsAsCoveredSoItsParentStillRefines()
    {
        var parent = Node(1, 0, null, 2); var lit = Node(2, 0, parent.Id, 0, Night); var plain = Node(2, 1, parent.Id);
        var graph = new WorldLodGraph([parent, lit, plain]);
        var ready = new HashSet<WorldAssetKey> { parent.Asset, plain.Asset };
        var selected = graph.Select(Vector3.Zero, ready.Contains, active: n => WorldTimeFilter.ActiveAt(n, 12));
        Assert.Equal(new[] { plain.Id }, selected.Visible.Select(n => n.Id));
        Assert.DoesNotContain(lit.Asset, selected.Requested);
    }

    [Fact]
    public void EntitiesWithoutFlipWhileVisibleWaitUntilOffScreen()
    {
        var steady = Node(1, 0, null, 0, Night & ~WorldTimeFlags.FlipWhileVisible);
        var flipping = Node(2, 0, null, 0, Night);
        bool inView = true;
        var filter = new WorldTimeFilter { Hour = 23, InView = (_, _) => inView };
        filter.BeginSelection();
        Assert.True(filter.IsActive(steady)); Assert.True(filter.IsActive(flipping));
        filter.Hour = 12; filter.BeginSelection();
        Assert.True(filter.IsActive(steady)); Assert.False(filter.IsActive(flipping));
        Assert.True(filter.HasPendingSwitches);
        inView = false; filter.BeginSelection();
        Assert.False(filter.IsActive(steady)); Assert.False(filter.HasPendingSwitches);
        // An entity absent from the previous selection keeps no state and enters in its current-hour state.
        filter.Hour = 23; filter.BeginSelection(); filter.BeginSelection(); inView = true;
        Assert.True(filter.IsActive(steady));
        Assert.True(filter.IsActive(Node(3, 0, null)));
        Assert.Throws<ArgumentOutOfRangeException>(() => filter.Hour = 24);
    }

    [Fact]
    public void TimeFlagsTestTheHourBitOnly()
    {
        Assert.True(WorldTimeFlags.ActiveAt(Night, 0)); Assert.True(WorldTimeFlags.ActiveAt(Night, 21)); Assert.False(WorldTimeFlags.ActiveAt(Night, 7));
        Assert.True(WorldTimeFlags.ActiveAt(Night | WorldTimeFlags.FlipWhileVisible, 6));
        Assert.Throws<ArgumentOutOfRangeException>(() => WorldTimeFlags.ActiveAt(Night, 24));
        Assert.False(Node(1, 0, null).IsTimed); Assert.True(Node(1, 0, null, 0, Night).IsTimed);
        Assert.False(Node(1, 0, null, 0, WorldTimeFlags.AllHours | WorldTimeFlags.FlipWhileVisible).IsTimed);
    }
}
