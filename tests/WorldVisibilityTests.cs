using HikariHopper.Rendering.World;

namespace HikariHopper.Tests;

// RedFury's tests of the render passes the world copied from it; the pass is passed as int, WorldRenderPass being internal.
public sealed class WorldVisibilityTests
{
    [Theory]
    [InlineData(0u, 0x800UL, (int)WorldRenderPass.Shadows)]
    [InlineData(0u, 0x2000UL, (int)(WorldRenderPass.All & ~WorldRenderPass.Shadows))]
    [InlineData(0x00400000u, 0x800UL, (int)WorldRenderPass.None)]
    [InlineData(0x00800000u, 0x2000UL, (int)WorldRenderPass.None)]
    [InlineData(0x08000000u, 0x800UL, (int)(WorldRenderPass.Shadows | WorldRenderPass.WaterReflections))]
    [InlineData(0u, 0x100002800UL, (int)WorldRenderPass.None)]
    [InlineData(0u, 0x8000000000200000UL, (int)WorldRenderPass.All)]
    public void AuthoredArchetypeMaskCombinesWithEntityOverrides(uint entity, ulong archetype, int expected)
        => Assert.Equal((WorldRenderPass)expected, WorldVisibility.Resolve(entity, archetype));

    [Fact]
    public void AllOnlyAndDontCombinationsResolveIndependentDestinations()
    {
        uint[] only = [0x00800000, 0x02000000, 0x08000000, 0x20000000];
        uint[] dont = [0x00400000, 0x01000000, 0x04000000, 0x10000000];
        WorldRenderPass[] destinations = [WorldRenderPass.Shadows, WorldRenderPass.Reflections, WorldRenderPass.WaterReflections, WorldRenderPass.MirrorReflections];
        for (int include = 0; include < 16; include++) for (int exclude = 0; exclude < 16; exclude++)
        {
            uint flags = 0; var expected = include == 0 ? WorldRenderPass.Main : WorldRenderPass.None;
            for (int i = 0; i < 4; i++)
            {
                if ((include & (1 << i)) != 0) flags |= only[i];
                if ((exclude & (1 << i)) != 0) flags |= dont[i];
                if ((include == 0 || (include & (1 << i)) != 0) && (exclude & (1 << i)) == 0) expected |= destinations[i];
            }
            Assert.Equal(expected, WorldVisibility.Resolve(flags));
            Assert.Equal(expected, WorldVisibility.Resolve(flags | 0xC0030203));
        }
    }

    [Fact]
    public void OpaqueOnlyGateHasNoInventedDestination()
    {
        Assert.Equal(WorldRenderPass.None, WorldVisibility.Resolve(0x4000));
        Assert.Equal(WorldRenderPass.Shadows, WorldVisibility.Resolve(0x804000));
    }
}
