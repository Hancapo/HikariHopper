using System.Collections;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Media;

namespace Hikari;

/// <summary>
/// A list in a panel, of any length: only the rows in sight are made, and they're used again as it scrolls, so a row shows
/// whatever its <see cref="StyledElement.DataContext"/> becomes. It takes the keyboard whole, and who has it says what the
/// keys do. Empty, it says why in its place.
/// </summary>
public sealed class PanelList : Panel
{
    private readonly TextBlock none = new()
    {
        Margin = new Thickness(12, 8), FontFamily = Hikari.Theme.UiFont, FontSize = Hikari.Theme.FontSize, Foreground = Hikari.Theme.TextFaint, TextWrapping = TextWrapping.Wrap, IsVisible = false,
    };

    private readonly SmoothScrolling wheel;

    /// <param name="name">What it lists, for a screen reader.</param>
    /// <param name="row">Makes a row.</param>
    public PanelList(string name, Func<Control> row)
    {
        Items = new ItemsControl
        {
            Focusable = true,
            FocusAdorner = null,
            Background = Brushes.Transparent,
            Margin = new Thickness(4, 0),
            ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel()),
            ItemTemplate = new FuncDataTemplate<object>((_, _) => row(), supportsRecycling: true),
        };
        AutomationProperties.SetName(Items, name);
        Scroller = QuietScrollBar.In(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = Items });
        wheel = SmoothScrolling.Attach(Scroller);
        Children.Add(Scroller);
        Children.Add(none);
    }

    /// <summary>What has the rows and the keyboard.</summary>
    public ItemsControl Items { get; }

    public ScrollViewer Scroller { get; }

    /// <summary>What it lists.</summary>
    public IEnumerable? Source
    {
        get => Items.ItemsSource;
        set => Items.ItemsSource = value;
    }

    /// <summary>What's said in its place, when there's nothing to list; "" for nothing.</summary>
    public string None
    {
        get => none.Text ?? "";
        set => (none.Text, none.IsVisible) = (value, value.Length > 0);
    }

    /// <summary>The rows made, in their order.</summary>
    public IEnumerable<Control> Rows => Items.GetRealizedContainers().OrderBy(Items.IndexFromContainer).OfType<ContentPresenter>().Select(shown => shown.Child).OfType<Control>();

    /// <summary>Glides to have what's between these heights in sight.</summary>
    public void EnsureVisible(double top, double bottom) => wheel.EnsureVisible(top, bottom);
}
