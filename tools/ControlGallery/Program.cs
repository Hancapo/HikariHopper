using System.Runtime.InteropServices;
using System.Text;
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
        AppBuilder app = AppBuilder.Configure<GalleryApp>()
            .UsePlatformDetect()
            .With(new Win32PlatformOptions { OverlayPopups = true })
            .LogToTrace();
        if (args is not ["--list", ..])
            return app.StartWithClassicDesktopLifetime(args);
        // In words, in the terminal it's run from: an app with windows has none of its own.
        app.SetupWithoutStarting();
        if (!Console.IsOutputRedirected)
            AttachConsole(-1);
        using var terminal = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false));
        terminal.WriteLine(ControlIndex.Of(string.Join(' ', args[1..])));
        return 0;
    }

    [DllImport("kernel32.dll")]
    private static extern int AttachConsole(int process);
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
