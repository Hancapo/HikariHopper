namespace HikariHopper.Core;

/// <summary>The World side's tools: what they move a placement by.</summary>
public enum WorldTool
{
    /// <summary>A click picks a placement; nothing moves.</summary>
    Select,
    Move,
    Rotate,
    Scale,
}

/// <summary>
/// The World side's toolbar, one set for every tab: whether it's shown, the tool in hand, whether its gizmo follows the
/// placement's own axes or the world's, and whether it snaps. Saved as they change; <see cref="Changed"/> tells the
/// open worlds.
/// </summary>
public static class WorldToolSettings
{
    public const string ToolbarKey = "world/toolbar";
    public const string ObjectsKey = "world/objects";
    public const string ObjectsHeightKey = "world/objectsHeight";
    public const string MapsKey = "world/maps";
    public const string PropertiesKey = "world/properties";
    public const string MapsFolderKey = "world/mapsFolder";
    public const string ToolKey = "world/tool";
    public const string LocalKey = "world/localSpace";
    public const string SnapKey = "world/snap";

    /// <summary>A setting changed; the worlds show the toolbar and the tool as they now are.</summary>
    public static event Action? Changed;

    /// <summary>Whether the toolbar is shown over the world; off by default.</summary>
    public static bool Toolbar
    {
        get => AppSettings.GetInt(ToolbarKey, 0) != 0;
        set => Set(ToolbarKey, Toolbar ? 1 : 0, value ? 1 : 0);
    }

    /// <summary>Whether the shelf of the game's objects is open under the world; off by default.</summary>
    public static bool Objects
    {
        get => AppSettings.GetInt(ObjectsKey, 0) != 0;
        set => Set(ObjectsKey, Objects ? 1 : 0, value ? 1 : 0);
    }

    /// <summary>How tall that shelf is, its margins included; two rows of objects by default.</summary>
    public static int ObjectsHeight
    {
        get => AppSettings.GetInt(ObjectsHeightKey, 328);
        set => Set(ObjectsHeightKey, ObjectsHeight, value);
    }

    /// <summary>Whether the panel of the user's maps is open beside the world; off by default.</summary>
    public static bool Maps
    {
        get => AppSettings.GetInt(MapsKey, 0) != 0;
        set => Set(MapsKey, Maps ? 1 : 0, value ? 1 : 0);
    }

    /// <summary>Whether the panel of the selected object's properties is open beside the world; until it's chosen, as the maps' is.</summary>
    public static bool Properties
    {
        get => AppSettings.GetInt(PropertiesKey, Maps ? 1 : 0) != 0;
        set => Set(PropertiesKey, Properties ? 1 : 0, value ? 1 : 0);
    }

    /// <summary>The folder the user's maps are saved to, for an edition of a game; empty until one is picked.</summary>
    public static string MapsFolder(string edition) => AppSettings.GetString($"{MapsFolderKey}/{edition}");

    /// <summary>Keeps the folder an edition's maps are saved to.</summary>
    public static void SetMapsFolder(string edition, string folder) => AppSettings.SetString($"{MapsFolderKey}/{edition}", folder);

    /// <summary>The tool in hand; Select by default, and while the toolbar is hidden.</summary>
    public static WorldTool Tool
    {
        get => AppSettings.GetInt(ToolKey, 0) is var tool && Enum.IsDefined((WorldTool)tool) ? (WorldTool)tool : WorldTool.Select;
        set => Set(ToolKey, (int)Tool, (int)value);
    }

    /// <summary>Whether the gizmo follows the placement's own axes rather than the world's; off by default.</summary>
    public static bool Local
    {
        get => AppSettings.GetInt(LocalKey, 0) != 0;
        set => Set(LocalKey, Local ? 1 : 0, value ? 1 : 0);
    }

    /// <summary>Whether the tools snap to their steps (half a metre, 15°, a tenth); off by default.</summary>
    public static bool Snap
    {
        get => AppSettings.GetInt(SnapKey, 0) != 0;
        set => Set(SnapKey, Snap ? 1 : 0, value ? 1 : 0);
    }

    // Saved and told only when it changes.
    private static void Set(string key, int was, int value)
    {
        if (was == value)
            return;
        AppSettings.SetInt(key, value);
        Changed?.Invoke();
    }
}
