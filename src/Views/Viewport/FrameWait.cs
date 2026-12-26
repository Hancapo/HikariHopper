using System.Diagnostics;

namespace HikariHopper.Views;

/// <summary>
/// How long a frame waits for the GPU and the screen to have room for it. Other programs can keep the GPU busy for
/// seconds: a wait that long here would stop the whole window, so a frame waits a moment, then gives the UI thread back
/// and is asked for again. What it waited, tries and all, counts as its own time: the pacer slows down for it as it does
/// for a frame that's slow to draw.
/// </summary>
internal sealed class FrameWait
{
    /// <summary>The first try's wait, in milliseconds: the GPU's time for an ordinary frame, so few are given up on.</summary>
    internal const int First = 12;

    /// <summary>With the frame rate unlocked, each later try's: there's no tick to try again at, so it asks at once.</summary>
    internal const int Again = 4;

    private long since;

    /// <summary>How long the next try waits, in milliseconds.</summary>
    public int Next(bool unlocked) => since == 0 ? First : unlocked ? Again : 0;

    /// <summary>A try that began at <paramref name="began"/> (a <see cref="Stopwatch"/> timestamp) found no room.</summary>
    public void GaveUp(long began)
    {
        if (since == 0)
            since = began;
    }

    /// <summary>A try that began at <paramref name="began"/> found room: when its frame's wait began, that try or an earlier one.</summary>
    public long Started(long began)
    {
        long first = since == 0 ? began : since;
        since = 0;
        return first;
    }

    /// <summary>The view isn't shown, so no frame is waiting.</summary>
    public void Forget() => since = 0;
}
