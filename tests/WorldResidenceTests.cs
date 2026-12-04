using HikariHopper.Rendering.World;

namespace HikariHopper.Tests;

// What the world may keep on the GPU, by the GPU's memory budget.
public sealed class WorldResidenceTests
{
    private const long GB = 1024L * 1024 * 1024;

    [Theory]
    [InlineData(0UL, 4 * GB)]
    [InlineData(24UL * GB, 4 * GB)]
    [InlineData(8UL * GB, 4 * GB)]
    [InlineData(6UL * GB, 3 * GB)]
    [InlineData(3UL * GB, 3 * GB / 2)]
    [InlineData(1UL * GB, 1 * GB)]
    [InlineData(ulong.MaxValue, 4 * GB)]
    public void Half_the_GPUs_budget_between_1_and_4_GB_and_4_where_it_cant_be_told(ulong budget, long expected) =>
        Assert.Equal(expected, WorldStreamer.ResidenceFor(budget));

    [Fact]
    public void The_GPU_tells_its_budget()
    {
        Rendering.GpuDevice gpu = TestGpu.Device();
        // A hardware adapter has memory of its own; the budget never exceeds what Windows could give it.
        ulong budget = gpu.Adapter.LocalMemoryBudget();
        Assert.True(budget > 0);
        Assert.InRange(WorldStreamer.ResidenceFor(budget), WorldStreamer.MinimumResidenceBytes, WorldStreamer.ResidenceBytes);
    }
}
