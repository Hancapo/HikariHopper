using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using HikariHopper.Views;
using HikariHopper.Views.Controls;
using T = HikariHopper.Ui.Theme;

namespace HikariHopper.Gallery;

/// <summary>
/// The gallery: its pages in a sunken sidebar, as Settings has its groups, the chosen one beside it, and at its foot the
/// last thing a control said. What's typed over the pages finds a control by name in all of them.
/// </summary>
internal sealed class GalleryWindow : Window
{
    private readonly List<SettingsGroupRow> groups = [];
    private readonly Dictionary<GalleryPage, IReadOnlyList<Specimen>> built = [];
    private readonly StackPanel shown = new() { Margin = new Thickness(24, 20, 24 - T.ScrollbarWidth, 4) };
    private readonly TextBlock none = InspectorParts.Text("No control has this name");
    private readonly TextBlock said = InspectorParts.Line(T.MonoFont, T.SmallFontSize, T.TextDim, text: "Nothing used yet");
    private readonly SmoothScrolling wheel;

    public GalleryWindow()
    {
        (Width, Height, MinWidth, MinHeight) = (1120, 800, 820, 480);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaTitleBarHeightHint = T.MainTitleHeight;
        WindowDecorations = WindowDecorations.Full;
        WindowDecorationsTheme = (ControlTheme)Application.Current!.FindResource("NoDrawnDecorations")!;
        Background = T.WindowBg;
        (FontFamily, FontSize, Foreground) = (T.UiFont, T.FontSize, T.Text);
        Title = "HikariUI gallery";

        TitleBar = new WindowTitleBar
        {
            Height = T.MainTitleHeight, Background = T.ChromeBg, EmblemSize = 16, Seams = false, ControlWidth = T.MainCaptionWidth, TitleText = Title,
        };
        DockPanel.SetDock(TitleBar, Dock.Top);

        Search = new FlatTextField { Height = 28, LeadingIcon = "search", PlaceholderText = "Find a control", KeyCap = "Ctrl F", Margin = new Thickness(0, 0, 0, 10) };
        AutomationProperties.SetName(Search, "Find a control");
        Search.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty)
                Refresh();
        };
        var rail = new StackPanel { Spacing = 2, Children = { Search } };
        foreach (GalleryPage page in GalleryPage.All)
        {
            var group = new SettingsGroupRow { Label = page.Name, Icon = page.Icon };
            group.Chosen += (_, _) => Page = page;
            groups.Add(group);
            rail.Children.Add(group);
        }
        var sidebar = new Border { Width = 216, Padding = new Thickness(12, 16), Background = T.InsetBg, BorderBrush = T.BorderHard, BorderThickness = new Thickness(0, 0, 1, 0), Child = rail };
        DockPanel.SetDock(sidebar, Dock.Left);

        var foot = new Border { Height = T.StatusHeight, Padding = new Thickness(12, 0), Background = T.ChromeBg, BorderBrush = T.BorderHard, BorderThickness = new Thickness(0, 1, 0, 0), Child = said };
        DockPanel.SetDock(foot, Dock.Bottom);

        ScrollViewer scroller = QuietScrollBar.In(new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = shown });
        wheel = SmoothScrolling.Attach(scroller);
        // What a modal blurs and dims; the title bar stays live, as the app's does.
        var body = new DockPanel { Background = T.PanelBg, Children = { foot, sidebar, scroller } };
        ModalOverlay.SetIsBackdrop(body, true);
        Content = new DockPanel { Children = { TitleBar, body } };
        Refresh();
    }

    public WindowTitleBar TitleBar { get; }

    internal FlatTextField Search { get; }

    /// <summary>The page shown, once nothing's searched for.</summary>
    public GalleryPage Page
    {
        get;
        set
        {
            field = value;
            // Searching for nothing shows it.
            if (Search.Text is { Length: > 0 })
                Search.Text = "";
            else
                Refresh();
        }
    } = GalleryPage.All[0];

    /// <summary>The controls shown now.</summary>
    internal IEnumerable<Specimen> Shown => shown.Children.OfType<Specimen>();

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        Events.Said += Say;
    }

    protected override void OnClosed(EventArgs e)
    {
        Events.Said -= Say;
        base.OnClosed(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Key != Key.F || e.KeyModifiers != KeyModifiers.Control)
            return;
        Search.Focus();
        Search.SelectAll();
        e.Handled = true;
    }

    private void Say(string text) => said.Text = text;

    // Each page is made once, the first time it's looked at, and kept as it was left.
    private IReadOnlyList<Specimen> Of(GalleryPage page)
    {
        if (!built.TryGetValue(page, out IReadOnlyList<Specimen>? specimens))
            built[page] = specimens = page.Build();
        return specimens;
    }

    private void Refresh()
    {
        string typed = Search.Text?.Trim() ?? "";
        for (int i = 0; i < groups.Count; i++)
            groups[i].Selected = typed.Length == 0 && GalleryPage.All[i] == Page;
        shown.Children.Clear();
        shown.Children.AddRange(typed.Length == 0 ? Of(Page) : GalleryPage.All.SelectMany(Of).Where(specimen => specimen.Matches(typed)));
        if (shown.Children.Count == 0)
            shown.Children.Add(none);
        wheel.ScrollTo(0);
    }
}
