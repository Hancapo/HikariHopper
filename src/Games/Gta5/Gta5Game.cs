using System.Numerics;
using System.Runtime.Versioning;
using FiveFury;
using FiveFury.Drawables;
using HikariHopper.Core;
using HikariHopper.Rendering;
using HikariHopper.Textures;
using HikariHopper.Games.Gta5.Files;
using HikariHopper.Games.Gta5.Rendering;
using HikariHopper.Games.Gta5.Rendering.Families;
using HikariHopper.Games.Gta5.Textures;
using HikariHopper.Games.Gta5.World;

namespace HikariHopper.Games.Gta5;

/// <summary>
/// Grand Theft Auto V, in its two editions: Enhanced and Legacy, whose archives FiveFury reads with keys taken from the
/// installed executable.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class Gta5Game : GameModule
{
    internal override IEnumerable<string> ShaderIdentifiers
    {
        get
        {
            foreach (ShaderCatalog catalog in new[] { ShaderCatalog.Legacy, ShaderCatalog.Enhanced })
            foreach (ShaderDefinition shader in catalog.Shaders)
            {
                yield return shader.Name;
                foreach (string file in shader.Files.Keys)
                {
                    yield return file;
                    yield return Path.GetFileNameWithoutExtension(file);
                }
                foreach (var parameter in shader.Parameters)
                {
                    yield return parameter.Name;
                    if (parameter.LegacyName is { } alias)
                        yield return alias;
                }
            }
        }
    }

    /// <summary>The game's id.</summary>
    public const string Id = "gta5";

    /// <summary>The Enhanced edition's id (GTA5_Enhanced.exe).</summary>
    public const string Enhanced = "enhanced";

    /// <summary>The Legacy edition's id (GTA5.exe).</summary>
    public const string Legacy = "legacy";

    /// <summary>Where the Enhanced edition's folder is kept in the settings.</summary>
    public const string EnhancedRootKey = "gameRoots/enhanced";

    /// <summary>Where the Legacy edition's folder is kept in the settings.</summary>
    public const string LegacyRootKey = "gameRoots/legacy";

    // A 16-unit V with serifs on both arms.
    private const string V = "M0.8 2 H7.4 V3.5 H6.3 L8.7 10.4 L11.3 3.5 H10.2 V2 H15.2 V3.5 H14.1 L9.4 14.8 H7.1 L2.2 3.5 H0.8 Z";

    // Its editions in the order an installation is recognised: a folder with both executables is Enhanced. The V is
    // green for Enhanced (the theme's selection green) and sand for Legacy: as light as the green, so neither reads as
    // off, and paler than the warning amber.
    public Gta5Game()
        : base(new SupportedGame(Id, "Grand Theft Auto V", "GTA V",
        [
            new(Enhanced, "Enhanced", "GTA5_Enhanced.exe", EnhancedRootKey, "#D1F0AA"),
            new(Legacy, "Legacy", "GTA5.exe", LegacyRootKey, "#E3CC9F"),
        ])
        {
            // Legion Square, from its south side, looking north across it.
            Landmark = new("Legion Square", new Vector3(195, -1030, 62), -MathF.PI / 2, .2f),
        }, V)
    {
    }

    /// <summary>The edition FiveFury reads an installation of <paramref name="edition"/> as.</summary>
    public static GameTarget TargetOf(string edition) => edition == Enhanced ? GameTarget.Enhanced : GameTarget.Legacy;

    /// <summary>The edition id of FiveFury's <paramref name="target"/>.</summary>
    public static string EditionOf(GameTarget target) => target == GameTarget.Enhanced ? Enhanced : Legacy;

    public override LoadedGame Load(string root, GameEditionInfo edition) =>
        LoadedGame.Gta5(root, TargetOf(edition.Id), GameKeys.Load(Path.Combine(root, edition.Executable)));

    // Where the game keeps models' textures beyond the models themselves (GameTextures): from the cache in a moment, or,
    // when its archives changed, from the whole game. Which dictionaries hold which textures is read meanwhile without
    // holding the game up. Tables that can't be made leave its models without them.
    public override void ReadWhileLoading(LoadedGame game, Action indexing)
    {
        _ = GameTextureDirectory.ForGame(game).Load();
        try
        {
            GameTextures.ForGame(game).Load(indexing).Wait();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
        }
    }

    public override void ReadOnceOpen(LoadedGame game)
    {
        // Read while the game loaded, unless it was opened without the loading screen; then now, so the 3D viewer has
        // them when a model opens.
        _ = GameTextures.ForGame(game).Load();
        _ = GameTextureDirectory.ForGame(game).Load();
        // The light: the game's own timecycle and visualsettings.dat, a moment to read; one that can't be read keeps the
        // one in use.
        _ = Task.Run(() =>
        {
            if (GameTimecycle.ForGame(game) is { } timecycle)
                Rendering.GtaTimecycle.Use(timecycle);
            VisualSettings? visuals = GtaVisualSettings.Read(game);
            if (visuals is not null)
                Rendering.GtaTimecycle.UseVisuals(visuals);
            // When its night emissives are on, from its visualsettings.dat; one that can't be read, the code's defaults.
            Rendering.GtaTimecycle.UseNightEmissives(visuals);
        });
    }

    // Its texture tables hold the game's RPFs open while they're made, and are made again when one changes (GameTextures).
    public override void ReleaseArchive(string path) => GameTextures.WaitForArchiveReaders(path);

    public override void FileChanged(string path) => GameTextures.Changed(path);

    internal override ModelGameInputs ModelInputs(LoadedGame game, string modelName, string? gamePath) =>
        GtaModelInputs.For(game, modelName, gamePath);

    internal override bool IsAnimation(string name) => name.EndsWith(".ycd", StringComparison.OrdinalIgnoreCase);

    internal override Task<HikariHopper.Rendering.Animation.AnimationContents> ReadAnimations(LoadedGame? game, byte[] data, IReadOnlyList<string> beside) =>
        Rendering.GtaAnimation.Contents(game, data, beside);

    // Written by FiveFury for the installation's edition, whose layouts differ.
    public override Func<LoadedGame, byte[]> NewTextureDictionary => static game => new FiveFury.Ytd.Ytd(game.Target).Write(allowEmpty: true);

    public override HikariHopper.Textures.TextureDictionaryFormat TextureDictionaries => Textures.YtdFormat.Instance;

    internal override HikariHopper.Rendering.ModelFormat Models => Rendering.GtaModelFormat.Instance;

    // Its world's fog, water and lights' projected textures (Rendering/GtaLighting.cs).
    internal override HikariHopper.Rendering.GameLighting CreateLighting(HikariHopper.Rendering.ViewportRenderer renderer) => new Rendering.GtaLighting(renderer);

    // Its world's surfaces (Rendering/Families): grass, fur, water, terrain, cables and vertex-lit glass before the rest.
    internal override IEnumerable<HikariHopper.Rendering.MaterialFamily> CreateMaterialFamilies(HikariHopper.Rendering.ViewportRenderer renderer) =>
    [
        new GtaGrassFamily(renderer), new GtaFurFamily(renderer), new GtaWaterFamily(renderer), new GtaTerrainFamily(renderer),
        new GtaCableFamily(renderer), new GtaGlassPvFamily(renderer), new GtaSurfaceFamily(renderer),
    ];

    // Its world has its sky behind it, and its fog over it.
    internal override WorldIndex? BuildWorld(string root, ArchiveKeys keys, WorldDlcLevel level, Action<WorldProgress> report,
        CancellationToken cancellation) => keys is Rpf7Keys gta ? GtaWorldIndex.Build(root, gta, level, report, cancellation) : null;

    internal override MapFormat MapFormat(GameEditionInfo edition) => new GtaMapFormat(TargetOf(edition.Id));

    internal override void PrepareWorld(HikariHopper.Rendering.ViewportRenderer renderer) => Rendering.GtaWorldPasses.PrepareFor(renderer);

    internal override string? FileKind(string name) => Gta5FileKinds.Of(name);

    // A resource on disk: its RSC7 header.
    internal override (string Format, int Version, long TotalSize)? ResourceHeader(ReadOnlySpan<byte> start) => Gta5FileKinds.Header(start);

    // RPF7, read and written through FiveFury; an archive opened without GTA V's keys gets any installation's that are
    // cached, which is all an encrypted one needs.
    public override ArchiveFormat Archives { get; } =
        new(".rpf", FiveFury.Rpf.RpfArchive.Magic, (path, keys) => Rpf7ArchiveNode.OpenRoot(path, keys as Rpf7Keys ?? Rpf7Keys.Default()), Rpf7Writer.Instance);
}
