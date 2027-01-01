using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Hikari;
using HikariHopper.Views;

namespace HikariHopper.Tests;

public sealed class SmoothScrollingTests
{
    [AvaloniaFact]
    public void A_view_that_is_not_scrolling_has_no_timer_running() => Assert.False(SmoothScrolling.Attach(new ScrollViewer()).Ticking);
}
