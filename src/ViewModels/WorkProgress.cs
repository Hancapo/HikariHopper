namespace HikariHopper.ViewModels;

/// <summary>
/// How far a long task has got, as the loading overlay shows it: on item <paramref name="Done"/> of
/// <paramref name="Total"/> (none for a task of one step, which shows no bar), and <paramref name="Bytes"/> of the
/// <paramref name="BytesTotal"/> it expects to copy or write when it counts them, with about how long that has
/// <paramref name="Left"/>; on <paramref name="Current"/> now, under a <paramref name="Title"/> in small capitals; and
/// whether it can stop.
/// </summary>
public sealed record WorkProgress(string Title, int Done, int Total, string Current, bool Cancellable, long Bytes = 0, long BytesTotal = 0,
    TimeSpan? Left = null)
{
    /// <summary>The share done, 0 to 1: of the bytes when it counts them, else of the items; none for a task of one step.</summary>
    public double? Fraction => BytesTotal > 0 ? Math.Clamp((double)Bytes / BytesTotal, 0, 1) : Total > 0 ? (double)Done / Total : null;

    /// <summary>
    /// What the bar says: how much is copied of all of it ("1.24 / 2.00 GB"), or which item it is on, of how many
    /// ("3/12"); none for a task of one step.
    /// </summary>
    public string? Count => BytesTotal > 0 ? Sizes(Math.Min(Bytes, BytesTotal), BytesTotal)
        : Total <= 0 ? null : $"{Math.Min(Done + 1, Total)}/{Total}";

    /// <summary>
    /// What is under the title: the item in hand; while bytes are counted, which file of how many when there are
    /// several, and about how long is left once that can be told ("big.bin  ·  2 of 5 files  ·  about 9 s left").
    /// </summary>
    public string Detail
    {
        get
        {
            var parts = new List<string> { Current };
            if (BytesTotal > 0 && Total > 1)
                parts.Add($"{Math.Min(Done + 1, Total)} of {Total} files");
            if (Left is { } left)
                parts.Add($"about {Words(left)} left");
            return string.Join("  ·  ", parts.Where(part => part.Length > 0));
        }
    }

    /// <summary>Two sizes in the larger's unit: "1.24 / 2.00 GB", "412 / 820 MB", "96 / 300 KB".</summary>
    internal static string Sizes(long done, long total)
    {
        (double unit, string name, string format) = total switch
        {
            >= 1L << 30 => (1L << 30, "GB", "0.00"),
            >= 100L << 20 => (1L << 20, "MB", "0"),
            >= 1L << 20 => (1L << 20, "MB", "0.0"),
            _ => (1L << 10, "KB", "0"),
        };
        string Of(long value) => (value / unit).ToString(format, System.Globalization.CultureInfo.InvariantCulture);
        return $"{Of(done)} / {Of(total)} {name}";
    }

    /// <summary>A time left in words, rounded up: "9 s", "4 min", "1 h 20 min".</summary>
    internal static string Words(TimeSpan left)
    {
        if (left.TotalSeconds < 60)
            return $"{Math.Max(1, (int)Math.Ceiling(left.TotalSeconds))} s";
        int minutes = (int)Math.Ceiling(left.TotalMinutes);
        return minutes < 60 ? $"{minutes} min" : $"{minutes / 60} h {minutes % 60} min";
    }
}
