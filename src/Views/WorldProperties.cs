using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Hikari;
using HikariHopper.Core;
using static Hikari.InspectorParts;

namespace HikariHopper.Views;

/// <summary>What the Inspector shows with nothing selected: the world itself: the weather it's in, and the maps left out of it to show.</summary>
internal sealed class WorldProperties : DockPanel
{
    private readonly TextBlock game = Line(Hikari.Theme.MonoFont, Hikari.Theme.SmallFontSize, Hikari.Theme.TextDim);

    private readonly TextBlock mapsHeading = Section("MAPS");

    private readonly StackPanel maps = new();

    private IReadOnlyList<WorldWeather> weathers = [];

    private IReadOnlyList<WorldMapGroup>? groups;

    public WorldProperties()
    {
        AutomationProperties.SetName(Weather, "Weather");
        Weather.Activated += (_, index) => Picked?.Invoke(weathers[index]);
        Weather.DropDownClosed += (_, _) => Left?.Invoke();
        Children.Add(new Border
        {
            [DockProperty] = Dock.Top, Height = HeaderHeight, Padding = HeaderPadding, BorderBrush = Hikari.Theme.BorderHard, BorderThickness = new Thickness(0, 0, 0, 1),
            Child = Header("globe", Hikari.Theme.InkMap, Line(Hikari.Theme.MonoFont, Hikari.Theme.FontSize, Hikari.Theme.Text, FontWeight.Bold, "World"), game),
        });
        Children.Add(Scroller(new StackPanel { Children = { Section("WEATHER"), Weather, mapsHeading, maps } }));
    }

    /// <summary>Another weather is asked for.</summary>
    public event Action<WorldWeather>? Picked;

    /// <summary>The keyboard goes back to the world: the list of weathers closed.</summary>
    public event Action? Left;

    /// <summary>The weathers, each with its picture. All of them show at once: seventeen, in the game's own file.</summary>
    internal FlatComboBox Weather { get; } = new()
    {
        Height = 28, FontSize = Hikari.Theme.SmallFontSize, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 6, 0, 0), MaxDropDownHeight = 20 * ChoiceRow.RowHeight,
    };

    /// <summary>The check boxes of the game's groups of maps, in their order.</summary>
    internal IReadOnlyList<SquareCheckBox> Maps => [.. maps.Children.Cast<SquareCheckBox>()];

    /// <summary>Shows a game's weathers, which of them the world is in, and its groups of maps (<see cref="WorldToolSettings.ShowsMaps"/>).</summary>
    public void Show(string edition, IReadOnlyList<WorldWeather> all, string? now, IReadOnlyList<WorldMapGroup> mapGroups)
    {
        game.Text = edition;
        if (!ReferenceEquals(all, weathers))
        {
            weathers = all;
            Weather.ItemsSource = all.Select(weather => new FlatComboOption(weather.Name, weather.Id) { Picture = () => new WeatherIcon { IconName = weather.Icon, Width = 18, Height = 18 } }).ToArray();
        }
        if (!ReferenceEquals(mapGroups, groups))
        {
            groups = mapGroups;
            maps.Children.Clear();
            maps.Children.AddRange(mapGroups.Select(CheckOf));
            mapsHeading.IsVisible = mapGroups.Count > 0;
        }
        foreach (var (group, box) in mapGroups.Zip(Maps))
            box.IsChecked = WorldToolSettings.ShowsMaps(group.Id);
        Weather.SelectedIndex = all.ToList().FindIndex(weather => string.Equals(weather.Id, now, StringComparison.OrdinalIgnoreCase));
    }

    private static SquareCheckBox CheckOf(WorldMapGroup group)
    {
        var box = new SquareCheckBox { Text = group.Name, Height = 26, Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch };
        ThemedToolTip.Set(box, group.Tip);
        box.Click += (_, _) => WorldToolSettings.ShowMaps(group.Id, box.IsChecked == true);
        return box;
    }
}
