using System.Diagnostics;
using HikariHopper.Views;

namespace HikariHopper.Tests;

/// <summary>A frame's wait for a busy GPU, given up on and tried again rather than stopping the window.</summary>
public sealed class FrameWaitTests
{
    [Fact]
    public void Only_the_first_try_waits_long_and_the_frame_is_timed_from_it()
    {
        var wait = new FrameWait();
        long start = Stopwatch.GetTimestamp();
        Assert.Equal(FrameWait.First, wait.Next(unlocked: false));
        wait.GaveUp(start);
        // The ticks bring the next tries; without them, each waits a little itself.
        Assert.Equal(0, wait.Next(unlocked: false));
        Assert.Equal(FrameWait.Again, wait.Next(unlocked: true));
        wait.GaveUp(start + 100);
        Assert.Equal(start, wait.Started(start + 200));
        // The next frame's wait is its own.
        Assert.Equal(FrameWait.First, wait.Next(unlocked: false));
        Assert.Equal(start + 300, wait.Started(start + 300));
        wait.GaveUp(start + 400);
        wait.Forget();
        Assert.Equal(start + 500, wait.Started(start + 500));
    }

    [Fact]
    public void A_wait_for_the_GPU_is_given_up_on_time_and_its_late_answer_doesnt_end_the_next_one()
    {
        Rendering.GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            gpu.Device.WaitIdle();
            ulong done = gpu.Device.Submitted;
            Assert.True(gpu.Device.WaitFor(done, 0));
            // One never submitted: not there, and no more than the time given is waited.
            var clock = Stopwatch.StartNew();
            Assert.False(gpu.Device.WaitFor(done + 1000, 0));
            Assert.False(gpu.Device.WaitFor(done + 1000, 20));
            Assert.InRange(clock.ElapsedMilliseconds, 15, 1000);
        }
    }
}
