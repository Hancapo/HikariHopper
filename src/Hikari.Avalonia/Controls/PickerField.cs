using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Hikari;

/// <summary>One of the things a <see cref="PickerField"/> lists: its name, its icon and that icon's colour, the rows' own for none.</summary>
internal sealed record PickerOption(string Text, string? Icon = null, IBrush? Ink = null);

/// <summary>
/// A well with what's chosen, that opens the list to choose from in a window of its own (<see cref="DropdownWindow"/>),
/// so it's drawn over the 3D view: a few with their icons, or many with a field to search them. It looks as a
/// <see cref="FlatComboBox"/> does, and Enter, Space, Down and F4 open it. One to look at has no arrow and doesn't open.
/// </summary>
internal sealed class PickerField : Border
{
    private static readonly IImmutableSolidColorBrush HoverWell = new ImmutableSolidColorBrush(Hikari.Theme.Lighter(Hikari.Theme.InsetBg.Color, 1.35));

    private readonly TextBlock text = new() { FontFamily = Hikari.Theme.UiFont, FontSize = Hikari.Theme.FontSize, Foreground = Hikari.Theme.Text, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock note = new() { FontFamily = Hikari.Theme.MonoFont, FontSize = Hikari.Theme.SmallFontSize, Foreground = Hikari.Theme.TextFaint, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
    private readonly LucideIcon arrow = new() { Width = 12, Height = 12, Weight = 1.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), IconName = "chevron-down" };
    private DropdownWindow? dropdown;
    private long closedAt;

    public PickerField()
    {
        Height = 26;
        Padding = new Thickness(7, 0);
        BorderThickness = new Thickness(1);
        CornerRadius = Hikari.Theme.ControlCorner;
        VerticalAlignment = VerticalAlignment.Center;
        FocusAdorner = null;
        DockPanel.SetDock(arrow, Dock.Right);
        DockPanel.SetDock(note, Dock.Right);
        Child = new DockPanel { Children = { arrow, note, text } };
        PointerEntered += (_, _) => Paint();
        PointerExited += (_, _) => Paint();
        PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;
            e.Handled = true;
            Focus();
            // The press on an open one has just closed its list.
            if (dropdown is null && Hikari.MotionClock.Since(closedAt).TotalMilliseconds > 300)
                Open();
            else
                dropdown?.Close();
        };
        KeyDown += (_, e) =>
        {
            if (Options.Count == 0 || IsOpen || e.Key is not (Key.Enter or Key.Space or Key.Down or Key.F4))
                return;
            e.Handled = true;
            Open();
        };
        GotFocus += (_, _) => Paint();
        LostFocus += (_, _) => Paint();
        Paint();
    }

    /// <summary>What there is to choose from; none to only look.</summary>
    public IReadOnlyList<PickerOption> Options
    {
        get;
        set
        {
            field = value;
            Paint();
        }
    } = [];

    /// <summary>What's chosen, whether or not it's one of <see cref="Options"/>.</summary>
    public string Text
    {
        get => text.Text ?? "";
        set
        {
            text.Text = value;
            AutomationProperties.SetName(this, value);
        }
    }

    /// <summary>What's said of it at its right: how many.</summary>
    public string Note
    {
        get => note.Text ?? "";
        set
        {
            note.Text = value;
            note.IsVisible = value.Length > 0;
        }
    }

    /// <summary>One was chosen: its place in <see cref="Options"/>.</summary>
    public event Action<int>? Picked;

    /// <summary>Its list opened or closed.</summary>
    public event Action? OpenChanged;

    public bool IsOpen => dropdown is not null;

    /// <summary>The list while it's open; for tests.</summary>
    internal PickerList? List { get; private set; }

    internal void Open()
    {
        if (Options.Count == 0 || dropdown is not null)
            return;
        var list = new PickerList(Options, Text);
        dropdown = DropdownWindow.OpenUnder(this, new ChoiceFrame(list) { Width = Bounds.Width }, 3);
        if (dropdown is not { } window)
            return;
        List = list;
        list.Picked += at =>
        {
            window.Close();
            if (Options[at].Text != Text)
                Picked?.Invoke(at);
        };
        window.Closed += (_, _) =>
        {
            (dropdown, List) = (null, null);
            closedAt = Hikari.MotionClock.Timestamp;
            Paint();
            OpenChanged?.Invoke();
        };
        list.Start();
        Paint();
        OpenChanged?.Invoke();
    }

    /// <summary>Closes its list, with nothing chosen.</summary>
    internal void Close() => dropdown?.Close();

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Close();
    }

    private void Paint()
    {
        bool opens = Options.Count > 0;
        arrow.IsVisible = opens;
        Focusable = opens;
        arrow.Stroke = opens && (IsPointerOver || IsOpen) ? Hikari.Theme.Text : Hikari.Theme.TextDim;
        Cursor = opens ? new Cursor(StandardCursorType.Hand) : null;
        Background = opens && IsPointerOver && !IsOpen ? HoverWell : Hikari.Theme.InsetBg;
        BorderBrush = IsOpen || IsFocused ? Hikari.Theme.BorderAccent : Brushes.Transparent;
    }
}

/// <summary>The list a <see cref="PickerField"/> opens, with a field to search it when it's long.</summary>
internal sealed class PickerList : UserControl
{
    private const double RowHeight = ChoiceRow.RowHeight;

    // More than this many are searched, and scrolled through a window of them.
    private const int Few = 12;

    private readonly IReadOnlyList<PickerOption> options;
    private readonly string chosen;
    private readonly ItemsControl list;
    private readonly SmoothScrolling wheel;
    private readonly TextBlock none = new()
    {
        Text = "Nothing matches", FontFamily = Hikari.Theme.UiFont, FontSize = Hikari.Theme.FontSize, Foreground = Hikari.Theme.TextFaint, Margin = new Thickness(8, 5), IsVisible = false,
    };
    private PickerOption[] shown;
    private PickerOption? at;

    public PickerList(IReadOnlyList<PickerOption> options, string chosen)
    {
        (this.options, this.chosen, shown) = (options, chosen, [.. options]);
        at = options.FirstOrDefault(option => option.Text == chosen);
        Background = Hikari.Theme.ChromeRaised;
        Focusable = true;
        FocusAdorner = null;
        list = new ItemsControl
        {
            ItemsSource = shown, ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel()),
            ItemTemplate = new FuncDataTemplate<PickerOption>((_, _) => new Row(this), supportsRecycling: true),
        };
        var scroller = QuietScrollBar.In(new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = list });
        wheel = SmoothScrolling.Attach(scroller);
        var body = new DockPanel();
        if (options.Count > Few)
        {
            Search = new FlatTextField { Height = 26, LeadingIcon = "search", PlaceholderText = "Search" };
            AutomationProperties.SetName(Search, "Search");
            var top = new Border { Padding = new Thickness(4), BorderBrush = Hikari.Theme.BorderHard, BorderThickness = ChoiceRow.Seam, Child = Search };
            DockPanel.SetDock(top, Dock.Top);
            body.Children.Add(top);
            // As tall with few found, so it stays put.
            scroller.Height = Few * RowHeight;
            Search.PropertyChanged += (_, e) =>
            {
                if (e.Property == TextBox.TextProperty)
                    Find();
            };
        }
        body.Children.Add(new Panel { Children = { scroller, none } });
        Content = body;
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
    }

    public event Action<int>? Picked;

    internal FlatTextField? Search { get; }

    /// <summary>Those listed; for tests.</summary>
    internal IReadOnlyList<PickerOption> Shown => shown;

    /// <summary>Takes the keyboard, with what's chosen in sight.</summary>
    public void Start()
    {
        UpdateLayout();
        if (Array.IndexOf(shown, at) is >= 0 and var place)
            wheel.EnsureVisible(place * RowHeight - RowHeight * (Few / 2), (place + 1) * RowHeight + RowHeight * (Few / 2 - 1));
        ((Control?)Search ?? this).Focus();
    }

    private void Find()
    {
        string typed = Search!.Text?.Trim() ?? "";
        // Those that start with it first.
        shown = [.. options.Where(option => option.Text.Contains(typed, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(option => option.Text.StartsWith(typed, StringComparison.OrdinalIgnoreCase))];
        at = typed.Length == 0 ? shown.FirstOrDefault(option => option.Text == chosen) : shown.FirstOrDefault();
        list.ItemsSource = shown;
        none.IsVisible = shown.Length == 0;
        wheel.EnsureVisible(0, RowHeight);
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        int now = Array.IndexOf(shown, at);
        switch (e.Key)
        {
            case Key.Down or Key.Up when shown.Length > 0:
                now = Math.Clamp(now + (e.Key == Key.Down ? 1 : -1), 0, shown.Length - 1);
                PointTo(shown[now]);
                wheel.EnsureVisible(now * RowHeight, (now + 1) * RowHeight);
                break;
            case Key.Enter when at is not null:
                Pick(at);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    internal void Pick(PickerOption option)
    {
        for (int i = 0; i < options.Count; i++)
            if (ReferenceEquals(options[i], option))
            {
                Picked?.Invoke(i);
                return;
            }
    }

    private void PointTo(PickerOption? option)
    {
        at = option;
        foreach (Control place in list.GetRealizedContainers())
            if (place is Avalonia.Controls.Presenters.ContentPresenter { Child: Row row })
                row.Refresh();
    }

    private sealed class Row : Border
    {
        private readonly PickerList owner;
        private readonly LucideIcon icon = new() { Width = 13, Height = 13, Weight = 1.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), IsVisible = false };
        private readonly TextBlock text = new() { FontFamily = Hikari.Theme.UiFont, FontSize = Hikari.Theme.FontSize, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };

        public Row(PickerList owner)
        {
            this.owner = owner;
            Height = RowHeight;
            Padding = new Thickness(7, 0);
            BorderThickness = ChoiceRow.Seam;
            BorderBrush = Hikari.Theme.BorderHard;
            DockPanel.SetDock(icon, Dock.Left);
            Child = new DockPanel { Children = { icon, text } };
            PointerMoved += (_, _) =>
            {
                if (DataContext is PickerOption option && !ReferenceEquals(owner.at, option))
                    owner.PointTo(option);
            };
            PointerPressed += (_, e) =>
            {
                if (DataContext is not PickerOption option || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                    return;
                e.Handled = true;
                owner.Pick(option);
            };
        }

        protected override void OnDataContextChanged(EventArgs e)
        {
            base.OnDataContextChanged(e);
            Refresh();
        }

        public void Refresh()
        {
            if (DataContext is not PickerOption option)
                return;
            bool chosen = option.Text == owner.chosen, pointed = ReferenceEquals(owner.at, option);
            icon.IsVisible = option.Icon is not null;
            icon.IconName = option.Icon ?? "";
            icon.Stroke = chosen ? Hikari.Theme.Text : option.Ink ?? Hikari.Theme.TextDim;
            text.Text = option.Text;
            text.Foreground = chosen || pointed ? Hikari.Theme.Text : Hikari.Theme.TextRow;
            Background = ChoiceRow.Fill(chosen, pointed);
            AutomationProperties.SetName(this, option.Text);
        }
    }
}
