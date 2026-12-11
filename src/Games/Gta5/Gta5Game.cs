using System.Numerics;
using System.Runtime.Versioning;
using FiveFury;
using HikariHopper.Core;

namespace HikariHopper.Games.Gta5;

/// <summary>
/// Grand Theft Auto V, in its two editions: Enhanced and Legacy, whose archives FiveFury reads with keys taken from the
/// installed executable.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class Gta5Game : GameModule
{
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

    // RPF7, read and written through FiveFury; an archive opened without GTA V's keys gets any installation's that are
    // cached, which is all an encrypted one needs.
    public override ArchiveFormat Archives { get; } =
        new(FiveFury.Rpf.RpfArchive.Magic, (path, keys) => Rpf7ArchiveNode.OpenRoot(path, keys as Rpf7Keys ?? Rpf7Keys.Default()), Rpf7Writer.Instance);
}
