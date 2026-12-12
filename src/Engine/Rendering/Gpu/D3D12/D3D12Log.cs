using System.Text;

namespace HikariHopper.Gpu;

/// <summary>
/// What Direct3D 12 said, written down for after the fact: its debug layer's messages as they come (with
/// HIKARI_D3D12_DEBUG=1), and every list it refused or device it removed, with what was recorded last. One file,
/// gpu.log in the app's logs folder (%LOCALAPPDATA%\HikariHopper\logs), started again past 4 MB.
/// </summary>
internal static class D3D12Log
{
    private const long MaxBytes = 4 << 20;
    private static readonly Lock Gate = new();

    /// <summary>Where it's written; null keeps it from being written (tests set it to their own).</summary>
    internal static string? Path { get; set; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HikariHopper", "logs", "gpu.log");

    /// <summary>A line (or lines), stamped with the time; a log that can't be written is left be.</summary>
    internal static void Write(string text)
    {
        if (Path is not { } path)
            return;
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
                if (File.Exists(path) && new FileInfo(path).Length > MaxBytes)
                    File.Move(path, path + ".old", overwrite: true);
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {text}{Environment.NewLine}", Encoding.UTF8);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
