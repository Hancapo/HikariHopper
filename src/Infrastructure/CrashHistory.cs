using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using Serilog;

namespace HikariHopper.Infrastructure;

/// <summary>
/// What became of the last sessions, written to the log as the app starts. Each session leaves a marker in the log
/// folder's sessions while it runs, which a clean exit takes away; a marker whose process is gone is a session that
/// died, whatever took it: a crash no handler in the process could catch (a stack overflow, a fast fail), the process
/// ended from Task Manager, power lost. For it, what Windows recorded of HikariHopper crashing since it started: the
/// .NET runtime's account of the exception that ended it, with its stack (Event Log, ".NET Runtime" 1026), and the
/// faulting module, exception code and offset (Event Log, "Application Error" 1000).
/// </summary>
internal static partial class CrashHistory
{
    private static string? marker;

    /// <summary>Where the sessions' markers are.</summary>
    public static string Folder => Path.Combine(AppLog.Folder, "sessions");

    /// <summary>What Windows recorded of HikariHopper crashing since a time (UTC); tests replace it.</summary>
    internal static Func<DateTime, IReadOnlyList<string>> CrashesSince { get; set; } = EventLogCrashes;

    /// <summary>
    /// Writes to <paramref name="log"/> what became of the sessions that died since they last ran, then marks this one
    /// as running.
    /// </summary>
    public static void Begin(ILogger log)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            foreach (string file in Directory.GetFiles(Folder, "*.session"))
            {
                if (!TryRead(file, out int pid, out DateTime started) || Running(pid, started))
                    continue;
                IReadOnlyList<string> crashes = CrashesSince(started);
                if (crashes.Count == 0)
                    log.Warning("The session started {Started} (process {Pid}) ended without exiting, and Windows recorded no crash: it was ended "
                        + "from outside (Task Manager, a restart, power) or hung", Local(started), pid);
                else
                    log.Error("The session started {Started} (process {Pid}) crashed. Windows recorded:{NewLine}{Crashes}", Local(started), pid,
                        Environment.NewLine, string.Join(Environment.NewLine + Environment.NewLine, crashes));
                File.Delete(file);
            }
            marker = Path.Combine(Folder, $"{Environment.ProcessId}.session");
            File.WriteAllText(marker, $"{Environment.ProcessId}\n{Process.GetCurrentProcess().StartTime.ToUniversalTime():O}\n");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            log.Warning(error, "Couldn't look at the last sessions");
        }
    }

    /// <summary>This session exited as it should: its marker goes.</summary>
    public static void End()
    {
        try
        {
            if (marker is not null)
                File.Delete(marker);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }
        marker = null;
    }

    private static string Local(DateTime utc) => utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private static bool TryRead(string file, out int pid, out DateTime started)
    {
        string[] lines = File.ReadAllLines(file);
        pid = 0;
        started = default;
        return lines.Length >= 2 && int.TryParse(lines[0], out pid)
            && DateTime.TryParse(lines[1], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out started);
    }

    // Whether the session's process is still running: one with its id that started when it did (an id comes back).
    private static bool Running(int pid, DateTime started)
    {
        try
        {
            using Process process = Process.GetProcessById(pid);
            return Math.Abs((process.StartTime.ToUniversalTime() - started).TotalSeconds) < 2;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    // The Application log's crash events for HikariHopper since the time, oldest first.
    private static IReadOnlyList<string> EventLogCrashes(DateTime sinceUtc)
    {
        string query = "*[System[(Provider[@Name='.NET Runtime'] and EventID=1026) or (Provider[@Name='Application Error'] and EventID=1000)]"
            + $"[TimeCreated[@SystemTime>='{sinceUtc:yyyy-MM-ddTHH:mm:ss.fffZ}']]]";
        var found = new List<string>();
        nint results = EvtQuery(0, "Application", query, 0x1 | 0x100 /* channel path, oldest first */);
        if (results == 0)
            return found;
        try
        {
            var events = new nint[16];
            while (EvtNext(results, (uint)events.Length, events, 1000, 0, out uint returned) && returned > 0)
                for (int i = 0; i < returned; i++)
                {
                    try
                    {
                        if (Render(events[i]) is { } xml && Describe(xml) is { } crash)
                            found.Add(crash);
                    }
                    finally
                    {
                        EvtClose(events[i]);
                    }
                }
        }
        finally
        {
            EvtClose(results);
        }
        return found;
    }

    private static unsafe string? Render(nint handle)
    {
        EvtRender(0, handle, 1 /* event XML */, 0, null, out uint used, out _);
        if (used == 0)
            return null;
        char[] buffer = new char[used / 2 + 1];
        fixed (char* text = buffer)
            return EvtRender(0, handle, 1, (uint)(buffer.Length * 2), text, out used, out _) ? new string(text, 0, (int)(used / 2)).TrimEnd('\0') : null;
    }

    /// <summary>
    /// A crash event of HikariHopper (an event's XML) as the log tells it: when, who recorded it, and what it says; none
    /// for an event about another app.
    /// </summary>
    internal static string? Describe(string xml)
    {
        XElement root = XElement.Parse(xml);
        XNamespace ns = root.Name.Namespace;
        XElement? system = root.Element(ns + "System");
        string provider = system?.Element(ns + "Provider")?.Attribute("Name")?.Value ?? "?";
        string when = system?.Element(ns + "TimeCreated")?.Attribute("SystemTime")?.Value is { } time
            && DateTime.TryParse(time, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime at)
            ? at.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) : "?";
        string[] data = [.. root.Element(ns + "EventData")?.Elements(ns + "Data").Select(d => d.Value) ?? []];
        if (!data.Any(d => d.Contains("HikariHopper", StringComparison.OrdinalIgnoreCase)))
            return null;
        // "Application Error": the app, its version and stamp, the module, its version and stamp, the code, the offset.
        string text = provider == "Application Error" && data.Length >= 8
            ? $"module {data[3]} {data[4]}, exception 0x{data[6]}, offset 0x{data[7]}"
            : string.Join(Environment.NewLine, data).Trim();
        return $"[{when}] {provider}: {text}";
    }

    [LibraryImport("wevtapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint EvtQuery(nint session, string path, string query, uint flags);

    [LibraryImport("wevtapi.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EvtNext(nint results, uint size, [Out] nint[] events, uint timeout, uint flags, out uint returned);

    [LibraryImport("wevtapi.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool EvtRender(nint context, nint fragment, uint flags, uint bufferBytes, char* buffer, out uint used, out uint properties);

    [LibraryImport("wevtapi.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EvtClose(nint handle);
}
