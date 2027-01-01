using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Platform;

namespace HikariHopper.Gallery;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // The games, whose marks EditionMark draws.
        GameModules.Register();
        // As the app itself starts (HikariHopper.Program.BuildAvaloniaApp), so menus and lists behave alike.
        DefaultMenuInteractionHandler.MenuShowDelay = TimeSpan.FromMilliseconds(225);
        return AppBuilder.Configure<GalleryApp>()
            .UsePlatformDetect()
            .With(new Win32PlatformOptions { OverlayPopups = true })
            .LogToTrace()
            .StartWithClassicDesktopLifetime(args);
    }
}

/// <summary>The app, its themes and its tooltips, with the gallery's window in place of its own: no session, no settings.</summary>
internal sealed class GalleryApp : App
{
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new GalleryWindow();
    }
}
