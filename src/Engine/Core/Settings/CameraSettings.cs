namespace HikariHopper.Core;

/// <summary>
/// How the world's camera flies and looks round, the same in every tab. Saved as they change; <see cref="Changed"/>
/// tells the open worlds.
/// </summary>
public static class CameraSettings
{
    public const string SpeedKey = "camera/speed";
    public const string BoostKey = "camera/boost";
    public const string SensitivityKey = "camera/sensitivity";
    public const string FieldOfViewKey = "camera/fieldOfView";
    public const string LookAlwaysKey = "camera/lookAlways";

    /// <summary>A setting changed.</summary>
    public static event Action? Changed;

    /// <summary>How fast it flies, in metres a second: the wheel's or the slider's last.</summary>
    public static float Speed
    {
        get => Read(SpeedKey, 30, .4f, 4000);
        set => Write(SpeedKey, Speed, value, .4f, 4000);
    }

    /// <summary>How many times faster it flies with Shift.</summary>
    public static float Boost
    {
        get => Read(BoostKey, 4, 1, 100);
        set => Write(BoostKey, Boost, value, 1, 100);
    }

    /// <summary>How far it turns for the mouse's motion, in percent of the usual.</summary>
    public static float Sensitivity
    {
        get => Read(SensitivityKey, 100, 10, 1000);
        set => Write(SensitivityKey, Sensitivity, value, 10, 1000);
    }

    /// <summary>How much it takes in from top to bottom, in degrees.</summary>
    public static float FieldOfView
    {
        get => Read(FieldOfViewKey, 55, 20, 110);
        set => Write(FieldOfViewKey, FieldOfView, value, 20, 110);
    }

    /// <summary>Whether the mouse turns it with no button held; off by default.</summary>
    public static bool LookAlways
    {
        get => AppSettings.GetInt(LookAlwaysKey, 0) != 0;
        set
        {
            if (value == LookAlways)
                return;
            AppSettings.SetInt(LookAlwaysKey, value ? 1 : 0);
            Changed?.Invoke();
        }
    }

    // In thousandths, so what's read back is what the fields show.
    private static float Read(string key, float initial, float least, float most) =>
        Math.Clamp(AppSettings.GetInt(key, (int)(initial * 1000)) / 1000f, least, most);

    private static void Write(string key, float was, float value, float least, float most)
    {
        if (!float.IsFinite(value))
            return;
        int kept = (int)MathF.Round(Math.Clamp(value, least, most) * 1000);
        if (kept == (int)MathF.Round(was * 1000))
            return;
        AppSettings.SetInt(key, kept);
        Changed?.Invoke();
    }
}
