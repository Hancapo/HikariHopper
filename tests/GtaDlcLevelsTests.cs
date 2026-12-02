using FiveFury.Assets;
using HikariHopper.Core;

namespace HikariHopper.Tests;

/// <summary>The DLC levels GTA V's world can be shown at, from the order the game loads its packs.</summary>
public sealed class GtaDlcLevelsTests
{
    [Fact]
    public void The_content_packs_are_levels_last_loaded_first_the_first_all_DLC_then_the_base_game()
    {
        // Patch packs load before every content pack; an Enhanced companion right after its pack goes with it, one that
        // isn't stays a level of its own.
        IReadOnlyList<WorldLevel> levels = GtaDlcLevels.From([("patchday1ng", false), ("mpbeach", true), ("mpsum2", true), ("mpsum2_g9ec", true),
            ("mp2099_01", true), ("patch2099_01", false), ("mpbeach_g9ec", true)]);
        Assert.Equal(["mpbeach_g9ec", "mp2099_01", "The Criminal Enterprises", "Beach Bum", "Base game"], levels.Select(level => level.Name));
        Assert.Equal(["mpbeach_g9ec", "mp2099_01", "mpsum2", "mpbeach", ""], levels.Select(level => level.Folder));
        // The last pack loaded is all DLC: it mounts the same, and goes on to packs the game adds.
        Assert.Equal([DlcLevel.All, DlcLevel.Through("mp2099_01"), DlcLevel.Through("mpsum2_g9ec"), DlcLevel.Through("mpbeach"), DlcLevel.Base],
            levels.Select(level => level.Level));
        // Only the base game without packs.
        Assert.Equal([GtaDlcLevels.Base], GtaDlcLevels.From([]));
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
