using HikariHopper.Core;
using HikariHopper.Games.Gta5.World;

namespace HikariHopper.Tests;

/// <summary>GTA V's objects in folders by the YTYP that defines each.</summary>
public sealed class GtaObjectFoldersTests
{
    [Theory]
    [InlineData("x64c.rpf/levels/gta5/props/roadside/v_signs.rpf/v_signs.ytyp", "Street", "Signs")]
    [InlineData("x64c.rpf/levels/gta5/interiors/int_props/int_retail.rpf/int_retail.ytyp", "Furniture", "Shops")]
    [InlineData("x64i.rpf/levels/gta5/interiors/v_int_44.rpf/v_int_44.ytyp", "Interiors", "Michael’s house")]
    [InlineData("x64i.rpf/levels/gta5/interiors/v_int_43.rpf/v_int_43.ytyp", "Interiors", "v_int_43")]
    [InlineData("x64m.rpf/levels/gta5/_cityw/venice_01/vb_08.rpf/vb_08.ytyp", "Map areas", "Vespucci")]
    [InlineData("x64l.rpf/levels/gta5/_hills/country_04/cs4_02.rpf/cs4_02.ytyp", "Map areas", "Sandy Shores")]
    [InlineData("x64l.rpf/levels/gta5/_prologue/prologue01.rpf/prologue01.ytyp", "Map areas", "North Yankton")]
    [InlineData("x64c.rpf/levels/gta5/_citye/citye_xr/x.rpf/x.ytyp", "Map areas", "Shared pieces")]
    [InlineData("dlc_patchday27ng:/x64/levels/gta5/props/v_signs.rpf/v_signs.ytyp", "Street", "Signs")]
    [InlineData("dlc_mpheist3:/x64/levels/gta5/props/ch_prop.rpf/ch_prop.ytyp", "DLC", "The Diamond Casino Heist")]
    [InlineData("dlcmpheist:/x64/levels/mpheist/v_signs.ytyp", "DLC", "Heists")]
    [InlineData("dlc_mymod:/x64/mymod_props.ytyp", "DLC", "mymod")]
    [InlineData("mods/mymod_props.ytyp", "Other", "mymod_props")]
    [InlineData("", "Other", "")]
    public void A_YTYP_is_filed_by_what_its_for_then_where_its_from(string source, string folder, string name) =>
        Assert.Equal((folder, name), GtaObjectFolders.Place(source));

    [Fact]
    public void Folders_come_in_order_those_with_nothing_left_out_and_their_objects_by_name()
    {
        static WorldObject Made(string name, string source) => new(1, name, default, 1, source);
        IReadOnlyList<WorldObjectFolder> folders = GtaObjectFolders.Of(
        [
            Made("a_mod", "mods/zed.ytyp"), Made("prop_bin", "x64/v_bins.ytyp"), Made("prop_sign_a", "x64/v_signs.ytyp"),
            Made("prop_tree", "x64/v_trees.ytyp"), Made("prop_wall", "x64/v_fences_2.ytyp"), Made("prop_wire", "x64/v_fences.ytyp"),
        ]);
        Assert.Equal(["Street", "Nature", "Other"], folders.Select(folder => folder.Name));
        Assert.Equal(["Signs", "Fences", "Bins"], folders[0].Folders.Select(folder => folder.Name));
        Assert.Equal(["prop_bin", "prop_sign_a", "prop_wall", "prop_wire"], folders[0].Objects.Select(item => item.Name));
        Assert.Equal(["v_fences.ytyp", "v_fences_2.ytyp"], folders[0].Folders[1].Files);
        // Each has its icon, in its group's colour; one nothing's known of, its group's.
        Assert.Equal(["hh-street", "hh-nature", "hh-other"], folders.Select(folder => folder.Icon));
        Assert.Equal(["hh-sign", "hh-fence", "hh-bin"], folders[0].Folders.Select(folder => folder.Icon));
        Assert.All(folders[0].Folders, folder => Assert.Equal(folders[0].Colour, folder.Colour));
        Assert.Equal("hh-other", Assert.Single(folders[2].Folders).Icon);
    }

    [Fact]
    public void Every_folder_has_an_icon()
    {
        Assert.Equal(GtaObjectFolders.Props.Select(folder => folder.Folder), GtaObjectFolders.Looks.Keys);
        foreach (var (folder, inside) in GtaObjectFolders.Props)
        {
            var (icon, _, icons) = GtaObjectFolders.Looks[folder];
            if (icons.Count > 0)
                Assert.Equal(inside.Select(entry => entry.Name), icons.Keys);
            Assert.All([icon, .. icons.Values], name => Assert.True(HikariHopper.Views.Controls.LucideIcons.Paths.ContainsKey(name), name));
        }
    }
}
