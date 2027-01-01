using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using HikariHopper.Core;
using HikariHopper.ViewModels;
using HikariHopper.Views;
using HikariHopper.Views.Controls;

namespace HikariHopper.Tests;

// The world itself in the Inspector, with nothing picked: its weather.
public sealed partial class MapEditingTests
{
    private static readonly WorldWeather[] Skies = [new("EXTRASUNNY", "Extra Sunny", "sunny"), new("RAIN", "Rain", "rain"), new("XMAS", "Xmas", "xmas")];

    [AvaloniaFact]
    public void With_nothing_picked_the_Inspector_has_the_worlds_weathers()
    {
        var (window, tab, world) = Open(root => new Wall(root, new Rendering.World.WorldLodGraph([]), Bench, Bin) { Skies = Skies });
        WorldToolSettings.Properties = true;
        TestWait.Pump(50);
        WorldProperties sheet = world.Properties.World;
        Assert.True(sheet.IsVisible);
        Assert.Equal(["Extra Sunny", "Rain", "Xmas"], sheet.Weather.Items.Select(FlatComboBox.LabelOf));
        Assert.Equal("EXTRASUNNY", sheet.Weather.CurrentValue);

        tab.SetWorldWeather("RAIN");
        Assert.Equal("RAIN", sheet.Weather.CurrentValue);
        // By the keyboard, one up or down.
        sheet.Weather.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Down });
        Assert.Equal(("XMAS", "XMAS"), (tab.WorldWeather, sheet.Weather.CurrentValue));

        // Open, each has its picture; one clicked is on, the list closes and the keyboard is the world's again.
        string[] Pictures(Visual of) => [.. of.GetVisualDescendants().OfType<WeatherIcon>().Where(icon => icon.IsEffectivelyVisible).Select(icon => icon.IconName)];
        sheet.Weather.IsDropDownOpen = true;
        FlatComboBoxItem[] rows = [];
        TestWait.Until(() => (rows = [.. sheet.Weather.GetRealizedContainers().OfType<FlatComboBoxItem>()]) is [{ Bounds.Width: > 0 }, ..], "the weathers never showed");
        Assert.Equal(["sunny", "rain", "xmas"], rows.SelectMany(Pictures));
        var list = Avalonia.Controls.TopLevel.GetTopLevel(rows[0])!;
        Point at = rows[0].TranslatePoint(new Point(20, 10), list)!.Value;
        list.MouseDown(at, MouseButton.Left);
        list.MouseUp(at, MouseButton.Left);
        TestWait.Pump(50);
        Assert.Equal(("EXTRASUNNY", "EXTRASUNNY", false), (tab.WorldWeather, sheet.Weather.CurrentValue, sheet.Weather.IsDropDownOpen));
        Assert.Equal(["sunny"], Pictures(sheet.Weather));
        Assert.False(sheet.Weather.IsKeyboardFocusWithin);

        // A map picked takes its place, and it's back after.
        EditedMap map = tab.Maps!.New("pier");
        WorldToolSettings.Maps = true;
        TestWait.Pump(50);
        world.MapsPanel.Click(new MapLine(map, null), chevron: false, twice: false);
        Assert.Equal((false, true), (sheet.IsVisible, world.Properties.Map.IsVisible));
        tab.Maps.Close(map);
        TestWait.Pump(50);
        Assert.Equal((true, false), (sheet.IsVisible, world.Properties.Map.IsVisible));
        window.Close();
    }

    [AvaloniaFact]
    public void Maps_left_out_of_the_world_are_shown_by_their_check_boxes()
    {
        var wall = default(Wall)!;
        WorldMapGroup[] groups = [new("scripts", "Show Script Maps", "Missions’"), new("island", "Show the Island", "Far")];
        var (window, _, world) = Open(root => wall = new Wall(root, new Rendering.World.WorldLodGraph([]), Bench, Bin) { Skies = Skies, Groups = groups });
        WorldToolSettings.Properties = true;
        TestWait.Pump(50);
        WorldProperties sheet = world.Properties.World;
        Assert.Equal([("Show Script Maps", false), ("Show the Island", false)], sheet.Maps.Select(box => (box.Text, box.IsChecked == true)));
        Assert.Empty(wall.ShownMaps);
        Point at = sheet.Maps[1].TranslatePoint(new Point(8, 12), window)!.Value;
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        TestWait.Pump(50);
        Assert.Equal(["island"], wall.ShownMaps);
        // Kept, and for every world: changed elsewhere, the box follows.
        Assert.True(WorldToolSettings.ShowsMaps("island"));
        WorldToolSettings.ShowMaps("island", false);
        WorldToolSettings.ShowMaps("scripts", true);
        Assert.Equal([true, false], sheet.Maps.Select(box => box.IsChecked == true));
        Assert.Equal(["scripts"], wall.ShownMaps);
        WorldToolSettings.ShowMaps("scripts", false);
        window.Close();
    }

    [AvaloniaFact]
    public void A_world_without_weathers_says_what_to_pick()
    {
        var (window, _, world) = Open();
        WorldToolSettings.Properties = true;
        TestWait.Pump(50);
        Assert.False(world.Properties.World.IsVisible);
        Assert.Contains(Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(world.Properties).OfType<Avalonia.Controls.TextBlock>(),
            text => text.IsEffectivelyVisible && text.Text == "Select an object or a map to see and change what it has.");
        window.Close();
    }
}
