using System.ComponentModel;
using Avalonia.Controls;
using HikariHopper.ViewModels;

namespace HikariHopper.Views;

/// <summary>The explorer status bar (port of <c>StatusBar.qml</c>); its DataContext is the active tab's view model.</summary>
public partial class StatusBar : UserControl
{
    private ExplorerViewModel? bridge;

    public StatusBar()
    {
        InitializeComponent();
        FaceSwitch.Sides.Add(new Controls.SwitchSide { Icon = "folder", Width = 28, IconSize = 13, Label = "Files", ToolTip = "Files  F6" });
        FaceSwitch.Sides.Add(new Controls.SwitchSide { Icon = "globe", Width = 28, IconSize = 13, Label = "World", ToolTip = "World  F6" });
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
        Controls.ThemedToolTip.Set(TimeButton, "Time of day");
        Dial.Moved += hours => Bridge?.SetWorldHours(hours);
        timeBody = new Border { Padding = new Avalonia.Thickness(12, 10, 12, 12), Child = Dial };
        Avalonia.Automation.AutomationProperties.SetName(Dial, "Time of day");
        // The World side's toolbar, shown or hidden for every tab.
        ToolbarButton.Click += (_, _) => Core.WorldToolSettings.Toolbar = !Core.WorldToolSettings.Toolbar;
        Controls.ThemedToolTip.Set(ToolbarButton, "Toolbar  T");
        // The shelf of the world's objects, opened or closed for every tab.
        ObjectsButton.Click += (_, _) => Core.WorldToolSettings.Objects = !Core.WorldToolSettings.Objects;
        ObjectsButton.Width = WidthOf(ObjectsButton);
        Controls.ThemedToolTip.Set(ObjectsButton, "Objects  O");
        MapsButton.Click += (_, _) => Core.WorldToolSettings.Maps = !Core.WorldToolSettings.Maps;
        Controls.ThemedToolTip.Set(MapsButton, "Maps  M");
        PropertiesButton.Click += (_, _) => Core.WorldToolSettings.Properties = !Core.WorldToolSettings.Properties;
        Controls.ThemedToolTip.Set(PropertiesButton, "Properties  P");
        AttachedToVisualTree += (_, _) => Core.WorldToolSettings.Changed += Refresh;
        DetachedFromVisualTree += (_, _) => Core.WorldToolSettings.Changed -= Refresh;
        // GTA V's DLC level, in a menu above its button.
        LevelButton.Click += (_, _) => ToggleLevels();
        Controls.ThemedToolTip.Set(LevelButton, "DLC level");
        Refresh();
    }

    // How many of the levels' menu rows show at once; the rest scroll.
    private const int LevelRows = 11;

    private Controls.DropdownWindow? levelDropdown;
    private long levelClosedAt;

    /// <summary>The DLC levels' menu, while it's open.</summary>
    internal Controls.DropdownWindow? LevelMenu => levelDropdown;

    /// <summary>
    /// Opens the DLC levels' menu above their button (mockup A), or closes it: the base game, then each update in the
    /// order they came out (the latest is all DLC), the level shown ticked and scrolled to, each update by its name with its pack's folder beside it.
    /// Picking one shows the world at it.
    /// </summary>
    internal void ToggleLevels()
    {
        if (levelDropdown is not null)
        {
            levelDropdown.Close();
            return;
        }
        if (Ui.MotionClock.Since(levelClosedAt).TotalMilliseconds < 400 || Bridge is not { } model || model.WorldLevels.Count == 0)
            return;
        var rows = new StackPanel();
        PartsPanel.MenuRowItem? current = null;
        foreach (Core.WorldLevel level in model.WorldLevels)
        {
            bool shown = level == model.WorldLevel;
            var row = new PartsPanel.MenuRowItem(shown ? "check" : "", level.Name, level.Folder);
            row.Triggered += () =>
            {
                levelDropdown?.Close();
                model.SetWorldLevel(level);
            };
            rows.Children.Add(row);
            if (shown)
                current = row;
        }
        var body = new StackPanel
        {
            Margin = Ui.Theme.MenuInset,
            MinWidth = 300,
            Children =
            {
                new Controls.RetroMenuSection { Text = "DLC LEVEL" },
                new ScrollViewer
                {
                    // The app's own scrollbar, in its gutter beside the rows.
                    Theme = Avalonia.Application.Current?.FindResource("QuietScrollViewer") as Avalonia.Styling.ControlTheme,
                    // A size of its own, its rows' and the gutter's: the menu is placed above the button by the size it
                    // measures before it's shown, and a scroll viewer not yet shown measures none of its rows.
                    Width = MeasuredWidth(rows) + Ui.Theme.ScrollbarWidth,
                    Height = Math.Min(model.WorldLevels.Count, LevelRows) * Ui.Theme.MenuItemHeight,
                    Content = rows,
                },
            },
        };
        levelDropdown = Controls.DropdownWindow.OpenAbove(LevelWell, body, 4, right: true);
        if (levelDropdown is null)
            return;
        LevelButton.Sunken = true;
        // The level shown in the middle of the rows, once they're laid out.
        if (current is not null)
            Avalonia.Threading.Dispatcher.UIThread.Post(() => current.BringIntoView(
                new Avalonia.Rect(0, -(LevelRows / 2) * Ui.Theme.MenuItemHeight, current.Bounds.Width, LevelRows * Ui.Theme.MenuItemHeight)),
                Avalonia.Threading.DispatcherPriority.Loaded);
        levelDropdown.Closed += (_, _) =>
        {
            levelDropdown = null;
            levelClosedAt = Ui.MotionClock.Timestamp;
            LevelButton.Sunken = false;
        };
    }

    /// <summary>The World side's time of day, in its dropdown: a dial of the day, the sun or moon on it, in quarter hours.</summary>
    internal TimeDial Dial { get; } = new() { Width = 152, Height = 152 };

    private readonly Control timeBody;
    private Controls.DropdownWindow? timeDropdown;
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
        if (Ui.MotionClock.Since(timeClosedAt).TotalMilliseconds < 400)
            return;
        timeDropdown = Controls.DropdownWindow.OpenAbove(TimeWell, timeBody, 4, right: true);
        if (timeDropdown is null)
            return;
        TimeButton.Sunken = true;
        Dial.Focus();
        timeDropdown.Closed += (_, _) =>
        {
            timeDropdown = null;
            timeClosedAt = Ui.MotionClock.Timestamp;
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
            or nameof(ExplorerViewModel.WorldHours) or nameof(ExplorerViewModel.WorldLevel) or nameof(ExplorerViewModel.WorldLevels))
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
        ToolbarButton.Foreground = Core.WorldToolSettings.Toolbar ? Ui.Theme.Text : Ui.Theme.TextDim;
        bool maps = Core.WorldToolSettings.Maps;
        MapsWell.IsVisible = world && Bridge!.Maps is not null && Bridge.WorldReady;
        MapsButton.Raised = maps;
        MapsText.Foreground = MapsIcon.Stroke = maps ? Ui.Theme.Text : Ui.Theme.TextDim;
        bool properties = Core.WorldToolSettings.Properties;
        PropertiesWell.IsVisible = MapsWell.IsVisible;
        PropertiesButton.Raised = properties;
        PropertiesText.Foreground = PropertiesIcon.Stroke = properties ? Ui.Theme.Text : Ui.Theme.TextDim;
        bool objects = Core.WorldToolSettings.Objects;
        ObjectsWell.IsVisible = world && Bridge!.WorldIndex is { Objects.Count: > 0 };
        ObjectsButton.Raised = objects;
        ObjectsButton.Foreground = ObjectsIcon.Stroke = ObjectsChevron.Stroke = objects ? Ui.Theme.Text : Ui.Theme.TextDim;
        ObjectsChevron.IconName = objects ? "chevron-down" : "chevron-up";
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
            StatusDivider.IsVisible = StatusText.IsVisible = false;
            SelectionText.Text = "";
        }
    }

    // A button's fixed size of its own: as wide as its text, between the icon and the chevron.
    private static double WidthOf(Controls.ChromeToolButton button)
    {
        var text = new TextBlock { Text = button.Text, FontFamily = Ui.Theme.UiFont, FontSize = Ui.Theme.FontSize };
        text.Measure(Avalonia.Size.Infinity);
        return Math.Ceiling(text.DesiredSize.Width) + button.Padding.Left + button.Padding.Right;
    }

    /// <summary>"3 selected · 1.2 MB", or "" with nothing selected.</summary>
    public static string Selection(int count, string size) =>
        count == 0 ? "" : size.Length > 0 ? $"{count} selected · {size}" : $"{count} selected";
}
