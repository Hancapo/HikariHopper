using System.Numerics;
using CommonFury.Textures;
using HikariHopper.Core;
using HikariHopper.Rendering;
using Witfury.Archives;
using Witfury.Textures;

namespace HikariHopper.Games.Witness;

/// <summary>The Witness (2016), PC. The installation root contains the executables and data-pc.zip.</summary>
public sealed class WitnessGame() : GameModule(new SupportedGame(Id, "The Witness", "The Witness",
    [new(Id, "", "witness64_d3d11.exe", "gameRoots/witness", "#E9C46A")])
{
    Landmark = new("Entry yard", new Vector3(-206, -62, 14), 0, .1f),
}, "M4 1 A3 3 0 1 1 4 7 A3 3 0 1 1 4 1 Z M3 6 H5 V11.5 H11.5 V5 H9 L12.5 1 L16 5 H13.5 V13.5 H3 Z")
{
    public const string Id = "witness";

    public override string? InstallationProblem(string root, GameEditionInfo edition) =>
        File.Exists(Path.Combine(root, GameAssets.ArchiveName)) ? null : $"{GameAssets.ArchiveName} is missing";

    public override LoadedGame Load(string root, GameEditionInfo edition) => new(root, edition.Id, new WitnessKeys());

    public override ArchiveFormat Archives { get; } = new(".pkg", PackageArchiveNode.Magic, PackageArchiveNode.OpenRoot) { FileName = GameAssets.ArchiveName };

    internal override string? FileKind(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".pkg" => "Asset Package",
        ".texture" => "Texture",
        ".lightmap" => "Lightmap",
        ".mesh" => "Mesh",
        ".entities" => "World Entities",
        ".grass" => "Grass Patch",
        ".shader" => "Shader",
        ".animation" => "Animation",
        ".sound" => "Sound",
        ".variables" => "Settings",
        ".catraw" => "Bink Video",
        ".raw" when name.EndsWith(".variables.raw", StringComparison.OrdinalIgnoreCase) => "Settings",
        _ => null,
    };

    internal override Func<byte[], TextureSurface>? ImageReader(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".texture" => static data => TextureAsset.Read(data).Surface,
        ".lightmap" => static data => LightmapAsset.Read(data) is { Pixels.IsEmpty: false } map
            ? new TextureSurface(map.Width, map.Height, map.Format, 1, map.Pixels)
            : throw new InvalidDataException("This lightmap was baked without any light"),
        _ => null,
    };

    internal override ModelFormat Models { get; } = new WitnessModelFormat();

    internal override IEnumerable<MaterialFamily> CreateMaterialFamilies(ViewportRenderer renderer) =>
        WitnessMaterial.Programs.Select(program => new WitnessFamily(renderer, program));

    internal override GameLighting CreateLighting(ViewportRenderer renderer) => new WitnessLighting(renderer);

    internal override WorldIndex? BuildWorld(string root, ArchiveKeys keys, WorldDlcLevel level, Action<WorldProgress> report,
        CancellationToken cancellation) => keys is WitnessKeys ? WitnessWorldIndex.Build(root, report, cancellation) : null;
}

/// <summary>Nothing: the game's archives aren't encrypted.</summary>
internal sealed record WitnessKeys : ArchiveKeys;
