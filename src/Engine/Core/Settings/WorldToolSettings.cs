namespace HikariHopper.Core;

internal enum WorldPlacementMode { Pivot, Surface, Connector }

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
    public const string KeepPlacingKey = "world/keepPlacing";
    public const string ExactFlagsKey = "world/exactFlags";
    public const string MapsKey = "world/maps";
    public const string PropertiesKey = "world/properties";
    public const string MapsFolderKey = "world/mapsFolder";
    public const string ToolKey = "world/tool";
    public const string LocalKey = "world/localSpace";
    public const string SnapKey = "world/snap";
    private const string SurfaceKey = "world/surfacePlacement";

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

    /// <summary>Whether another copy follows the pointer after placing an object from the Asset Browser.</summary>
    public static bool KeepPlacing
    {
        get => AppSettings.GetInt(KeepPlacingKey, 0) != 0;
        set => Set(KeepPlacingKey, KeepPlacing ? 1 : 0, value ? 1 : 0);
    }

    /// <summary>Whether the Inspector calls flags what the game itself does, rather than by what they do; on by default.</summary>
    public static bool ExactFlags
    {
        get => AppSettings.GetInt(ExactFlagsKey, 1) != 0;
        set => Set(ExactFlagsKey, ExactFlags ? 1 : 0, value ? 1 : 0);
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

    private const string MapGroupKey = "world/mapGroups";

    /// <summary>Whether a group of maps left out of a game's world is shown, by its id (WorldMapGroup); off by default.</summary>
    public static bool ShowsMaps(string group) => AppSettings.GetInt($"{MapGroupKey}/{group}", 0) != 0;

    public static void ShowMaps(string group, bool shown) => Set($"{MapGroupKey}/{group}", ShowsMaps(group) ? 1 : 0, shown ? 1 : 0);

    // The folders kept: enough for the mods being worked on.
    private const int MostFolders = 6;

    /// <summary>The folders the user saved maps to, for an edition of a game, the last one first; those there are.</summary>
    public static IReadOnlyList<string> MapsFolders(string edition) => [.. AppSettings.GetStringList($"{MapsFolderKey}/{edition}").Where(Directory.Exists)];

    /// <summary>A map of an edition was saved to a folder.</summary>
    public static void AddMapsFolder(string edition, string folder)
    {
        if (string.Equals(AppSettings.GetStringList($"{MapsFolderKey}/{edition}").FirstOrDefault(), folder, StringComparison.OrdinalIgnoreCase))
            return;
        AppSettings.SetStringList($"{MapsFolderKey}/{edition}",
            MapsFolders(edition).Where(other => !string.Equals(other, folder, StringComparison.OrdinalIgnoreCase)).Prepend(folder).Take(MostFolders));
    }

    private const string ProjectsKey = "world/projects";

    /// <summary>The mods' folders opened for an edition of a game, the last one first; those there are.</summary>
    public static IReadOnlyList<string> Projects(string edition) => [.. AppSettings.GetStringList($"{ProjectsKey}/{edition}").Where(Directory.Exists)];

    /// <summary>A mod's folder was opened for an edition.</summary>
    public static void AddProject(string edition, string folder) =>
        AppSettings.SetStringList($"{ProjectsKey}/{edition}",
            Projects(edition).Where(other => !string.Equals(other, folder, StringComparison.OrdinalIgnoreCase)).Prepend(folder).Take(MostFolders));

    // The tool as last read, and from where: tests keep their settings elsewhere.
    private static (string Path, WorldTool Tool)? toolRead;

    /// <summary>The tool in hand; Select by default, and while the toolbar is hidden.</summary>
    public static WorldTool Tool
    {
        get
        {
            // Asked for by every frame, which mustn't wait for the registry.
            string path = AppSettings.RegistryPath;
            if (toolRead is not { } read || read.Path != path)
                toolRead = read = (path, AppSettings.GetInt(ToolKey, 0) is var tool && Enum.IsDefined((WorldTool)tool) ? (WorldTool)tool : WorldTool.Select);
            return read.Tool;
        }
        set => Set(ToolKey, (int)Tool, (int)value);
    }

    /// <summary>Whether the gizmo follows the placement's own axes rather than the world's; off by default.</summary>
    public static bool Local
    {
        get => AppSettings.GetInt(LocalKey, 0) != 0;
        set => Set(LocalKey, Local ? 1 : 0, value ? 1 : 0);
    }

    /// <summary>Whether the tools snap to their steps; off by default.</summary>
    public static bool Snap
    {
        get => AppSettings.GetInt(SnapKey, 0) != 0;
        set => Set(SnapKey, Snap ? 1 : 0, value ? 1 : 0);
    }

    /// <summary>How an object from the Asset Browser meets the world. The first two values preserve the original switch.</summary>
    internal static WorldPlacementMode Placement
    {
        get => AppSettings.GetInt(SurfaceKey) is var mode && Enum.IsDefined((WorldPlacementMode)mode) ? (WorldPlacementMode)mode : WorldPlacementMode.Pivot;
        set => Set(SurfaceKey, (int)Placement, (int)value);
    }

    // Store thousandths so the registry, the fields and the gizmos agree, even for millimetre steps.
    internal sealed class ToolNumber(string key, int initial, int least, int most)
    {
        private int Read() => Math.Clamp(AppSettings.GetInt(key, initial), least, most);

        public (float Min, float Max) Limits => (least / 1000f, most / 1000f);

        public float Value
        {
            get => Read() / 1000f;
            set
            {
                if (float.IsFinite(value))
                    Set(key, Read(), (int)MathF.Round(Math.Clamp(value * 1000, least, most)));
            }
        }
    }

    internal static readonly ToolNumber MoveStep = new("world/moveStep", 500, 1, 1_000_000);
    internal static readonly ToolNumber RotateStep = new("world/rotateStep", 15_000, 1, 180_000);
    internal static readonly ToolNumber ScaleStep = new("world/scaleStep", 100, 1, 100_000);
    internal static readonly ToolNumber SurfaceOffset = new("world/surfaceOffset", 0, -1_000_000, 1_000_000);

    internal static float? SnapStep(WorldTool tool) => !Snap ? null : tool switch
    {
        WorldTool.Move => MoveStep.Value,
        WorldTool.Rotate => RotateStep.Value,
        WorldTool.Scale => ScaleStep.Value,
        _ => null,
    };

    // Saved and told only when it changes.
    private static void Set(string key, int was, int value)
    {
        if (was == value)
            return;
        AppSettings.SetInt(key, value);
        toolRead = null;
        Changed?.Invoke();
    }
}
