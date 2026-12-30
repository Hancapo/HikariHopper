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
    [InlineData("prop_bench_01a", "Street", "Benches", "Park benches")]
    [InlineData("prop_sign_road_01a", "Signs", "Road signs", "Street signs")]
    [InlineData("prop_traffic_01a", "Street", "Street and traffic lights", "Traffic lights")]
    [InlineData("prop_dumpster_01a", "Street", "Bins", "Dumpsters")]
    [InlineData("prop_palm_fan_02_a", "Nature", "Palms", "Palm trees")]
    [InlineData("prop_toilet_01", "Furniture", "Bathroom", "Toilets")]
    [InlineData("prop_microwave_1", "Furniture", "Kitchen", "Microwaves")]
    [InlineData("prop_bongos_01", "Leisure", "Musical instruments", "Drums")]
    public void The_table_says_what_an_object_is(string name, string group, string category, string kind)
    {
        GtaObjectCategories categories = GtaObjectCategories.Read();
        var (found, which) = Assert.IsType<(int, int)>(categories.Of(new CommonFury.Hashing.Hash32(name).Value));
        Assert.Equal((group, category, kind), (categories.Names[found].Group, categories.Names[found].Name, categories.Names[found].Kinds[which]));
    }

    [Fact]
    public void The_table_knows_the_games_objects_and_no_others()
    {
        GtaObjectCategories categories = GtaObjectCategories.Read();
        Assert.True(categories.Count > 80_000);
        Assert.Equal(categories.Names.Count, categories.Names.Select(name => (name.Group, name.Name)).Distinct().Count());
        Assert.All(categories.Names, name => Assert.Equal(name.Kinds, name.Kinds.Distinct()));
        Assert.True(categories.Names.Sum(name => name.Kinds.Length) > 500);
        Assert.Null(categories.Of(new CommonFury.Hashing.Hash32("a_mods_own_bench").Value));
        Assert.Null(categories.Of(0));
        Assert.Null(categories.Of(uint.MaxValue));
    }

    [Fact]
    public void Folders_are_by_what_objects_are_all_together_and_by_where_theyre_from()
    {
        IReadOnlyList<WorldObjectFolder> all = GtaObjectFolders.Of(
        [
            Made("a_mod", "mods/zed.ytyp"), Made("prop_bench_01a"), Made("prop_dumpster_01a"), Made("prop_dumpster_02a", "dlc_mpheist3:/x64/a.ytyp"),
            Made("prop_sign_road_01a", "dlc_mpheist3:/x64/a.ytyp"), Made("prop_traffic_01a", "x64i.rpf/levels/gta5/interiors/v_int_44.rpf/v_int_44.ytyp"), Made("prop_bin_01a"),
        ]);
        // By what they are: an update's with the rest, and no folder for where any is from but a mod's.
        WorldObjectFolder[] folders = [.. all.Where(folder => !folder.BySource)];
        Assert.Equal(["Signs", "Street", "Other"], folders.Select(folder => folder.Name));
        Assert.Equal(["Street and traffic lights", "Benches", "Bins"], folders[1].Folders.Select(folder => folder.Name));
        WorldObjectFolder bins = folders[1].Folders[2];
        Assert.Equal(["Dumpsters", "Street bins"], bins.Folders.Select(folder => folder.Name));
        Assert.Equal(["prop_dumpster_01a", "prop_dumpster_02a"], bins.Folders[0].Objects.Select(item => item.Name));
        // One kind alone says no more than its category does.
        Assert.Empty(folders[1].Folders[1].Folders);
        Assert.Equal("a_mod", Assert.Single(folders[2].Objects).Name);
        // Each has its icon, in its group's colour, and a kind one of its own.
        Assert.Equal(["hh-sign", "hh-street", "hh-other"], folders.Select(folder => folder.Icon));
        Assert.Equal(["hh-traffic-light", "hh-bench", "hh-bin"], folders[1].Folders.Select(folder => folder.Icon));
        Assert.All([.. folders[1].Folders, .. bins.Folders], folder => Assert.Equal(folders[1].Colour, folder.Colour));
        Assert.Equal(["kind-dumpsters", "hh-bin"], bins.Folders.Select(folder => folder.Icon));

        // By where they're from: each in one place, those of an update by what they are again.
        folders = [.. all.Where(folder => folder.BySource)];
        Assert.Equal(["Base game props", "Interiors", "DLC", "Other"], folders.Select(folder => folder.Name));
        Assert.Equal(7, folders.Sum(folder => folder.Objects.Count));
        Assert.Equal(["Street"], folders[0].Folders.Select(folder => folder.Name));
        Assert.Empty(Assert.Single(folders[1].Folders).Folders);
        WorldObjectFolder update = Assert.Single(folders[2].Folders);
        Assert.Equal(("The Diamond Casino Heist", 2), (update.Name, update.Objects.Count));
        Assert.Equal(["Signs", "Street"], update.Folders.Select(folder => folder.Name));
        Assert.Equal((folders[0].Folders[0].Icon, folders[0].Folders[0].Colour), (update.Folders[1].Icon, update.Folders[1].Colour));
    }

    [Fact]
    public void An_updates_objects_that_are_all_alike_have_no_folders_in_theirs() =>
        Assert.Empty(GtaObjectFolders.Of([Made("prop_bench_01a", "dlc_mpheist3:/x64/a.ytyp"), Made("prop_bin_01a", "dlc_mpheist3:/x64/a.ytyp")])
            .Single(folder => folder.Name == "DLC").Folders[0].Folders);

    [Theory]
    [InlineData("couch", "prop_couch_01", "v_res_tre_sofa")]
    [InlineData("trash", "prop_dumpster_01a", "prop_rub_binbag_01")]
    [InlineData("puerta", "prop_cs4_05_tdoor", "prop_gate_farm_01a")]
    public void An_object_is_found_by_the_other_words_for_what_it_is(string word, params string[] names)
    {
        IReadOnlyList<WorldObjectFolder> folders = GtaObjectFolders.Of([.. names.Append("prop_bench_01a").Append("prop_traffic_01a").Select(name => Made(name))]);
        Assert.Equal(names.Order(), WorldObjectSearch.Look(folders.Where(folder => !folder.BySource), word).Objects.Select(item => item.Name).Order());
    }

    [Fact]
    public void The_other_words_are_of_folders_there_are()
    {
        var names = GtaObjectCategories.Read().Names;
        string[] folders = [.. names.Select(name => name.Group), .. names.Select(name => name.Name), .. names.SelectMany(name => name.Kinds)];
        Dictionary<string, string[]> words = GtaObjectFolders.OtherWords();
        Assert.Empty(words.Keys.Except(folders));
        Assert.All(words.Values.SelectMany(others => others), word => Assert.True(word.Length > 1 && word.All(letter => char.IsAscii(letter)), word));
    }

    [Fact]
    public void The_table_says_how_large_models_are_and_what_they_have()
    {
        GtaObjectCategories table = GtaObjectCategories.Read();
        (int, ObjectTraits)? Of(string name) => table.ModelOf(new CommonFury.Hashing.Hash32(name).Value);
        Assert.Equal((2, ObjectTraits.Lights | ObjectTraits.Collision), Of("prop_streetlight_01"));
        Assert.Equal((2, ObjectTraits.Collision), Of("prop_bench_01a"));
        Assert.Null(Of("a_mods_own_bench"));
    }

    [Avalonia.Headless.XUnit.AvaloniaFact]
    public void Every_folder_has_an_icon()
    {
        var categories = GtaObjectCategories.Read().Names.GroupBy(name => name.Group, name => name.Name).ToList();
        Assert.Equal([.. categories.Select(group => group.Key), .. GtaObjectFolders.Sources.Select(folder => folder.Folder)], GtaObjectFolders.Looks.Keys);
        foreach (var group in categories)
            Assert.Equal(group.Order(), GtaObjectFolders.Looks[group.Key].Inside.Keys.Order());
        Assert.Equal(GtaObjectFolders.Sources.Single(folder => folder.Folder == "Missions").Folders.Select(entry => entry.Name), GtaObjectFolders.Looks["Missions"].Inside.Keys);
        Assert.All(GtaObjectFolders.Looks.Values.SelectMany(look => look.Inside.Values.Append(look.Icon)),
            name => Assert.True(HikariHopper.Views.Controls.LucideIcons.Paths.ContainsKey(name), name));
        // Every kind has one of its own, but what's left of a category; and none is for a kind there isn't.
        Dictionary<string, string> icons = GtaObjectFolders.KindIcons();
        Assert.Equal(GtaObjectCategories.Read().Names.SelectMany(name => name.Kinds).Where(kind => !kind.StartsWith("Other ", StringComparison.Ordinal)).Distinct().Order(), icons.Keys.Order());
        Assert.All(icons.Values, name => Assert.NotEmpty(HikariHopper.Views.Controls.LucideIcons.Find(name) ?? []));
        Assert.All(icons.Values, name => Assert.All(HikariHopper.Views.Controls.LucideIcons.Find(name)!, stroke => Avalonia.Media.Geometry.Parse(stroke)));
    }
}
