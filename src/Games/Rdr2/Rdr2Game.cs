using System.Numerics;
using System.Runtime.Versioning;
using HikariHopper.Core;
using HikariHopper.Rendering;
using HikariHopper.Textures;
using HikariHopper.Games.Rdr2.Files;
using HikariHopper.Games.Rdr2.Rendering;
using HikariHopper.Games.Rdr2.Rendering.Families;
using HikariHopper.Games.Rdr2.Textures;
using HikariHopper.Games.Rdr2.World;

namespace HikariHopper.Games.Rdr2;

/// <summary>
/// Red Dead Redemption 2, in one edition, whose archives RedFury reads with the key tables HikariHopper ships: those
/// open one build of the game (<see cref="SupportedBuild"/>).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class Rdr2Game : GameModule
{
    internal override IEnumerable<string> ShaderIdentifiers => Rdr2Material.ShaderIdentifiers;

    /// <summary>The game's id.</summary>
    public const string Id = "rdr2";

    /// <summary>Its one edition's id (RDR2.exe).</summary>
    public const string Edition = "rdr2";

    /// <summary>Where its folder is kept in the settings.</summary>
    public const string RootKey = "gameRoots/rdr2";

    /// <summary>The build of the game the shipped key tables open (<see cref="Rdr2Keys"/>).</summary>
    public static readonly Version SupportedBuild = new(1, 0, 1491, 50);

    // A 16-unit II: two stems under a serif bar along the top and along the foot, as wide as GTA V's V.
    private const string II = "F1 M1.2 2 H14.8 V3.5 H11.9 V13.3 H14.8 V14.8 H1.2 V13.3 H4.1 V3.5 H1.2 Z M6.5 3.5 V13.3 H9.5 V3.5 Z";

    // One edition, so it has no name of its own; its start page row is named Standard. Its II is rust,
    // as light as GTA V's marks.
    public Rdr2Game()
        : base(new SupportedGame(Id, "Red Dead Redemption 2", "RDR2",
        [
            new(Edition, "", "RDR2.exe", RootKey, "#F2A792"),
        ])
        {
            // Valentine's main street, from its south end, looking up it.
            Landmark = new("Valentine", new Vector3(-300, 740, 132), -MathF.PI / 2, .18f),
        }, II)
    {
    }

    /// <summary>A build of the game the shipped keys don't open.</summary>
    public override string? InstallationProblem(string root, GameEditionInfo edition)
    {
        string executable = Path.Combine(root, edition.Executable);
        Version? build = null;
        try
        {
            var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(executable);
            build = new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart, info.FilePrivatePart);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
        }
        if (build == SupportedBuild)
            return null;
        string found = build is null || build == new Version(0, 0, 0, 0) ? "of an unknown version" : build.ToString();
        return $"{edition.Executable} {found} found · HikariHopper opens {SupportedBuild}";
    }

    // The shipped tables open one build of the game: another can't be read, so it says so.
    public override LoadedGame Load(string root, GameEditionInfo edition) =>
        InstallationProblem(root, edition) is { } problem
            ? throw new ArgumentException(problem)
            : new LoadedGame(root, edition.Id, Rdr2Keys.Bundled);

    // Where its models' textures are, a few seconds from nothing, a moment from the cache.
    public override void ReadOnceOpen(LoadedGame game)
    {
        if (game.Keys is Rdr2Keys keys)
            _ = Rdr2TextureIndex.ForGame(game.Root, keys.Crypto).Load();
    }

    internal override ModelGameInputs ModelInputs(LoadedGame game, string modelName, string? gamePath) =>
        Rdr2ModelInputs.For(game, modelName);

    internal override bool IsAnimation(string name) => name.EndsWith(".ycd", StringComparison.OrdinalIgnoreCase);

    internal override Task<HikariHopper.Rendering.Animation.AnimationContents> ReadAnimations(LoadedGame? game, byte[] data, IReadOnlyList<string> beside) =>
        Task.Run(() => Rendering.Rdr2Animation.Contents(data, beside));

    public override HikariHopper.Textures.TextureDictionaryFormat TextureDictionaries => Textures.Rdr2TextureFormat.Instance;

    internal override HikariHopper.Rendering.ModelFormat Models => Rendering.Rdr2ModelFormat.Instance;

    // Its world's colour grading and exposure meter (Rendering/Rdr2Lighting.cs).
    internal override HikariHopper.Rendering.GameLighting CreateLighting(HikariHopper.Rendering.ViewportRenderer renderer) => new Rendering.Rdr2Lighting(renderer);

    // Its world's surfaces (Rendering/Families): water and grass before the rest.
    internal override WorldIndex? BuildWorld(string root, ArchiveKeys keys, WorldDlcLevel level, Action<WorldProgress> report,
        CancellationToken cancellation) => keys is Rdr2Keys rdr2 ? Rdr2WorldIndex.Build(root, rdr2.Crypto, report, cancellation) : null;

    internal override IEnumerable<HikariHopper.Rendering.MaterialFamily> CreateMaterialFamilies(HikariHopper.Rendering.ViewportRenderer renderer) =>
        [new Rdr2WaterFamily(renderer), new Rdr2GrassFamily(renderer), new Rdr2SurfaceFamily(renderer)];

    // A resource on disk: its RSC8 header, the version and unpacked size from its flags.
    internal override (string Format, int Version, long TotalSize)? ResourceHeader(ReadOnlySpan<byte> start)
    {
        if (start.Length < 16 || BitConverter.ToUInt32(start) != RedFury.Resources.Rsc8Header.Magic)
            return null;
        RedFury.Resources.Rsc8Header header = RedFury.Resources.Rsc8Header.Read(start);
        return ("RSC8", header.ResourceVersion, (long)header.LogicalSize);
    }

    // RPF8, read and written through RedFury, with the tables HikariHopper ships when it isn't given the game's.
    public override ArchiveFormat Archives { get; } = new(".rpf", Rpf8ArchiveNode.Magic, Rpf8ArchiveNode.OpenRoot, Rpf8Writer.Instance);
}
