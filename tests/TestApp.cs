using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using HikariHopper.Tests;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

namespace HikariHopper.Tests;

/// <summary>
/// Headless Avalonia with real Skia rendering, so UI tests can read back pixels. Popups render in
/// the window's overlay layer, as they do in the app (Qt Quick popups are items in their window).
/// </summary>
public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp()
    {
        AppBuilder builder = AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false, OverlayPopups = true })
            .AfterSetup(_ => TestClock.Begin());
        Action platform = builder.RuntimePlatformServicesInitializer!;
        return builder.UseRuntimePlatformSubsystem(() =>
        {
            TakeUIThread();
            platform();
        }, builder.RuntimePlatformServicesName!);
    }

    // Each test has an app of its own, and between two the UI thread is whichever asks for it first. When a thread an
    // earlier test left at work did, the app didn't start, and the test was left out with nothing said: xUnit's runner
    // only reports what goes wrong in tests that began. So this comes first of all, and takes it back.
    private static void TakeUIThread()
    {
        while (!Dispatcher.UIThread.CheckAccess())
            ResetBeforeUnitTests(null);
    }

    [UnsafeAccessor(UnsafeAccessorKind.StaticMethod)]
    private static extern void ResetBeforeUnitTests(Dispatcher? dispatcher);
}
