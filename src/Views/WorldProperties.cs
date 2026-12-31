using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using HikariHopper.Core;
using HikariHopper.Views.Controls;
using static HikariHopper.Views.InspectorParts;

namespace HikariHopper.Views;

/// <summary>What the Inspector shows with nothing selected: the world itself, and the weather it's in to choose.</summary>
internal sealed class WorldProperties : DockPanel
{
    private readonly TextBlock game = Line(Ui.Theme.MonoFont, Ui.Theme.SmallFontSize, Ui.Theme.TextDim);

    private IReadOnlyList<WorldWeather> weathers = [];

    public WorldProperties()
    {
        AutomationProperties.SetName(Weather, "Weather");
        Weather.Activated += (_, index) => Picked?.Invoke(weathers[index]);
        Weather.DropDownClosed += (_, _) => Left?.Invoke();
        Children.Add(new Border
        {
            [DockProperty] = Dock.Top, Height = HeaderHeight, Padding = HeaderPadding, BorderBrush = Ui.Theme.BorderHard, BorderThickness = new Thickness(0, 0, 0, 1),
            Child = Header("globe", Ui.Theme.InkMap, Line(Ui.Theme.MonoFont, Ui.Theme.FontSize, Ui.Theme.Text, FontWeight.Bold, "World"), game),
        });
        Children.Add(Scroller(new StackPanel { Children = { Section("WEATHER"), Weather } }));
    }

    /// <summary>Another weather is asked for.</summary>
    public event Action<WorldWeather>? Picked;

    /// <summary>The keyboard goes back to the world: the list of weathers closed.</summary>
    public event Action? Left;

    /// <summary>The weathers, each with its picture. All of them show at once: seventeen, in the game's own file.</summary>
    internal FlatComboBox Weather { get; } = new()
    {
        Height = 28, FontSize = Ui.Theme.SmallFontSize, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 6, 0, 0), MaxDropDownHeight = 20 * ChoiceRow.RowHeight,
    };

    /// <summary>Shows a game's weathers, and which of them the world is in.</summary>
    public void Show(string edition, IReadOnlyList<WorldWeather> all, string? now)
    {
        game.Text = edition;
        if (!ReferenceEquals(all, weathers))
        {
            weathers = all;
            Weather.ItemsSource = all.Select(weather => new FlatComboOption(weather.Name, weather.Id) { Picture = () => new WeatherIcon { IconName = weather.Icon, Width = 18, Height = 18 } }).ToArray();
        }
        Weather.SelectedIndex = all.ToList().FindIndex(weather => string.Equals(weather.Id, now, StringComparison.OrdinalIgnoreCase));
    }
}
