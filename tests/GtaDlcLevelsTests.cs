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
        Assert.Equal([DlcLevel.Base, DlcLevel.Through("mpbeach"), DlcLevel.Through("mplts"), DlcLevel.Through("spupgrade"), DlcLevel.Through("mpheist"),
            DlcLevel.Through("mpsum2_g9ec"), DlcLevel.Through("mp2099_01"), DlcLevel.All], levels.Select(level => level.Level));
        // Only the base game without packs.
        Assert.Equal([GtaDlcLevels.Base], GtaDlcLevels.From([]));

        // A level mounts every patch pack and the updates released up to it, in the game's load order.
        Assert.Equal(["patchday1ng", "mpbeach", "mplts", "mpheist", "patch2099_01", "spupgrade"], GtaDlcLevels.Packs("mpheist", loadOrder));
        Assert.Equal(["patchday1ng", "mpbeach", "mplts", "patch2099_01", "spupgrade"], GtaDlcLevels.Packs("spupgrade", loadOrder));
        Assert.Equal(["patchday1ng", "mpbeach", "patch2099_01"], GtaDlcLevels.Packs("mpbeach", loadOrder));
        Assert.Null(GtaDlcLevels.Packs("mpabsent", loadOrder));
    }

    [Fact]
    public void A_level_is_kept_as_text_and_read_back()
    {
        foreach (DlcLevel level in new[] { DlcLevel.All, DlcLevel.Base, DlcLevel.Through("mpheist4") })
            Assert.Equal(level, GtaDlcLevels.Parse(GtaDlcLevels.Key(level)));
        Assert.Equal(DlcLevel.All, GtaDlcLevels.Parse(""));
        Assert.Equal(DlcLevel.All, GtaDlcLevels.Parse(null));
    }
}
