using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using HikariHopper.Core;
using HikariHopper.Views.Controls;
using static HikariHopper.Views.InspectorParts;

namespace HikariHopper.Views;

/// <summary>What the Inspector shows with nothing selected: the world itself, the weather it's in. Another is a click away.</summary>
internal sealed class WorldProperties : DockPanel
{
    private readonly TextBlock game = Line(Ui.Theme.MonoFont, Ui.Theme.SmallFontSize, Ui.Theme.TextDim);
    private readonly StackPanel rows = new() { Margin = new Thickness(-7, 4, -3, 0), Focusable = true, FocusAdorner = null, Background = Brushes.Transparent };

    private IReadOnlyList<WorldWeather> weathers = [];
    private string? chosen;

    public WorldProperties()
    {
        AutomationProperties.SetName(rows, "Weather");
        Children.Add(new Border
        {
            [DockProperty] = Dock.Top, Height = HeaderHeight, Padding = HeaderPadding, BorderBrush = Ui.Theme.BorderHard, BorderThickness = new Thickness(0, 0, 0, 1),
            Child = Header("globe", Ui.Theme.InkMap, Line(Ui.Theme.MonoFont, Ui.Theme.FontSize, Ui.Theme.Text, FontWeight.Bold, "World"), game),
        });
        Children.Add(Scroller(new StackPanel { Children = { Section("WEATHER"), rows } }));
        rows.KeyDown += (_, e) =>
        {
            int at = Rows.ToList().FindIndex(row => row.Chosen);
            int to = e.Key switch { Key.Up => at - 1, Key.Down => at + 1, Key.Home => 0, Key.End => weathers.Count - 1, _ => -1 };
            if (e.Key is not (Key.Up or Key.Down or Key.Home or Key.End))
                return;
            if (to >= 0 && to < weathers.Count)
                Picked?.Invoke(weathers[to]);
            e.Handled = true;
        };
    }

    /// <summary>Another weather is asked for.</summary>
    public event Action<WorldWeather>? Picked;

    /// <summary>The keyboard goes back to the world: a weather was clicked.</summary>
    public event Action? Left;

    internal IEnumerable<WeatherRow> Rows => rows.Children.OfType<WeatherRow>();

    /// <summary>Shows a game's weathers, and which of them the world is in.</summary>
    public void Show(string edition, IReadOnlyList<WorldWeather> all, string? now)
    {
        game.Text = edition;
        if (!ReferenceEquals(all, weathers))
        {
            weathers = all;
            rows.Children.Clear();
            foreach (WorldWeather weather in all)
            {
                var row = new WeatherRow(weather);
                row.PointerPressed += (_, e) =>
                {
                    if (!e.GetCurrentPoint(row).Properties.IsLeftButtonPressed)
                        return;
                    Picked?.Invoke(weather);
                    Left?.Invoke();
                    e.Handled = true;
                };
                rows.Children.Add(row);
            }
        }
        chosen = now;
        foreach (WeatherRow row in Rows)
            row.Chosen = string.Equals(row.Weather.Id, chosen, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>A weather, in the list of them.</summary>
internal sealed class WeatherRow : Border
{
    internal const double RowHeight = 28;

    private readonly TextBlock name = Line(Ui.Theme.UiFont, Ui.Theme.FontSize, Ui.Theme.TextRow);
    private bool chosen;

    public WeatherRow(WorldWeather weather)
    {
        Weather = weather;
        Height = RowHeight;
        Padding = new Thickness(6, 0);
        BorderThickness = new Thickness(1);
        CornerRadius = Ui.Theme.ItemCorner;
        name.Text = weather.Name;
        var icon = new WeatherIcon { IconName = weather.Icon, Width = 20, Height = 20, Margin = new Thickness(0, 0, 10, 0) };
        DockPanel.SetDock(icon, Dock.Left);
        Child = new DockPanel { Children = { icon, name } };
        AutomationProperties.SetName(this, weather.Name);
        Refresh();
    }

    public WorldWeather Weather { get; }

    /// <summary>Whether it's the one the world is in.</summary>
    public bool Chosen
    {
        get => chosen;
        set
        {
            chosen = value;
            Refresh();
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsPointerOverProperty)
            Refresh();
    }

    private void Refresh()
    {
        name.Foreground = chosen ? Ui.Theme.Text : Ui.Theme.TextRow;
        Background = chosen ? Ui.Theme.SelectionWash : IsPointerOver ? Ui.Theme.HoverChrome : Brushes.Transparent;
        BorderBrush = chosen ? Ui.Theme.SelectionRing : Brushes.Transparent;
    }
}
