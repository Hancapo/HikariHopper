using HikariHopper.Infrastructure;

namespace HikariHopper.Tests;

/// <summary>The app's log (Infrastructure/AppLog.cs): what it writes, where, and what it does with a crash.</summary>
[Collection(nameof(AppLogTests))]
public sealed class AppLogTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), $"hh-log-{Guid.NewGuid():N}");
    private readonly string previous = AppLog.Folder;

    public AppLogTests() => AppLog.Folder = folder;

    public void Dispose()
    {
        AppLog.Stop();
        AppLog.Folder = previous;
        try
        {
            Directory.Delete(folder, true);
        }
        catch (IOException)
        {
        }
    }

    private string Written()
    {
        string file = Assert.Single(Directory.GetFiles(folder, "hikarihopper-*.log"));
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return new StreamReader(stream).ReadToEnd();
    }

    [Fact]
    public void It_writes_a_file_a_day_that_starts_with_what_was_run_where_and_says_where_each_line_came_from()
    {
        AppLog.Start("test");
        AppLog.For<AppLogTests>().Warning(new InvalidDataException("The archive's header is damaged"), "Couldn't open {File}", "x64a.rpf");
        string text = Written();
        Assert.Matches($@"hikarihopper-{DateTime.Now:yyyyMMdd}\.log$", Directory.GetFiles(folder).Single());
        Assert.Matches(@"\[INF\] \[\d+[^\]]*\] App: HikariHopper (\d+\.\d+\.\d+\S*|dev( [0-9a-f]{8})?) started as test: .*Windows.*\.NET", text);
        Assert.Contains("[WRN]", text);
        Assert.Contains("HikariHopper.Tests.AppLogTests: Couldn't open x64a.rpf", text);
        // The exception in full, its type and message, under its line.
        Assert.Contains("System.IO.InvalidDataException: The archive's header is damaged", text);
        AppLog.Stop();
        Assert.EndsWith($"App: Exited{Environment.NewLine}", Written());
    }

    [Fact]
    public void An_exception_nothing_caught_is_written_once_with_its_stack_and_the_file_flushed_when_it_ends_the_app()
    {
        AppLog.Start("test");
        Exception error = Thrown();
        AppLog.Unhandled(error, "the UI thread", terminating: false);
        // The UI thread's reaches the process's handler too: once in the log.
        AppLog.Unhandled(error, "the process", terminating: true);
        string text = Written();
        Assert.Contains("[FTL]", text);
        Assert.Contains("Crash: Unhandled exception on the UI thread", text);
        Assert.DoesNotContain("on the process", text);
        Assert.Contains("System.InvalidOperationException: The frame's list was refused", text);
        Assert.Contains(nameof(Thrown), text);

        static Exception Thrown()
        {
            try
            {
                throw new InvalidOperationException("The frame's list was refused");
            }
            catch (InvalidOperationException caught)
            {
                return caught;
            }
        }
    }
}
