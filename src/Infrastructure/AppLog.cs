using System.Runtime.InteropServices;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace HikariHopper.Infrastructure;

/// <summary>
/// The app's log (Serilog): a file a day in <see cref="Folder"/>, the last two weeks kept, each line written through as
/// it's logged so a crash can't lose it. It starts with what was run where (the version, Windows, .NET, the processor)
/// and what became of the sessions before (<see cref="CrashHistory"/>), and takes every exception nothing caught: on
/// the UI thread, on any other, in a task nobody awaited, and native crashes .NET never sees, each with a minidump
/// (<see cref="CrashDumps"/>). The GPU's own record of what it was asked for and what Direct3D said stays in gpu.log
/// beside it.
/// </summary>
internal static class AppLog
{
    private const string Template = "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] [{ThreadId}{ThreadName}] {SourceContext}: {Message:lj}{NewLine}{Exception}";

    // The last exception logged as unhandled: the UI thread's reaches the process's handler too.
    private static Exception? lastUnhandled;
    private static bool started;

    /// <summary>Where the logs are: %LOCALAPPDATA%\HikariHopper\logs, or HIKARI_LOG_FOLDER (a test's).</summary>
    public static string Folder { get; set; } = Environment.GetEnvironmentVariable("HIKARI_LOG_FOLDER") is { Length: > 0 } folder ? folder
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HikariHopper", "logs");

    /// <summary>
    /// Starts the log: from here on, <see cref="For{T}"/> loggers write to it, and exceptions nothing caught are
    /// written to it as the process goes down. <paramref name="mode"/> says how the app was run ("app", "self-test").
    /// </summary>
    public static void Start(string mode)
    {
        if (started)
            return;
        started = true;
        Directory.CreateDirectory(Folder);
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Is(Environment.GetEnvironmentVariable("HIKARI_LOG") == "debug" ? LogEventLevel.Debug : LogEventLevel.Information)
            .Enrich.With<ThreadEnricher>()
            .WriteTo.File(Path.Combine(Folder, "hikarihopper-.log"), outputTemplate: Template, rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14, fileSizeLimitBytes: 32 * 1024 * 1024, rollOnFileSizeLimit: true, shared: true,
                formatProvider: System.Globalization.CultureInfo.InvariantCulture)
            .CreateLogger();
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Unhandled(e.ExceptionObject as Exception, "the process", e.IsTerminating);
        TaskScheduler.UnobservedTaskException += (_, e) =>
            Log.ForContext(Constants.SourceContextPropertyName, "Tasks").Error(e.Exception, "A task failed and nothing awaited it");
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Stop();
        Log.ForContext(Constants.SourceContextPropertyName, "App").Information(
            "HikariHopper {Version} ({Build}) started as {Mode}: {Os}, {Runtime}, {Architecture}, {Cores} cores, culture {Culture}",
            Views.StartPage.AppVersion, BuildInfo.IsRelease ? "release" : "dev build", mode, RuntimeInformation.OSDescription,
            RuntimeInformation.FrameworkDescription, RuntimeInformation.ProcessArchitecture.ToString(), Environment.ProcessorCount,
            System.Globalization.CultureInfo.CurrentCulture.Name);
        CrashDumps.Install();
        CrashHistory.Begin(Log.ForContext(Constants.SourceContextPropertyName, "Sessions"));
    }

    /// <summary>Takes the UI thread's exceptions too, once Avalonia's dispatcher is running.</summary>
    public static void WatchUiThread() =>
        Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (_, e) => Unhandled(e.Exception, "the UI thread", terminating: !e.Handled);

    /// <summary>A logger whose lines say they come from <typeparamref name="T"/>.</summary>
    public static ILogger For<T>() => Log.ForContext<T>();

    /// <summary>Writes what's left and closes the file, as the app exits.</summary>
    public static void Stop()
    {
        if (!started)
            return;
        Log.ForContext(Constants.SourceContextPropertyName, "App").Information("Exited");
        CrashHistory.End();
        Log.CloseAndFlush();
        started = false;
    }

    /// <summary>
    /// An exception nothing caught, from <paramref name="where"/>: written once (the UI thread's reaches the process's
    /// handler too), and the file flushed when it takes the app down.
    /// </summary>
    internal static void Unhandled(Exception? error, string where, bool terminating)
    {
        if (error is not null && ReferenceEquals(error, lastUnhandled))
            return;
        lastUnhandled = error;
        // Going down, a dump of where every thread was.
        string? dump = terminating ? CrashDumps.WriteNow() : null;
        Log.ForContext(Constants.SourceContextPropertyName, "Crash").Fatal(error, "Unhandled exception on {Where}{Terminating}", where,
            terminating ? $", the app is closing; dump {dump ?? "not written"}" : "");
        if (terminating)
            Log.CloseAndFlush();
    }

    // Each line's thread: its id, and its name where it has one (" UI", " world-worker-2").
    private sealed class ThreadEnricher : ILogEventEnricher
    {
        public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
        {
            Thread thread = Thread.CurrentThread;
            logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("ThreadId", thread.ManagedThreadId));
            logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("ThreadName", thread.Name is { Length: > 0 } name ? " " + name : ""));
        }
    }
}
