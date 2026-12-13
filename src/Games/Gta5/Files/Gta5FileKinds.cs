using FiveFury.Assets;
using FiveFury.Resources;

namespace HikariHopper.Games.Gta5.Files;

/// <summary>
/// What the explorer calls GTA V's files (GameModule.FileKind), by the kind FiveFury classifies a name as, and what a
/// resource on disk records in its RSC7 header (GameModule.ResourceHeader).
/// </summary>
internal static class Gta5FileKinds
{
    private static readonly Dictionary<GameFileType, string> Labels = new()
    {
        [GameFileType.Ydd] = "Drawable Dictionary",
        [GameFileType.Ydr] = "Drawable",
        [GameFileType.Yft] = "Fragment",
        [GameFileType.Ymap] = "Map Data",
        [GameFileType.Ymf] = "Map Manifest",
        [GameFileType.Ymt] = "Metadata Container",
        [GameFileType.Ytd] = "Texture Dictionary",
        [GameFileType.Ytyp] = "Archetype Definitions",
        [GameFileType.Ybn] = "Collision Bounds",
        [GameFileType.Ycd] = "Clip Dictionary",
        [GameFileType.Yed] = "Expression Dictionary",
        [GameFileType.Ypt] = "Particle Dictionary",
        [GameFileType.Ynd] = "Node Dictionary",
        [GameFileType.Ynv] = "Navigation Mesh",
        [GameFileType.Rel] = "Audio Metadata",
        [GameFileType.Ywr] = "Waypoint Recording",
        [GameFileType.Yvr] = "Vehicle Recording",
        [GameFileType.Gxt2] = "Text Table",
        [GameFileType.Gtxd] = "Texture Parent Data",
        [GameFileType.Awc] = "Audio Container",
        [GameFileType.Vehicles] = "Vehicle Definitions",
        [GameFileType.CarCols] = "Vehicle Colors",
        [GameFileType.CarModCols] = "Vehicle Mod Colors",
        [GameFileType.CarVariations] = "Vehicle Variations",
        [GameFileType.VehicleLayouts] = "Vehicle Layouts",
        [GameFileType.Peds] = "Ped Definitions",
        [GameFileType.Heightmap] = "Height Map",
        [GameFileType.Water] = "Water Data",
        [GameFileType.Cut] = "Cutscene",
        [GameFileType.Cdr] = "PS3 Drawable",
        [GameFileType.Handling] = "Vehicle Handling",
        [GameFileType.Gta5Cache] = "GTA V Cache",
        [GameFileType.ExpressionSets] = "Expression Sets",
        [GameFileType.Rpf] = "RPF Package",
    };

    /// <summary>The kind of file <paramref name="name"/> is, as the explorer lists it; null for one GTA V doesn't have.</summary>
    public static string? Of(string name) => Labels.GetValueOrDefault(GameFileTypes.Classify(name));

    /// <summary>An RSC7 header's format, version and unpacked size; null for bytes that don't start one.</summary>
    public static (string Format, int Version, long TotalSize)? Header(ReadOnlySpan<byte> start)
    {
        if (start.Length < ResourceHeader.ByteSize || BitConverter.ToUInt32(start) != ResourceHeader.Magic)
            return null;
        ResourceHeader header = ResourceHeader.Read(start);
        return ("RSC7", (int)header.Version, header.TotalSize);
    }
}
