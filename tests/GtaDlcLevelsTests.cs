using FiveFury.Assets;
using HikariHopper.Core;

namespace HikariHopper.Tests;

/// <summary>The DLC levels GTA V's world can be shown at, from the order the game loads its packs.</summary>
public sealed class GtaDlcLevelsTests
{
    [Fact]
    public void The_updates_are_levels_in_the_order_they_came_out_after_the_base_game_the_latest_all_DLC()
    {
        // Patch packs load before every content pack; an Enhanced companion right after its pack goes with it, one that
        // isn't stays a level of its own; the story mode upgrade loads last but came out after Last Team Standing.
        (string, bool)[] loadOrder = [("patchday1ng", false), ("mpbeach", true), ("mplts", true), ("mpheist", true), ("mpsum2", true),
            ("mpsum2_g9ec", true), ("mp2099_01", true), ("patch2099_01", false), ("mpbeach_g9ec", true), ("spupgrade", true)];
        IReadOnlyList<WorldLevel> levels = GtaDlcLevels.From(loadOrder);
        Assert.Equal(["Base game", "Beach Bum", "Last Team Standing", "Story Mode Upgrade", "Heists", "The Criminal Enterprises", "mp2099_01",
            "mpbeach_g9ec"], levels.Select(level => level.Name));
        Assert.Equal(["", "mpbeach", "mplts", "spupgrade", "mpheist", "mpsum2", "mp2099_01", "mpbeach_g9ec"], levels.Select(level => level.Folder));
        // The latest is all DLC: it mounts the same, and goes on to updates the game adds.
        Assert.Equal([WorldDlcLevel.Base, WorldDlcLevel.Through("mpbeach"), WorldDlcLevel.Through("mplts"), WorldDlcLevel.Through("spupgrade"), WorldDlcLevel.Through("mpheist"),
            WorldDlcLevel.Through("mpsum2_g9ec"), WorldDlcLevel.Through("mp2099_01"), WorldDlcLevel.All], levels.Select(level => level.Level));
        // Only the base game without packs.
        Assert.Equal([GtaDlcLevels.Base], GtaDlcLevels.From([]));

        // A level mounts every patch pack and the updates released up to it, in the game's load order.
        Assert.Equal(["patchday1ng", "mpbeach", "mplts", "mpheist", "patch2099_01", "spupgrade"], GtaDlcLevels.Packs("mpheist", loadOrder));
        Assert.Equal(["patchday1ng", "mpbeach", "mplts", "patch2099_01", "spupgrade"], GtaDlcLevels.Packs("spupgrade", loadOrder));
        Assert.Equal(["patchday1ng", "mpbeach", "patch2099_01"], GtaDlcLevels.Packs("mpbeach", loadOrder));
        Assert.Null(GtaDlcLevels.Packs("mpabsent", loadOrder));
    }

    [Fact]
    public void Every_update_of_the_installed_games_has_a_name()
    {
        // Legacy, and Enhanced where it's installed: a level shown by its folder is an update the names table lacks.
        const string EnhancedRoot = @"C:\Program Files (x86)\Steam\steamapps\common\Grand Theft Auto V Enhanced";
        var roots = new List<(string Root, bool Enhanced)> { (TestGames.Legacy(), false) };
        if (File.Exists(Path.Combine(EnhancedRoot, "GTA5_Enhanced.exe")))
            roots.Add((EnhancedRoot, true));
        foreach ((string root, bool enhanced) in roots)
        {
            var keys = new Rpf7Keys(GameKeys.Load(Path.Combine(root, enhanced ? "GTA5_Enhanced.exe" : "GTA5.exe")));
            using GameInstallation game = GameInstallation.Open(root, enhanced ? FiveFury.GameTarget.Enhanced : FiveFury.GameTarget.Legacy, keys.Crypto);
            IReadOnlyList<WorldLevel> levels = GtaDlcLevels.From(GtaDlcLevels.LoadOrder(game.DlcLoadOrder));
            Assert.True(levels.Count > 40, $"{root}: {levels.Count} levels");
            Assert.Empty(levels.Where(level => level.Name == level.Folder).Select(level => level.Folder));
        }
    }

    [Fact]
    public void A_level_is_kept_as_text_and_read_back()
    {
        foreach (WorldDlcLevel level in new[] { WorldDlcLevel.All, WorldDlcLevel.Base, WorldDlcLevel.Through("mpheist4") })
            Assert.Equal(level, WorldLevel.Parse(WorldLevel.Key(level)));
        // None kept: the base game, until another level is picked.
        Assert.Equal(WorldDlcLevel.Base, WorldLevel.Parse(""));
        Assert.Equal(WorldDlcLevel.Base, WorldLevel.Parse(null));
    }
}
