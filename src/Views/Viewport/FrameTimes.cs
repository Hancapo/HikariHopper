namespace HikariHopper.Views;

/// <summary>
/// The times between a 3D view's last frames, newest last, for its debug overlay: the frame rate and frame time over
/// the last half second, and the last frames' times for its graph.
/// </summary>
internal sealed class FrameTimes
{
    /// <summary>How many frames the graph shows.</summary>
    public const int Graphed = 60;

    // Enough frames for half a second at any rate the views draw at (unlocked, past 1000 fps).
    private readonly double[] seconds = new double[1024];
    private int next;
    private int count;

    /// <summary>A frame drawn this long after the last.</summary>
    public void Add(double frameSeconds)
    {
        if (frameSeconds <= 0)
            return;
        seconds[next] = frameSeconds;
        next = (next + 1) % seconds.Length;
        count = Math.Min(count + 1, seconds.Length);
    }

    /// <summary>Forgets the frames: a view hidden and shown again starts afresh.</summary>
    public void Clear() => (next, count) = (0, 0);

    /// <summary>
    /// The frame rate and the average frame time, in milliseconds, over the last frames that make up
    /// <paramref name="window"/> seconds (all of them, when fewer do); none before a frame.
    /// </summary>
    public (double Fps, double Milliseconds)? Recent(double window = .5)
    {
        double total = 0;
        int frames = 0;
        for (int i = 1; i <= count && total < window; i++, frames++)
            total += seconds[(next - i + seconds.Length) % seconds.Length];
        return frames == 0 ? null : (frames / total, total / frames * 1000);
    }

    /// <summary>The last frames' times, oldest first, in milliseconds: up to <see cref="Graphed"/> of them.</summary>
    public double[] Last()
    {
        int n = Math.Min(count, Graphed);
        var last = new double[n];
        for (int i = 0; i < n; i++)
            last[i] = seconds[(next - n + i + seconds.Length) % seconds.Length] * 1000;
        return last;
    }
}
