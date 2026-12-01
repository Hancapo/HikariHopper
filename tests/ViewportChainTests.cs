using System.Diagnostics;
using HikariHopper.Views;

namespace HikariHopper.Tests;

// A frame that asks for the next itself keeps the viewport's pacer from asking only while that ask can still be
// answered: a minimized window's viewport is never sent the paint, nor sent one when it's restored.
public sealed class ViewportChainTests
{
    [Fact]
    public void A_frame_asking_for_the_next_holds_the_pacer_off_only_briefly()
    {
        long at = Stopwatch.GetTimestamp();
        long Later(double seconds) => at + (long)(seconds * Stopwatch.Frequency);
        // Its paint is still on its way: the pacer leaves it to come.
        Assert.False(ViewportHost.ChainLapsed(at, Later(.002)));
        Assert.False(ViewportHost.ChainLapsed(at, Later(ViewportHost.ChainPatience * .9)));
        // It never came: the pacer asks again, as it does every vertical blank, minimized or not.
        Assert.True(ViewportHost.ChainLapsed(at, Later(ViewportHost.ChainPatience * 1.1)));
        Assert.True(ViewportHost.ChainLapsed(at, Later(60)));
    }
}
