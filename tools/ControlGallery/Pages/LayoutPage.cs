using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Hikari;
using HikariHopper.Views;
using static HikariHopper.Gallery.Specimen;
using T = Hikari.Theme;

namespace HikariHopper.Gallery.Pages;

internal static class LayoutPage
{
    public static IReadOnlyList<Specimen> Build() =>
    [
        new([typeof(SettingsCard), typeof(SettingsRow)], "A group of settings on one card, a seam between each two. This gallery's own cards are these.",
            Row("Title and Detail", "The line under the title says what the setting does, or what it holds now", new OnOffSwitch { IsOn = true })),
        new([typeof(SettingsPage), typeof(SettingsSection)], "A page of settings: a section for each thing they're about, its card under its name. Where there's only one, it has none.",
            Wide(Page())),
        new([typeof(SideRail), typeof(SettingsGroupRow)], "The pages of a sheet or a window, down its left side: the one shown is raised.",
            Wide(Rail())),
        new([typeof(SectionHeading)], "What heads a section, in small capitals. Over what it names, never beside a field.",
            Row("Text", "", new SectionHeading { Text = "LIGHTING" })),
        new([typeof(SettingsPanelHeader)], "A panel's name, in a strip over it.",
            Wide(new SettingsPanelHeader { Label = "FOLDERS" })),
        new([typeof(InspectorSheet), typeof(InspectorFold), typeof(InspectorParts)], "What the Inspector shows of one thing: its name and what can be done to it, over labelled rows and sections that fold.",
            Wide(Inspector())),
        new([typeof(PanelList), typeof(FilterBar), typeof(PropertiesSplit)], "A list in a panel: a field over it that narrows it, rows made only as they come in sight, and under it, where there's something to say of the one picked, its properties.",
            Wide(Listed())),
        new([typeof(BottomDrawer)], "A panel that slides up from the foot of a view, whose top edge is dragged.",
            Wide(Drawer())),
        new([typeof(SplitViewHandle)], "The line between two panels, dragged to share the room out. Its line is a pixel, what takes the pointer eight.",
            Row("ShowsLineAtRest", "", Split(true)),
            Row("Only when pointed at", "Between panels a gutter already parts", Split(false))),
        new([typeof(QuietScrollBar), typeof(SmoothScrolling)], "A thin bar that widens under the pointer, and the wheel's glide, which springs back at either end.",
            Row("Vertical", "", Scroller("QuietScrollViewer", viewer => SmoothScrolling.Attach(viewer))),
            Row("Both", "", Scroller("QuietBothScrollViewer", viewer => SmoothScrolling.Attach(viewer), 420))),
        new([typeof(FlickScrolling)], "Dragging the content itself, which goes on by itself when let go of.",
            Row("Attach", "", Scroller("QuietScrollViewer", viewer => FlickScrolling.Attach(viewer)))),
        new([typeof(DottedRule)], "A line of dots on whole pixels.",
            Row("Horizontal", "", new DottedRule { Horizontal = true, Width = 200, VerticalAlignment = VerticalAlignment.Center }),
            Row("DotSize, Gap and DotColor", "", new DottedRule { Horizontal = true, Width = 200, Height = 2, DotSize = 2, Gap = 4, DotColor = T.Accent, VerticalAlignment = VerticalAlignment.Center }),
            Row("Vertical", "", new DottedRule { Height = 40 })),
        new([typeof(RoundedClip)], "Cuts what's in it to round corners, which a border's own don't do.",
            Row("Radius", "0, 6 and 20", Clip(0), Clip(6), Clip(20))),
        new([typeof(QtColumnLayout), typeof(QtTextMetrics)], "A column whose rows shrink together when they don't fit, and where one can take the room left. QtTextMetrics is the line height text fields are measured with.",
            Row("Spacing and FillHeight", "The middle one fills", Column(110)),
            Row("With less room", "", Column(64))),
    ];

    private static SettingsPage Page() => new()
    {
        Children =
        {
            new SettingsSection
            {
                Heading = "IMAGE",
                Rows = { new SettingsRow { Title = "Anti-aliasing", Actions = new OnOffSwitch { IsOn = true } }, new SettingsRow { Title = "Bloom", Actions = new OnOffSwitch() } },
            },
            new SettingsSection { Heading = "LIGHTING", Rows = { new SettingsRow { Title = "Shadows", Detail = "From the sun and the lamps", Actions = new OnOffSwitch { IsOn = true } } } },
        },
    };

    private static SideRail Rail()
    {
        var rail = new SideRail
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            Rows =
            {
                new SettingsGroupRow { Label = "Games", Icon = "box", Selected = true }, new SettingsGroupRow { Label = "Display", Icon = "monitor" },
                new SettingsGroupRow { Label = "World", Icon = "globe", Note = "soon", Available = false },
            },
        };
        rail.Chosen += row =>
        {
            rail.Selected = row;
            Events.Say($"SideRail.Chosen  {row.Label}");
        };
        return rail;
    }

    private static Border Inspector()
    {
        var name = InspectorParts.Kept("Name");
        name.Value = "prop_bench_01a";
        name.Edited += typed => name.Value = typed;
        var place = InspectorParts.Fields([.. Enumerable.Range(0, 3).Select(axis => new ScrubField([("XYZ"[axis..(axis + 1)], T.AxisInks[axis])], "0.00", .05f) { Height = 26, Value = axis * 12.5f })]);
        foreach (ScrubField field in place.Children.OfType<ScrubField>())
            field.Edited += (value, _) => field.Value = value;
        var sheet = new InspectorSheet("box", T.InkModel) { Title = "prop_bench_01a", Where = "in legion_square" };
        sheet.Tool("focus", "Go to it", () => Events.Say("InspectorSheet.Tool  Go to it"));
        sheet.Tool("trash-2", "Delete", () => Events.Say("InspectorSheet.Tool  Delete"));
        sheet.Body.Children.AddRange(
        [
            InspectorParts.Section("ENTITY"),
            InspectorParts.Row("Name", name, 200),
            InspectorParts.Caption("Position"),
            place,
            new InspectorFold("Flags", new StackPanel { Children = { new SquareCheckBox { Text = "Casts shadows", IsChecked = true }, new SquareCheckBox { Text = "Static" } } }) { IsOpen = true, Note = "1 on", Margin = new Thickness(0, 16, 0, 0) },
            new InspectorFold("Extensions", InspectorParts.Text("None")) { Note = "0" },
        ]);
        return new Border { Width = 296, HorizontalAlignment = HorizontalAlignment.Left, Background = T.SidebarBg, CornerRadius = T.ControlCorner, BorderBrush = T.BorderHard, BorderThickness = new Thickness(1), Child = sheet };
    }

    private static Border Listed()
    {
        string[] names = [.. Enumerable.Range(1, 400).Select(each => $"prop_bench_{each:000}")];
        TextBlock picked = InspectorParts.Line(T.MonoFont, T.FontSize, T.Text, FontWeight.Bold, names[0]);
        var list = new PanelList("Objects", () =>
        {
            TextBlock name = InspectorParts.Line(T.MonoFont, T.SmallFontSize, T.TextRow);
            var row = new Border { Height = 22, Padding = new Thickness(8, 0), CornerRadius = T.ItemCorner, Background = Brushes.Transparent, Child = name };
            row.DataContextChanged += (_, _) => name.Text = row.DataContext as string;
            row.PointerPressed += (_, _) => picked.Text = name.Text;
            return row;
        }) { Source = names };
        var bar = new FilterBar("Filter objects");
        bar.Typed += typed =>
        {
            string[] found = [.. names.Where(name => name.Contains(typed.Trim(), StringComparison.OrdinalIgnoreCase))];
            (list.Source, list.None) = (found, found.Length == 0 ? "No objects match" : "");
        };
        bar.Tool("plus", "Add objects", () => Events.Say("FilterBar.Tool  Add objects"));
        picked.Margin = new Thickness(12, 2);
        picked.VerticalAlignment = VerticalAlignment.Top;
        return new Border
        {
            Width = 296, Height = 300, HorizontalAlignment = HorizontalAlignment.Left, Background = T.AppBg, CornerRadius = T.ControlCorner, ClipToBounds = true,
            Child = new PropertiesSplit(bar, list, picked, new PropertiesHeight(80)),
        };
    }

    private static Border Drawer()
    {
        var drawer = new BottomDrawer(new Border { Background = T.SidebarBg, BorderBrush = T.BorderHard, BorderThickness = new Thickness(0, 1, 0, 0), Child = Middle("The drawer") }, 70);
        var open = new ChromeToolButton { Text = "Open or shut", Raised = true, Width = 104, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        open.Click += (_, _) => drawer.Show(!drawer.Shown, animate: true);
        drawer.Show(true, animate: false);
        DockPanel.SetDock(drawer, Dock.Bottom);
        return new Border { Height = 200, Background = T.AppBg, CornerRadius = T.ControlCorner, ClipToBounds = true, Child = new DockPanel { Children = { drawer, open } } };
    }

    private static TextBlock Middle(string text) => new() { Text = text, Foreground = T.TextDim, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

    private static Border Split(bool line)
    {
        static Border Side(string text) => new() { Background = T.PanelBg, Child = new TextBlock { Text = text, Foreground = T.TextDim, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        var grid = new Grid { Width = 320, Height = 70, ColumnDefinitions = new ColumnDefinitions { new(1, GridUnitType.Star) { MinWidth = 60 }, new(GridLength.Auto), new(1, GridUnitType.Star) { MinWidth = 60 } } };
        Border left = Side("Left"), right = Side("Right");
        var handle = new SplitViewHandle { ShowsLineAtRest = line };
        Grid.SetColumn(right, 2);
        Grid.SetColumn(handle, 1);
        // Over both, as what takes the pointer hangs over them.
        grid.Children.AddRange([left, right, handle]);
        return new Border { CornerRadius = T.ControlCorner, ClipToBounds = true, Child = grid };
    }

    private static Border Scroller(string theme, Action<ScrollViewer> attach, double width = double.NaN)
    {
        var lines = new StackPanel { Width = width, Background = Brushes.Transparent, Margin = new Thickness(10, 6) };
        for (int i = 1; i <= 30; i++)
            lines.Children.Add(InspectorParts.Line(T.MonoFont, T.SmallFontSize, T.TextDim, text: $"{i:00}  common/data/levels/gta5/example_{i:00}.ymap"));
        var viewer = new ScrollViewer
        {
            Theme = (ControlTheme)Application.Current!.FindResource(theme)!, Content = lines,
            HorizontalScrollBarVisibility = double.IsNaN(width) ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto,
        };
        attach(viewer);
        return new Border { Width = 320, Height = 120, Background = T.InsetBg, CornerRadius = T.ControlCorner, Child = viewer };
    }

    private static RoundedClip Clip(double radius) => new()
    {
        Radius = radius, Width = 72, Height = 48,
        Child = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), Children = { new Border { Background = T.Accent }, new Border { Background = T.Brass, [Grid.ColumnProperty] = 1 } } },
    };

    private static Border Column(double height)
    {
        static Border Bar(string text, IBrush fill) => new()
        {
            Height = 24, Background = fill, CornerRadius = T.InnerCorner,
            Child = new TextBlock { Text = text, FontSize = T.SmallFontSize, Foreground = T.TextRow, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        Border middle = Bar("FillHeight", T.HoverChrome);
        middle.Height = double.NaN;
        QtColumnLayout.SetFillHeight(middle, true);
        return new Border
        {
            Width = 200, Height = height, Padding = new Thickness(4), Background = T.InsetBg, CornerRadius = T.ControlCorner,
            Child = new QtColumnLayout { Spacing = 4, Children = { Bar("24", T.ChromeRaised), middle, Bar("24", T.ChromeRaised) } },
        };
    }
}
