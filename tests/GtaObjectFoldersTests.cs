using HikariHopper.Core;
using HikariHopper.Games.Gta5.World;

namespace HikariHopper.Tests;

/// <summary>GTA V's objects in folders: by what each is, and by the YTYP that defines it.</summary>
public sealed class GtaObjectFoldersTests
{
    [Theory]
    [InlineData("x64c.rpf/levels/gta5/props/roadside/v_signs.rpf/v_signs.ytyp", "Other", "v_signs")]
    [InlineData("x64c.rpf/levels/gta5/interiors/int_props/int_retail.rpf/int_retail.ytyp", "Other", "int_retail")]
    [InlineData("x64i.rpf/levels/gta5/interiors/v_int_44.rpf/v_int_44.ytyp", "Interiors", "Michael’s house")]
    [InlineData("x64i.rpf/levels/gta5/interiors/v_int_43.rpf/v_int_43.ytyp", "Interiors", "v_int_43")]
    [InlineData("x64m.rpf/levels/gta5/_cityw/venice_01/vb_08.rpf/vb_08.ytyp", "Map areas", "Vespucci")]
    [InlineData("x64l.rpf/levels/gta5/_hills/country_04/cs4_02.rpf/cs4_02.ytyp", "Map areas", "Sandy Shores")]
    [InlineData("x64l.rpf/levels/gta5/_prologue/prologue01.rpf/prologue01.ytyp", "Map areas", "North Yankton")]
    [InlineData("x64c.rpf/levels/gta5/_citye/citye_xr/x.rpf/x.ytyp", "Map areas", "Shared pieces")]
    [InlineData("dlc_patchday27ng:/x64/levels/gta5/props/v_signs.rpf/v_signs.ytyp", "Other", "v_signs")]
    [InlineData("dlc_mpheist3:/x64/levels/gta5/props/ch_prop.rpf/ch_prop.ytyp", "DLC", "The Diamond Casino Heist")]
    [InlineData("dlcmpheist:/x64/levels/mpheist/v_signs.ytyp", "DLC", "Heists")]
    [InlineData("dlc_mymod:/x64/mymod_props.ytyp", "DLC", "mymod")]
    [InlineData("mods/mymod_props.ytyp", "Other", "mymod_props")]
    [InlineData("", "Other", "")]
    public void A_YTYP_is_filed_by_where_its_from(string source, string folder, string name) =>
        Assert.Equal((folder, name), GtaObjectFolders.Place(source));

    private static WorldObject Made(string name, string source = "x64/v_props.ytyp") => new(new CommonFury.Hashing.Hash32(name).Value, name, default, 1, source);

    [Theory]
    [InlineData("prop_bench_01a", "Street", "Benches")]
    [InlineData("prop_sign_road_01a", "Signs", "Road signs")]
    [InlineData("prop_traffic_01a", "Street", "Street and traffic lights")]
    [InlineData("prop_bin_01a", "Street", "Bins")]
    [InlineData("prop_palm_fan_02_a", "Nature", "Palms")]
    [InlineData("prop_beachball_02", "Leisure", "Fairground and beach")]
    public void The_table_says_what_an_object_is(string name, string group, string category)
    {
        GtaObjectCategories categories = GtaObjectCategories.Read();
        int found = Assert.IsType<int>(categories.Of(new CommonFury.Hashing.Hash32(name).Value));
        Assert.Equal((group, category), categories.Names[found]);
    }

    [Fact]
    public void The_table_knows_the_games_objects_and_no_others()
    {
        GtaObjectCategories categories = GtaObjectCategories.Read();
        Assert.True(categories.Count > 80_000);
        Assert.Equal(categories.Names, categories.Names.Distinct());
        Assert.Null(categories.Of(new CommonFury.Hashing.Hash32("a_mods_own_bench").Value));
        Assert.Null(categories.Of(0));
        Assert.Null(categories.Of(uint.MaxValue));
    }

    [Fact]
    public void Folders_are_what_objects_are_then_where_theyre_from()
    {
        IReadOnlyList<WorldObjectFolder> folders = GtaObjectFolders.Of(
        [
            Made("a_mod", "mods/zed.ytyp"), Made("prop_bench_01a"), Made("prop_bin_01a"), Made("prop_palm_fan_02_a", "dlc_mpheist3:/x64/a.ytyp"),
            Made("prop_sign_road_01a", "dlc_mpheist3:/x64/a.ytyp"), Made("prop_traffic_01a", "x64i.rpf/v_int_44.ytyp"),
        ]);
        // Those with nothing are left out, and the game's props need no folder but their category.
        Assert.Equal(["Signs", "Street", "Nature", "Interiors", "DLC", "Other"], folders.Select(folder => folder.Name));
        Assert.Equal(["Street and traffic lights", "Benches", "Bins"], folders[1].Folders.Select(folder => folder.Name));
        Assert.Equal(["prop_bench_01a", "prop_bin_01a", "prop_traffic_01a"], folders[1].Objects.Select(item => item.Name));
        Assert.Equal("a_mod", Assert.Single(folders[5].Objects).Name);
        // An update's are by what they are again.
        WorldObjectFolder update = Assert.Single(folders[4].Folders);
        Assert.Equal(("The Diamond Casino Heist", 2), (update.Name, update.Objects.Count));
        Assert.Equal(["Signs", "Nature"], update.Folders.Select(folder => folder.Name));
        Assert.Equal("prop_palm_fan_02_a", Assert.Single(update.Folders[1].Objects).Name);
        Assert.Empty(Assert.Single(folders[3].Folders).Folders);
        // Each has its icon, in its group's colour; one nothing's known of, its group's.
        Assert.Equal(["hh-sign", "hh-street", "hh-nature", "hh-mlo", "hh-dlc", "hh-other"], folders.Select(folder => folder.Icon));
        Assert.Equal(["hh-traffic-light", "hh-bench", "hh-bin"], folders[1].Folders.Select(folder => folder.Icon));
        Assert.All(folders[1].Folders, folder => Assert.Equal(folders[1].Colour, folder.Colour));
        Assert.Equal((folders[2].Icon, folders[2].Colour), (update.Folders[1].Icon, update.Folders[1].Colour));
        Assert.Equal("hh-other", Assert.Single(folders[5].Folders).Icon);
    }

    [Fact]
    public void An_updates_objects_that_are_all_alike_have_no_folders_in_theirs() =>
        Assert.Empty(GtaObjectFolders.Of([Made("prop_bench_01a", "dlc_mpheist3:/x64/a.ytyp"), Made("prop_bin_01a", "dlc_mpheist3:/x64/a.ytyp")])
            .Single(folder => folder.Name == "DLC").Folders[0].Folders);

    [Fact]
    public void Every_folder_has_an_icon()
    {
        var categories = GtaObjectCategories.Read().Names.GroupBy(name => name.Group, name => name.Name).ToList();
        Assert.Equal([.. categories.Select(group => group.Key), .. GtaObjectFolders.Sources.Select(folder => folder.Folder)], GtaObjectFolders.Looks.Keys);
        foreach (var group in categories)
            Assert.Equal(group.Order(), GtaObjectFolders.Looks[group.Key].Inside.Keys.Order());
        Assert.Equal(GtaObjectFolders.Sources[0].Folders.Select(entry => entry.Name), GtaObjectFolders.Looks["Missions"].Inside.Keys);
        Assert.All(GtaObjectFolders.Looks.Values.SelectMany(look => look.Inside.Values.Append(look.Icon)),
            name => Assert.True(HikariHopper.Views.Controls.LucideIcons.Paths.ContainsKey(name), name));
    }
}
