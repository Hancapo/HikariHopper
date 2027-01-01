using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using HikariHopper.Core;
using HikariHopper.Views;
using HikariHopper.Views.Controls;
using static HikariHopper.Gallery.Specimen;
using T = HikariHopper.Ui.Theme;

namespace HikariHopper.Gallery.Pages;

internal static class IconsPage
{
    public static IReadOnlyList<Specimen> Build() =>
    [
        new([typeof(LucideIcon), typeof(LucideIcons)], "A line icon, of the Lucide set or the app's own (hh-). Those at the end mark the Asset Browser's kinds of object.",
            Row("Weight", "1, 1.6 and 2.2", [.. ((double[])[1, 1.6, 2.2]).Select(weight => new LucideIcon { IconName = "box", Width = 24, Height = 24, Weight = weight, Stroke = T.Text })]),
            Row("Stroke", "", [.. ((IBrush[])[T.TextDim, T.Accent, T.InkMap, T.Error]).Select(ink => new LucideIcon { IconName = "box", Width = 24, Height = 24, Weight = 1.6, Stroke = ink })]),
            Wide(Found())),
        new([typeof(ChromeIcon)], "The chrome's icons, by what they're for rather than what they draw.",
            Wide(Tiles(ChromeIcon.Names.Keys, 89, name => new ChromeIcon { Kind = name, Stroke = T.TextRow, Width = 18, Height = 18 }))),
        new([typeof(FileGlyph)], "A kind of file, in its family's ink: code, assets, data or an archive.",
            Row("Selected", "On a selected row it takes the row's ink", Picked()),
            Wide(Tiles(FileGlyph.ByFileKind.Keys, 136, name => new FileGlyph { Kind = "file", FileKind = name, Width = 20, Height = 20 }))),
        new([typeof(EditionMark)], "A game's edition.",
            Wide(Tiles(GameCatalog.Editions.Select(edition => edition.Id), 200, name => new EditionMark { Edition = name, Width = 20, Height = 20 }, name => GameCatalog.Edition(name)! is { Title.Length: > 0 } edition ? $"{edition.Game.ShortTitle} {edition.Title}" : GameCatalog.Edition(name)!.Game.ShortTitle))),
        new([typeof(WeatherIcon)], "A weather, in colour.",
            Wide(Tiles(WeatherIcon.Names, 100, name => new WeatherIcon { IconName = name, Width = 28, Height = 28 }))),
    ];

    private static Border Picked() => new()
    {
        Background = T.Selection, CornerRadius = T.ItemCorner, Padding = new Thickness(10, 5), Child = new FileGlyph { Kind = "file", FileKind = "Drawable", Selected = true, Width = 16, Height = 16 },
    };

    private static WrapPanel Tiles(IEnumerable<string> names, double width, Func<string, Control> icon, Func<string, string>? said = null)
    {
        var panel = new WrapPanel { ItemSpacing = 4, LineSpacing = 10 };
        panel.Children.AddRange(names.Select(name => Tile(said?.Invoke(name) ?? name, width, icon(name))));
        return panel;
    }

    private static StackPanel Tile(string name, double width, Control icon)
    {
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        TextBlock label = InspectorParts.Line(T.UiFont, T.SmallFontSize, T.TextDim, text: name);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        var tile = new StackPanel { Width = width, Spacing = 5, Background = Brushes.Transparent, Children = { icon, label } };
        ThemedToolTip.Set(tile, name);
        return tile;
    }

    // Every line icon, several hundred: in rows made as they're scrolled to, and searched by name.
    private static StackPanel Found()
    {
        const double Each = 91;
        string[] names = [.. LucideIcons.Names];
        var search = new FlatTextField { Height = 28, LeadingIcon = "search", PlaceholderText = "Find an icon", Width = 240 };
        AutomationProperties.SetName(search, "Find an icon");
        TextBlock count = InspectorParts.Line(T.MonoFont, T.SmallFontSize, T.TextDim);
        var list = new ItemsControl
        {
            ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel()),
            ItemTemplate = new FuncDataTemplate<string[]>((row, _) =>
            {
                var line = new StackPanel { Orientation = Orientation.Horizontal, Height = 50 };
                line.Children.AddRange((row ?? []).Select(name => Tile(name, Each, new LucideIcon { IconName = name, Width = 20, Height = 20, Weight = 1.6, Stroke = T.TextRow })));
                return line;
            }),
        };
        int across = 9;
        string[] found = [];
        void Lay() => list.ItemsSource = found.Chunk(across).ToArray();
        void Find()
        {
            string typed = search.Text?.Trim() ?? "";
            found = [.. names.Where(name => name.Contains(typed, StringComparison.OrdinalIgnoreCase))];
            count.Text = $"{found.Length} icons";
            Lay();
        }
        search.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty)
                Find();
        };
        Find();
        ScrollViewer scroller = QuietScrollBar.In(new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = list, Height = 300, Margin = new Thickness(0, 12, 0, 0) });
        SmoothScrolling.Attach(scroller);
        // As many across as there's room for.
        scroller.SizeChanged += (_, e) =>
        {
            int fit = Math.Max(1, (int)((e.NewSize.Width - T.ScrollbarWidth) / Each));
            if (fit == across)
                return;
            across = fit;
            Lay();
        };
        return new StackPanel { Children = { Line(search, count), scroller } };
    }
}
