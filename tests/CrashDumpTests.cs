using System.Diagnostics;
using HikariHopper.Infrastructure;

namespace HikariHopper.Tests;

/// <summary>
/// What a crash leaves behind: a minidump and the exception in the log (CrashDumps), and, at the next start, what
/// Windows recorded of a session that died (CrashHistory). The crashes are the app's own, run as a child process.
/// </summary>
[Collection(nameof(AppLogTests))]
public sealed class CrashDumpTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), $"hh-crash-{Guid.NewGuid():N}");

    public void Dispose()
    {
        try
        {
            Directory.Delete(folder, true);
        }
        catch (IOException)
        {
        }
    }

    // The app run with the crash tests' switch, its log in the test's folder; its exit code.
    private int Crash(string kind)
    {
        string exe = Path.Combine(AppContext.BaseDirectory, "HikariHopper.exe");
        var start = new ProcessStartInfo(exe, ["--crash-test", kind]) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
        start.Environment["HIKARI_LOG_FOLDER"] = folder;
        start.Environment["HIKARI_CRASH_TEST"] = "1";
        using Process process = Process.Start(start)!;
        process.StandardError.ReadToEnd();
        Assert.True(process.WaitForExit(60_000), "the app to end");
        return process.ExitCode;
    }

    private string Log()
    {
        string file = Assert.Single(Directory.GetFiles(folder, "hikarihopper-*.log"));
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return new StreamReader(stream).ReadToEnd();
    }

    [Fact]
    public void A_dotnet_exception_nothing_caught_is_logged_with_its_stack_and_a_dump()
    {
        Assert.NotEqual(0, Crash("managed"));
        string log = Log();
        Assert.Contains("[FTL]", log);
        Assert.Contains("Unhandled exception on the process, the app is closing; dump ", log);
        Assert.Contains("System.InvalidOperationException: A crash test's exception", log);
        FileInfo dump = Assert.Single(new DirectoryInfo(Path.Combine(folder, "dumps")).GetFiles("hikarihopper-*.dmp"));
        Assert.True(dump.Length > 64 * 1024, $"{dump.Length} bytes");
        Assert.Contains(dump.FullName, log);
    }

    [Fact]
    public void A_native_crash_is_in_the_log_by_the_next_start_at_the_latest()
    {
        DateTime before = DateTime.UtcNow.AddSeconds(-1);
        Assert.NotEqual(0, Crash("native"));
        // Caught in the process (a Native AOT build's filter), or, where the runtime ends it first (a JIT build), read
        // from what Windows recorded when the app next starts.
        if (!Log().Contains("Native crash: exception 0xC0000005", StringComparison.Ordinal))
        {
            var waited = Stopwatch.StartNew();
            while (!CrashHistory.CrashesSince(before).Any(crash => crash.Contains("RtlMoveMemory", StringComparison.Ordinal)))
            {
                Assert.True(waited.Elapsed < TimeSpan.FromSeconds(20), "Windows to record the crash");
                Thread.Sleep(250);
            }
            Assert.Equal(2, Crash("none"));
            string log = Log();
            Assert.Contains("[ERR]", log);
            Assert.Matches(@"Sessions: The session started \d{4}-\d\d-\d\d \d\d:\d\d:\d\d \(process \d+\) crashed\. Windows recorded:", log);
            Assert.Contains("at HikariHopper.Infrastructure.CrashTest.RtlMoveMemory", log);
        }
    }

    [Fact]
    public void A_crash_event_of_this_app_reads_as_what_it_says_and_one_of_another_app_is_left_out()
    {
        const string Ns = "http://schemas.microsoft.com/win/2004/08/events/event";
        string Event(string provider, params string[] data) => $"""
            <Event xmlns="{Ns}"><System><Provider Name="{provider}"/><TimeCreated SystemTime="2026-12-04T00:09:24.0000000Z"/></System>
            <EventData>{string.Concat(data.Select(d => $"<Data>{d}</Data>"))}</EventData></Event>
            """;
        string native = CrashHistory.Describe(Event("Application Error", "HikariHopper.exe", "0.4.0.0", "6b11fecd", "nvwgf2umx.dll", "32.0.15.6094",
            "66a1b2c3", "c0000005", "00000000001a2b3c", "0xae8c"))!;
        Assert.EndsWith("Application Error: module nvwgf2umx.dll 32.0.15.6094, exception 0xc0000005, offset 0x00000000001a2b3c", native);
        Assert.StartsWith($"[{new DateTime(2026, 12, 4, 0, 9, 24, DateTimeKind.Utc).ToLocalTime():yyyy-MM-dd HH:mm:ss}]", native);
        string runtime = CrashHistory.Describe(Event(".NET Runtime",
            "Application: HikariHopper.exe\nDescription: The process was terminated due to stack overflow.\nStack:\n   at A.B()"))!;
        Assert.Contains(".NET Runtime: Application: HikariHopper.exe", runtime);
        Assert.Contains("stack overflow", runtime);
        Assert.Null(CrashHistory.Describe(Event("Application Error", "notepad.exe", "1.0", "0", "ntdll.dll", "1.0", "0", "c0000005", "0")));
    }

    [Fact]
    public void A_session_whose_process_is_gone_is_told_once_and_one_still_running_is_left_alone()
    {
        string previous = AppLog.Folder;
        Func<DateTime, IReadOnlyList<string>> crashes = CrashHistory.CrashesSince;
        AppLog.Folder = folder;
        try
        {
            Directory.CreateDirectory(CrashHistory.Folder);
            // A session long gone (no process has this id), and this process's own, as if another instance ran it.
            string gone = Path.Combine(CrashHistory.Folder, "999999.session");
            File.WriteAllText(gone, $"999999\n{new DateTime(2026, 12, 3, 23, 0, 0, DateTimeKind.Utc):O}\n");
            using Process self = Process.GetCurrentProcess();
            string running = Path.Combine(CrashHistory.Folder, "1.session");
            File.WriteAllText(running, $"{Environment.ProcessId}\n{self.StartTime.ToUniversalTime():O}\n");
            var asked = new List<DateTime>();
            CrashHistory.CrashesSince = since =>
            {
                asked.Add(since);
                return ["[2026-12-03 21:09:24] .NET Runtime: Exception Info: HikariHopper.Gpu.GpuException: The bind groups' 1000000 descriptors are all in use."];
            };
            AppLog.Start("test");
            Assert.Equal([new DateTime(2026, 12, 3, 23, 0, 0, DateTimeKind.Utc)], asked);
            Assert.False(File.Exists(gone));
            Assert.True(File.Exists(running));
            Assert.True(File.Exists(Path.Combine(CrashHistory.Folder, $"{Environment.ProcessId}.session")));
            AppLog.Stop();
            // Exited as it should: its own marker went, and the gone session was told once.
            Assert.False(File.Exists(Path.Combine(CrashHistory.Folder, $"{Environment.ProcessId}.session")));
            string file = Assert.Single(Directory.GetFiles(folder, "hikarihopper-*.log"));
            string log = File.ReadAllText(file);
            Assert.Contains("(process 999999) crashed. Windows recorded:", log);
            Assert.Contains("The bind groups' 1000000 descriptors are all in use.", log);
            Assert.DoesNotContain($"(process {Environment.ProcessId})", log);
        }
        finally
        {
            AppLog.Stop();
            CrashHistory.CrashesSince = crashes;
            AppLog.Folder = previous;
        }
    }
}
