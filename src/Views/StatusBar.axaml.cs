using System.ComponentModel;
using Avalonia.Controls;
using Hikari;
using HikariHopper.ViewModels;

namespace HikariHopper.Views;

/// <summary>The explorer status bar (port of <c>StatusBar.qml</c>); its DataContext is the active tab's view model.</summary>
public partial class StatusBar : UserControl
{
    private ExplorerViewModel? bridge;

    public StatusBar()
    {
        InitializeComponent();
        FaceSwitch.Sides.Add(new Hikari.SwitchSide { Icon = "folder", Width = 28, IconSize = 13, Label = "Files", ToolTip = "Files" });
        FaceSwitch.Sides.Add(new Hikari.SwitchSide { Icon = "globe", Width = 28, IconSize = 13, Label = "World", ToolTip = "World" });
        FaceSwitch.RefreshSides();
        FaceSwitch.SideRequested += (_, index) =>
        {
            if (index == 1)
                Bridge?.ShowWorld();
            else
                Bridge?.ShowFiles();
        };
        Avalonia.Automation.AutomationProperties.SetName(FaceSwitch, "Files or world");
        // The World side's time of day, on a dial of the day above its button, as the model viewer has it.
        TimeButton.Click += (_, _) => ToggleTime();
        Hikari.ThemedToolTip.Set(TimeButton, "Time of day");
        Dial.Moved += hours => Bridge?.SetWorldHours(hours);
        timeBody = new Border { Padding = new Avalonia.Thickness(12, 10, 12, 12), Child = Dial };
        Avalonia.Automation.AutomationProperties.SetName(Dial, "Time of day");
        // The World side's toolbar, shown or hidden for every tab.
        ToolbarButton.Click += (_, _) => Core.WorldToolSettings.Toolbar = !Core.WorldToolSettings.Toolbar;
        Hikari.ThemedToolTip.Set(ToolbarButton, "Toolbar");
        AttachedToVisualTree += (_, _) => Core.WorldToolSettings.Changed += Refresh;
        DetachedFromVisualTree += (_, _) => Core.WorldToolSettings.Changed -= Refresh;
        // GTA V's DLC level, in a menu above its button.
        LevelButton.Click += (_, _) => ToggleLevels();
        Hikari.ThemedToolTip.Set(LevelButton, "DLC level");
        Refresh();
    }

    // How many of the levels' menu rows show at once; the rest scroll.
    private const int LevelRows = 11;

    private Hikari.DropdownWindow? levelDropdown;
    private long levelClosedAt;

    /// <summary>The DLC levels' menu, while it's open.</summary>
    internal Hikari.DropdownWindow? LevelMenu => levelDropdown;

    /// <summary>
    /// Opens the DLC levels' menu above their button (mockup A), or closes it: the base game, then each update in the
    /// order they came out (the latest is all DLC), the level shown lit and scrolled to, each update by its name with its pack's folder beside it.
    /// Picking one shows the world at it.
    /// </summary>
    internal void ToggleLevels()
    {
        if (levelDropdown is not null)
        {
            levelDropdown.Close();
            return;
        }
        if (Hikari.MotionClock.Since(levelClosedAt).TotalMilliseconds < 400 || Bridge is not { } model || model.WorldLevels.Count == 0)
            return;
        var rows = new StackPanel();
        Hikari.ChoiceRow? current = null;
        foreach (Core.WorldLevel level in model.WorldLevels)
        {
            bool shown = level == model.WorldLevel;
            var row = new Hikari.ChoiceRow(level.Name, shown, level.Folder);
            row.Triggered += () =>
            {
                levelDropdown?.Close();
                model.SetWorldLevel(level);
            };
            rows.Children.Add(row);
            if (shown)
                current = row;
        }
        var body = new ScrollViewer
        {
            // The app's own scrollbar, in its gutter beside the rows.
            Theme = Avalonia.Application.Current?.FindResource("QuietScrollViewer") as Avalonia.Styling.ControlTheme,
            Background = Hikari.Theme.ChromeRaised,
            // A size of its own, its rows' and the gutter's: the list is placed above the button by the size it
            // measures before it's shown, and a scroll viewer not yet shown measures none of its rows.
            Width = Math.Max(300, MeasuredWidth(rows) + Hikari.Theme.ScrollbarWidth),
            Height = Math.Min(model.WorldLevels.Count, LevelRows) * Hikari.ChoiceRow.RowHeight,
            Content = rows,
        };
        levelDropdown = Hikari.DropdownWindow.OpenAbove(LevelWell, new Hikari.ChoiceFrame(body), 3, right: true);
        if (levelDropdown is null)
            return;
        LevelButton.Sunken = true;
        // The level shown in the middle of the rows, once they're laid out.
        if (current is not null)
            Avalonia.Threading.Dispatcher.UIThread.Post(() => current.BringIntoView(
                new Avalonia.Rect(0, -(LevelRows / 2) * Hikari.ChoiceRow.RowHeight, current.Bounds.Width, LevelRows * Hikari.ChoiceRow.RowHeight)),
                Avalonia.Threading.DispatcherPriority.Loaded);
        levelDropdown.Closed += (_, _) =>
        {
            levelDropdown = null;
            levelClosedAt = Hikari.MotionClock.Timestamp;
            LevelButton.Sunken = false;
        };
    }

    /// <summary>The World side's time of day, in its dropdown: a dial of the day, the sun or moon on it, in quarter hours.</summary>
    internal TimeDial Dial { get; } = new() { Width = 152, Height = 152 };

    private readonly Control timeBody;
    private Hikari.DropdownWindow? timeDropdown;
    private long timeClosedAt;

    /// <summary>Whether the time of day's dropdown is open.</summary>
    internal bool TimeOpen => timeDropdown is not null;

    /// <summary>
    /// Opens the time of day's dial above its button, a window of its own so the world's viewport doesn't cover it, or
    /// closes it; the button sits sunken while it is open, and the dial takes the keyboard.
    /// </summary>
    internal void ToggleTime()
    {
        if (timeDropdown is not null)
        {
            timeDropdown.Close();
            return;
        }
        // The press on the button that just closed it, by taking the keyboard from it, doesn't open it again.
        if (Hikari.MotionClock.Since(timeClosedAt).TotalMilliseconds < 400)
            return;
        timeDropdown = Hikari.DropdownWindow.OpenAbove(TimeWell, timeBody, 4, right: true);
        if (timeDropdown is null)
            return;
        TimeButton.Sunken = true;
        Dial.Focus();
        timeDropdown.Closed += (_, _) =>
        {
            timeDropdown = null;
            timeClosedAt = Hikari.MotionClock.Timestamp;
            TimeButton.Sunken = false;
        };
    }

    private static double MeasuredWidth(Control rows)
    {
        rows.Measure(Avalonia.Size.Infinity);
        return Math.Ceiling(rows.DesiredSize.Width);
    }

    /// <summary>The status message shown after the count, or "" when there is none worth showing.</summary>
    public string VisibleStatus => StatusText.IsVisible ? StatusText.Text ?? "" : "";

    private ExplorerViewModel? Bridge => DataContext as ExplorerViewModel;

    /// <summary>
    /// The load confirmation only repeats what the game's well already says, so it is not shown; every
    /// other message is.
    /// </summary>
    public static bool StatusWorthShowing(string status, string edition) =>
        status.Length > 0 && (edition.Length == 0 || status != $"Loaded {edition}");

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (bridge is not null)
            bridge.PropertyChanged -= OnBridgePropertyChanged;
        bridge = Bridge;
        if (bridge is not null)
            bridge.PropertyChanged += OnBridgePropertyChanged;
        Refresh();
    }

    private void OnBridgePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ExplorerViewModel.Status) or nameof(ExplorerViewModel.GameEdition)
            or nameof(ExplorerViewModel.SelectionCount) or nameof(ExplorerViewModel.SelectedSize) or nameof(ExplorerViewModel.InWorld)
            or nameof(ExplorerViewModel.HasWorld) or nameof(ExplorerViewModel.ShowsItemCount) or nameof(ExplorerViewModel.HasWorkspace)
            or nameof(ExplorerViewModel.WorldHours) or nameof(ExplorerViewModel.WorldLevel) or nameof(ExplorerViewModel.WorldLevels)
            or nameof(ExplorerViewModel.MapsNote))
            Refresh();
    }

    private void Refresh()
    {
        string edition = Bridge?.GameEdition ?? "";
        bool status = StatusWorthShowing(Bridge?.Status ?? "", edition);
        Edition.IsVisible = edition.Length > 0;
        EditionMark.Edition = Bridge?.GameEditionId ?? "";
        // Without a game's well the count starts the line, at the bar's own margin.
        Count.Margin = new Avalonia.Thickness(Edition.IsVisible ? 0 : 6, 0, 0, 0);
        StatusDivider.IsVisible = StatusText.IsVisible = status;
        SelectionText.Text = Selection(Bridge?.SelectionCount ?? 0, Bridge?.SelectedSize ?? "");
        // The tab's sides, for a game with a world; on its World side, what the world shows in the count's place, and
        // nothing of the files'.
        bool world = Bridge?.InWorld == true;
        FaceSwitch.IsVisible = Bridge?.HasWorld == true;
        FaceSwitch.SelectedIndex = world ? 1 : 0;
        ItemCountText.IsVisible = Bridge?.ShowsItemCount == true && !world;
        WorldText.IsVisible = world;
        TimeWell.IsVisible = world;
        ToolbarWell.IsVisible = world;
        ToolbarButton.Raised = Core.WorldToolSettings.Toolbar;
        ToolbarButton.Foreground = Core.WorldToolSettings.Toolbar ? Hikari.Theme.Text : Hikari.Theme.TextDim;
        if (!world)
            timeDropdown?.Close();
        // The DLC level, for a world that has them (GTA V's), once its first index found them.
        bool levels = world && Bridge!.WorldLevels.Count > 0;
        LevelWell.IsVisible = levels;
        LevelButton.Text = levels ? Bridge!.WorldLevel?.Name ?? "" : "";
        LevelButton.Width = WidthOf(LevelButton);
        if (!levels)
            levelDropdown?.Close();
        float hours = Bridge?.WorldHours ?? Rendering.DayCycle.DefaultHours;
        TimeButton.Text = TimeDial.Clock(hours);
        Dial.Hours = TimeGlyph.Hours = hours;
        if (world)
        {
            StatusText.IsVisible = false;
            SelectionText.Text = "";
        }
        string note = Bridge?.MapsNote ?? "";
        MapsText.IsVisible = world && note.Length > 0;
        if (world)
            StatusDivider.IsVisible = MapsText.IsVisible;
        MapsText.Foreground = Bridge?.MapsFailed == true ? Hikari.Theme.Error : Hikari.Theme.TextRow;
        Hikari.ThemedToolTip.Set(MapsText, note);
    }

    // A button's fixed size of its own: as wide as its text, between the icon and the chevron.
    private static double WidthOf(Hikari.ChromeToolButton button)
    {
        var text = new TextBlock { Text = button.Text, FontFamily = Hikari.Theme.UiFont, FontSize = Hikari.Theme.FontSize };
        text.Measure(Avalonia.Size.Infinity);
        return Math.Ceiling(text.DesiredSize.Width) + button.Padding.Left + button.Padding.Right;
    }

    /// <summary>"3 selected · 1.2 MB", or "" with nothing selected.</summary>
    public static string Selection(int count, string size) =>
        count == 0 ? "" : size.Length > 0 ? $"{count} selected · {size}" : $"{count} selected";
}
