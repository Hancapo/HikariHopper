namespace HikariHopper.Core;

/// <summary>
/// The 3D views' debug overlay, one set for every viewer: whether it's shown, and which of its readouts it shows: the
/// frame rate and frame time, the GPU and CPU usage, the video memory and the camera's rotation. All off until changed,
/// as debugging is; the overlay switched on with no readout on shows the frame rate, rather than an empty panel. Saved
/// as they change; <see cref="Changed"/> tells the open viewers.
/// </summary>
public static class DebugSettings
{
    public const string OverlayKey = "debug/overlay";
    public const string FramesKey = "debug/overlayFrames";
    public const string UsageKey = "debug/overlayUsage";
    public const string MemoryKey = "debug/overlayMemory";
    public const string CameraKey = "debug/overlayCamera";

    /// <summary>A setting changed; the viewers show the overlay as it now is.</summary>
    public static event Action? Changed;

    /// <summary>Whether the overlay is shown over the 3D views; off by default. On with no readout on, the frame rate comes on.</summary>
    public static bool Overlay
    {
        get => AppSettings.GetInt(OverlayKey, 0) != 0;
        set
        {
            if (value && !Overlay && !Frames && !Usage && !Memory && !Camera)
                AppSettings.SetInt(FramesKey, 1);
            Set(OverlayKey, Overlay, value);
        }
    }

    /// <summary>Whether it shows the frame rate, the frame time and the last frames' times as a graph; off by default.</summary>
    public static bool Frames
    {
        get => AppSettings.GetInt(FramesKey, 0) != 0;
        set => Set(FramesKey, Frames, value);
    }

    /// <summary>Whether it shows how busy the app keeps the graphics card and the processor; off by default.</summary>
    public static bool Usage
    {
        get => AppSettings.GetInt(UsageKey, 0) != 0;
        set => Set(UsageKey, Usage, value);
    }

    /// <summary>Whether it shows the video memory the app holds of the card's budget; off by default.</summary>
    public static bool Memory
    {
        get => AppSettings.GetInt(MemoryKey, 0) != 0;
        set => Set(MemoryKey, Memory, value);
    }

    /// <summary>Whether it shows the camera's rotation; off by default.</summary>
    public static bool Camera
    {
        get => AppSettings.GetInt(CameraKey, 0) != 0;
        set => Set(CameraKey, Camera, value);
    }

    // Saved and told only when it changes: showing the settings writes nothing.
    private static void Set(string key, bool was, bool value)
    {
        if (was == value)
            return;
        AppSettings.SetInt(key, value ? 1 : 0);
        Changed?.Invoke();
    }
}
