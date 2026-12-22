using System.Numerics;
using CommonFury.Textures;
using DogsFury.Textures;
using HikariHopper.Core;
using HikariHopper.Rendering;

namespace HikariHopper.Games.WatchDogs;

/// <summary>Watch Dogs (2014), PC. The installation root contains bin and data_win64.</summary>
public sealed class WatchDogsGame() : GameModule(new SupportedGame(Id, "Watch Dogs", "Watch Dogs",
    [new(Id, "", @"bin\Watch_Dogs.exe", "gameRoots/watchdogs", "#A9D3E0")])
{
    Landmark = new("Downtown", new Vector3(-902, -1300, 103), -MathF.PI / 2, .15f),
}, "M0.4 2 H4.9 V3.5 H4.1 L5.7 10.6 L7.4 5.2 L6.9 3.5 H6.2 V2 H9.8 V3.5 H9.1 L8.6 5.2 L10.3 10.6 L11.9 3.5 H11.1 V2 H15.6 V3.5 H14.7 L11.4 14.8 H9.4 L8 10.2 L6.6 14.8 H4.6 L1.3 3.5 H0.4 Z")
{
    public const string Id = "watchdogs";

    public override LoadedGame Load(string root, GameEditionInfo edition) => new(root, edition.Id, WatchDogsKeys.Default);

    public override ArchiveFormat Archives { get; } = new(".fat", FatArchiveNode.Magic, FatArchiveNode.OpenRoot);

    internal override string? FileKind(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".fat" => "FAT Package",
        ".xbt" => "XBT Texture",
        ".xbg" => "XBG Model",
        ".xbgmip" => "XBG Model Levels",
        ".bin" when name.EndsWith(".material.bin", StringComparison.OrdinalIgnoreCase) => "Material",
        ".bin" when name.EndsWith(".move.bin", StringComparison.OrdinalIgnoreCase) => "Animation Blend Tree",
        ".fcb" => "Binary Object",
        ".embed" when name.EndsWith(".fcb.embed", StringComparison.OrdinalIgnoreCase) => "Embedded Binary Object",
        ".cbatch" => "Batch",
        ".rtx" => "RealTree Model",
        ".lgfx" or ".hgfx" => "Road Geometry",
        ".sdhr" or ".sdlr" or ".sdat" => "Terrain Sector",
        ".pnm" => "Navigation Mesh",
        ".lib" => "Object Library",
        ".mab" => "Animation",
        ".mab_stream" => "Animation Stream",
        ".dpax" or ".dpax_stream" => "Facial Animation",
        ".skeleton" => "Skeleton",
        ".spk" => "Sound Pack",
        ".sbao" => "Sound Object",
        ".bik" => "Bink Video",
        ".pso" => "Pixel Shader",
        ".vso" => "Vertex Shader",
        ".cso" => "Compute Shader",
        ".gso" => "Geometry Shader",
        ".hkx" => "Havok Data",
        ".lua" => "Lua Script",
        ".loc" => "Localisation",
        _ => null,
    };

    internal override Func<byte[], TextureSurface>? ImageReader(string name) =>
        name.EndsWith(".xbt", StringComparison.OrdinalIgnoreCase) ? static data => DdsCodec.Read(XbtFile.Read(data).Dds) : null;

    internal override ModelFormat Models { get; } = new WatchDogsModelFormat();

    internal override IEnumerable<MaterialFamily> CreateMaterialFamilies(ViewportRenderer renderer)
    {
        foreach (string type in WatchDogsMaterial.Types.Append("plain").Append("terrain"))
        {
            yield return new WatchDogsFamily(renderer, type, type is "WindowLight" or "Dots");
            if (type is "Unlit" or "NeonSign" or "VehicleLightHalo")
                yield return new WatchDogsFamily(renderer, type, additive: true);
        }
    }

    internal override GameLighting CreateLighting(ViewportRenderer renderer) => new WatchDogsLighting(renderer);

    internal override WorldIndex? BuildWorld(string root, ArchiveKeys keys, WorldDlcLevel level, Action<WorldProgress> report,
        CancellationToken cancellation) => keys is WatchDogsKeys own ? WatchDogsWorldIndex.Build(root, own, report, cancellation) : null;
}

internal sealed record WatchDogsKeys(WatchDogsNames Names) : ArchiveKeys
{
    internal static WatchDogsKeys Default => new(WatchDogsNames.Default);
}
