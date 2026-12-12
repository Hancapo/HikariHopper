using HikariHopper.Core;
using HikariHopper.Games.Gta5;

namespace HikariHopper.Tests;

public sealed class GameCatalogTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "hh-catalog-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(root))
            Directory.Delete(root, recursive: true);
    }

    // An installation of an edition: a folder named as Steam names it, with that edition's executable.
    private string Install(string folder, string edition)
    {
        string path = Path.Combine(root, folder);
        Directory.CreateDirectory(path);
        File.WriteAllBytes(Path.Combine(path, GameSettings.GameExecutable(edition)), []);
        return path;
    }

    [Fact]
    public void Each_editions_facts_come_from_the_catalog()
    {
        GameEditionInfo legacy = GameCatalog.Edition(Gta5Game.Legacy)!;
        Assert.Equal(Gta5Game.Id, legacy.Game.Id);
        Assert.Equal("GTA V Legacy", legacy.ShortName);
        Assert.Equal("Grand Theft Auto V Legacy", legacy.FullName);
        Assert.Equal("Select GTA V Enhanced Installation", GameSettings.BrowseTitle(Gta5Game.Enhanced));
        Assert.Equal("GTA5.exe", GameSettings.GameExecutable(Gta5Game.Legacy));
        Assert.Equal(Gta5Game.EnhancedRootKey, GameSettings.GameRootKey(Gta5Game.Enhanced));
        Assert.Equal([Gta5Game.Enhanced, Gta5Game.Legacy], legacy.Game.Editions.Select(edition => edition.Id));
        Assert.Null(GameCatalog.Edition(""));

        // A folder is the first edition whose executable it holds: with both, Enhanced.
        string both = Install("Grand Theft Auto V", Gta5Game.Legacy);
        Assert.Equal(Gta5Game.Legacy, GameSettings.GameEditionForPath(both));
        File.WriteAllBytes(Path.Combine(both, "GTA5_Enhanced.exe"), []);
        Assert.Equal(Gta5Game.Enhanced, GameSettings.GameEditionForPath(both));
        Assert.Equal("", GameSettings.GameEditionForPath(root));
    }

    [Fact]
    public void A_loaded_game_reaches_its_games_module()
    {
        // What it reads as it loads and once open is its module's (GameModule.ReadWhileLoading, ReadOnceOpen).
        Assert.IsType<Gta5Game>(LoadedGame.Gta5(root, FiveFury.GameTarget.Enhanced, new FiveFury.Cryptography.GameCrypto(new byte[32])).Module);
        Assert.IsType<Games.Rdr2.Rdr2Game>(new LoadedGame(root, Games.Rdr2.Rdr2Game.Edition, Rdr2Keys.Bundled).Module);
        Assert.Null(new LoadedGame(root, "", Rdr2Keys.Bundled).Module);
    }

    [Fact]
    public async Task Each_game_gives_the_3D_viewer_what_it_has_for_a_model()
    {
        // A collision of each game, from an installation with no archives (GameModule.ModelInputs): GTA V gives its sky,
        // its own when there's no time.xml; Red Dead Redemption 2 its collision materials, none without its archives.
        Directory.CreateDirectory(root);
        LoadedGame gta = LoadedGame.Gta5(root, FiveFury.GameTarget.Enhanced, new FiveFury.Cryptography.GameCrypto(new byte[32]));
        ModelGameInputs gtaCollision = gta.Module!.ModelInputs(gta, "bench.ybn", "x64a.rpf/props/bench.ybn");
        Assert.Equal(Rendering.SkyPath.Game, await gtaCollision.Sky!);
        Assert.Null(gtaCollision.CollisionMaterials);
        Assert.Null(gtaCollision.Dictionaries);
        Assert.Null(gtaCollision.Holding);
        Assert.Null(Assert.IsType<GtaModelGameInputs>(gtaCollision).Paints);

        LoadedGame rdr2 = new(root, Games.Rdr2.Rdr2Game.Edition, Rdr2Keys.Bundled);
        ModelGameInputs rdr2Collision = rdr2.Module!.ModelInputs(rdr2, "bench.ybn", null);
        Assert.Null(await rdr2Collision.CollisionMaterials!);
        Assert.Null(rdr2Collision.Sky);
        Assert.Null(rdr2Collision.Dictionaries);
        Assert.Null(rdr2Collision.Holding);
        Assert.IsNotType<GtaModelGameInputs>(rdr2Collision);
    }

    [Fact]
    public void A_recent_installation_is_named_for_its_edition_as_a_configured_one_is()
    {
        string enhanced = Install("Grand Theft Auto V Enhanced", Gta5Game.Enhanced);
        string legacy = Install("Grand Theft Auto V", Gta5Game.Legacy);

        // Enhanced set up in Settings, Legacy only opened before.
        var (_, entries) = GameCatalog.Launcher(
            edition => edition == Gta5Game.Enhanced ? enhanced : "", [legacy]).Single(group => group.Game.Id == Gta5Game.Id);
        Assert.Equal(["Enhanced", "Legacy"], entries.Select(entry => entry.Title));
        Assert.Equal([enhanced, legacy], entries.Select(entry => entry.Path));
    }

    [Fact]
    public void A_second_installation_of_an_edition_is_named_for_its_folder()
    {
        string first = Install("Grand Theft Auto V", Gta5Game.Legacy);
        string second = Install("GTA V modded", Gta5Game.Legacy);

        var (_, entries) = GameCatalog.Launcher(_ => "", [first, second]).Single(group => group.Game.Id == Gta5Game.Id);
        Assert.Equal(["Legacy", "GTA V modded"], entries.Select(entry => entry.Title));
    }
}
