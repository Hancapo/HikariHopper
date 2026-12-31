using Avalonia.Headless.XUnit;
using Avalonia.Input;
using HikariHopper.Core;
using HikariHopper.ViewModels;
using HikariHopper.Views;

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
        string[] Chosen() => [.. sheet.Rows.Where(row => row.Chosen).Select(row => row.Weather.Id)];
        Assert.True(sheet.IsVisible);
        Assert.Equal(["Extra Sunny", "Rain", "Xmas"], sheet.Rows.Select(row => row.Weather.Name));
        Assert.Equal(["EXTRASUNNY"], Chosen());

        tab.SetWorldWeather("RAIN");
        Assert.Equal(["RAIN"], Chosen());
        // By the keyboard, one up or down.
        ((Avalonia.Controls.Control)sheet.Rows.First().Parent!).RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Down });
        Assert.Equal(("XMAS", "XMAS"), (tab.WorldWeather, Assert.Single(Chosen())));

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
