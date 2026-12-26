using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

/// <summary>A number of an object's in the properties panel.</summary>
internal enum ObjectField
{
    PositionX,
    PositionY,
    PositionZ,
    RotationX,
    RotationY,
    RotationZ,
    ScaleXY,
    ScaleZ,
    Distance,
    Natural,
    Artificial,
}

/// <summary>
/// What the properties panel shows: of one object, or of several the numbers they share. A number that isn't in
/// <paramref name="Numbers"/> isn't known, or isn't the same for all of them.
/// </summary>
/// <param name="Name">The object's name, or how many there are.</param>
/// <param name="Where">The map it's in.</param>
internal sealed record ObjectSheet(string Name, string Where, IReadOnlyDictionary<ObjectField, float> Numbers)
{
    /// <summary>Its level of detail; empty when it isn't known.</summary>
    public string Level { get; init; } = "";

    /// <summary>What takes its place from afar, by name; null for nothing.</summary>
    public string? Parent { get; init; }

    /// <summary>Whether the game scales it: it keeps some at their own size.</summary>
    public bool Scales { get; init; } = true;

    /// <summary>Whether it's in a map that can be changed: one that isn't is only moved to look at.</summary>
    public bool InMap { get; init; } = true;
}

/// <summary>
/// The selected object's properties, down the world's right side: its name and map, with going to it, another like it
/// and deleting it; where it stands, how it's turned and scaled; how far it's seen from, and the light it takes. A
/// number is dragged sideways or typed, Tab going to the next one. With several selected a number is shown when they
/// share it, and typed, it's all of theirs.
/// </summary>
internal sealed class ObjectProperties : Border
{
    internal const double PanelWidth = 296;

    private static readonly IBrush XInk = new SolidColorBrush(Color.Parse("#E5534B"));
    private static readonly IBrush YInk = new SolidColorBrush(Color.Parse("#7BC96F"));
    private static readonly IBrush ZInk = new SolidColorBrush(Color.Parse("#5E8BD0"));

    private readonly Dictionary<ObjectField, ScrubField> fields = [];
    private readonly TextBlock name = Line(Ui.Theme.MonoFont, Ui.Theme.FontSize, Ui.Theme.Text, FontWeight.Bold);
    private readonly TextBlock where = Line(Ui.Theme.MonoFont, Ui.Theme.SmallFontSize, Ui.Theme.TextDim);
    private readonly TextBlock level = Line(Ui.Theme.MonoFont, Ui.Theme.SmallFontSize, Ui.Theme.TextRow);
    private readonly TextBlock parent = Line(Ui.Theme.MonoFont, Ui.Theme.SmallFontSize, Ui.Theme.TextRow);
    private readonly LucideIcon parentIcon = Icon("hh-low-detail", 13);
    private readonly Border parentWell;
    private readonly Control body, mapped;
    private readonly TextBlock unmapped, none;

    public ObjectProperties()
    {
        Width = PanelWidth;
        Background = Ui.Theme.SidebarBg;
        CornerRadius = Ui.Theme.PanelCorner;
        Margin = new Thickness(8);
        ClipToBounds = true;
        // Its tooltips can reach over the 3D view, a native window.
        WindowToolTip.SetIsEnabled(this, true);
        AutomationProperties.SetName(this, "Properties");

        Frame = Button("Go to it  F", () => FrameRequested?.Invoke());
        Copy = Button("Duplicate  Ctrl+D", () => CopyRequested?.Invoke());
        Delete = Button("Delete  Del", () => DeleteRequested?.Invoke());
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center,
            Children = { With(Frame, "focus"), With(Copy, "hh-duplicate"), With(Delete, "trash-2") },
        };
        DockPanel.SetDock(buttons, Dock.Right);
        LucideIcon box = Icon("box", 15);
        box.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(box, Dock.Left);
        var header = new Border
        {
            Height = 54,
            Padding = new Thickness(14, 0, 8, 0),
            BorderBrush = Ui.Theme.BorderHard,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = new DockPanel
            {
                Children = { box, buttons, new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Children = { name, where } } },
            },
        };
        DockPanel.SetDock(header, Dock.Top);

        parentIcon.HorizontalAlignment = HorizontalAlignment.Right;
        parentWell = Well(new Panel { Children = { parent, parentIcon } });
        parentWell.PointerPressed += (_, e) =>
        {
            if (!parentIcon.IsVisible || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;
            ParentRequested?.Invoke();
            e.Handled = true;
        };
        mapped = new StackPanel
        {
            Children =
            {
                Section("DISTANCE"),
                Row("Detail level", Well(level)),
                Row("Seen up to", Number(ObjectField.Distance, "Seen up to", "0.##", 1, " m")),
                Row("Low-detail parent", parentWell),
                Section("LIGHT"),
                Row("Natural light", Number(ObjectField.Natural, "Natural light", "0", 1, range: (0, 255), tip: "0 to 255. At 255 the game works out the light from where it stands.")),
                Row("Artificial light", Number(ObjectField.Artificial, "Artificial light", "0", 1, range: (0, 255), tip: "0 to 255. Used when the natural light is below 255.")),
            },
        };
        unmapped = Text("It isn’t in a map that can be changed: moving it is only to look, and isn’t saved.");
        unmapped.Margin = new Thickness(0, 18, 0, 0);
        var scroller = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = new StackPanel
            {
                // The scrollbar's gutter is the rest of the right one.
                Margin = new Thickness(14, 0, 14 - Ui.Theme.ScrollbarWidth, 14),
                Children =
                {
                    Section("PLACEMENT"),
                    Caption("Position"),
                    Fields(Axis(ObjectField.PositionX, "Position X", "0.00", .05f, ("X", XInk)), Axis(ObjectField.PositionY, "Position Y", "0.00", .05f, ("Y", YInk)),
                        Axis(ObjectField.PositionZ, "Position Z", "0.00", .05f, ("Z", ZInk))),
                    Caption("Rotation"),
                    Fields(Axis(ObjectField.RotationX, "Rotation X", "0.0", .5f, ("X", XInk)), Axis(ObjectField.RotationY, "Rotation Y", "0.0", .5f, ("Y", YInk)),
                        Axis(ObjectField.RotationZ, "Rotation Z", "0.0", .5f, ("Z", ZInk))),
                    Caption("Scale"),
                    Fields(Axis(ObjectField.ScaleXY, "Scale X and Y", "0.00", .005f, ("X", XInk), ("Y", YInk)), Axis(ObjectField.ScaleZ, "Scale Z", "0.00", .005f, ("Z", ZInk))),
                    mapped,
                    unmapped,
                },
            },
        };
        if (Application.Current?.TryGetResource("QuietScrollViewer", null, out object? theme) == true)
            scroller.Theme = (ControlTheme)theme!;
        SmoothScrolling.Attach(scroller);
        body = new DockPanel { Children = { header, scroller } };
        none = Text("Click something in the world to see where it stands, how far it’s seen from and its light.");
        none.Margin = new Thickness(14, 14);
        Child = new Panel { Children = { body, none } };

        // Tab goes on to the next number, open to type over; Enter and Escape give the keyboard back to the world.
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        Show(null);
    }

    /// <summary>A number is another: as it's dragged, and once typed.</summary>
    public event Action<ObjectField, float>? Edited;

    /// <summary>A drag or typing ended: what it did is to be kept.</summary>
    public event Action? Ended;

    /// <summary>Asks for what's selected to be gone to.</summary>
    public event Action? FrameRequested;

    /// <summary>Asks for another like what's selected.</summary>
    public event Action? CopyRequested;

    /// <summary>Asks for what's selected to be deleted.</summary>
    public event Action? DeleteRequested;

    /// <summary>Asks for what takes the selected object's place from afar to be selected.</summary>
    public event Action? ParentRequested;

    /// <summary>The keyboard goes back to the world.</summary>
    public event Action? Left;

    internal ChromeToolButton Frame { get; }

    internal ChromeToolButton Copy { get; }

    internal ChromeToolButton Delete { get; }

    /// <summary>What it shows now; null with nothing selected.</summary>
    internal ObjectSheet? Sheet { get; private set; }

    /// <summary>A number's field.</summary>
    internal ScrubField Field(ObjectField field) => fields[field];

    /// <summary>Ends what's being typed, keeping it: something else is about to be selected, or done to what is.</summary>
    internal void FinishTyping()
    {
        foreach (ScrubField field in fields.Values.Where(field => field.Typing).ToArray())
            field.FinishTyping(keep: true);
    }

    /// <summary>Shows an object, or several; none says how to pick one.</summary>
    public void Show(ObjectSheet? sheet)
    {
        Sheet = sheet;
        body.IsVisible = sheet is not null;
        none.IsVisible = sheet is null;
        if (sheet is null)
            return;
        name.Text = sheet.Name;
        where.Text = sheet.Where;
        ThemedToolTip.Set(name, sheet.Name);
        where.IsVisible = sheet.Where.Length > 0;
        foreach (var (field, box) in fields)
        {
            // What's being typed or dragged is the field's own.
            if (box.Typing || box.Dragging)
                continue;
            bool known = sheet.Numbers.TryGetValue(field, out float value);
            if (known)
                box.Value = value;
            box.Mixed = !known;
        }
        fields[ObjectField.ScaleXY].IsEnabled = fields[ObjectField.ScaleZ].IsEnabled = sheet.Scales;
        level.Text = sheet.Level.Length > 0 ? sheet.Level : "–";
        parent.Text = sheet.Parent ?? "None";
        parent.Foreground = sheet.Parent is null ? Ui.Theme.TextFaint : Ui.Theme.TextRow;
        parentIcon.IsVisible = sheet.Parent is not null;
        parentWell.Cursor = sheet.Parent is null ? null : new Cursor(StandardCursorType.Hand);
        ThemedToolTip.Set(parentWell, sheet.Parent is null ? "" : $"Select {sheet.Parent}");
        mapped.IsVisible = Copy.IsEnabled = Delete.IsEnabled = sheet.InMap;
        unmapped.IsVisible = !sheet.InMap;
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        ScrubField[] order = [.. fields.OrderBy(entry => entry.Key).Select(entry => entry.Value).Where(field => field.IsEffectivelyVisible && field.IsEffectivelyEnabled)];
        if (Array.FindIndex(order, field => field.Typing) is not (>= 0 and var at))
            return;
        if (e.Key == Key.Tab)
        {
            order[at].FinishTyping(keep: true);
            order[(at + (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? order.Length - 1 : 1)) % order.Length].StartTyping();
            e.Handled = true;
        }
        else if (e.Key is Key.Enter or Key.Escape)
        {
            // Once the field has taken it.
            Dispatcher.UIThread.Post(() => Left?.Invoke());
        }
    }

    // ---------------- Its parts ----------------

    private ScrubField Axis(ObjectField field, string label, string pattern, float step, params (string Letter, IBrush Ink)[] axis) => Number(field, label, pattern, step, axis: axis);

    private ScrubField Number(ObjectField field, string label, string pattern, float step, string unit = "", string tip = "", (string Letter, IBrush Ink)[]? axis = null, (float, float)? range = null)
    {
        var box = new ScrubField(axis ?? [], pattern, step, unit, range) { Height = 26 };
        AutomationProperties.SetName(box, label);
        if (tip.Length > 0)
            ThemedToolTip.Set(box, tip);
        box.Edited += (value, _) => Edited?.Invoke(field, value);
        box.Ended += () => Ended?.Invoke();
        fields[field] = box;
        return box;
    }

    // Fields side by side, as wide as each other.
    private static Grid Fields(params ScrubField[] boxes)
    {
        var grid = new Grid { ColumnSpacing = 4 };
        for (int i = 0; i < boxes.Length; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
            Grid.SetColumn(boxes[i], i);
            grid.Children.Add(boxes[i]);
        }
        return grid;
    }

    private static Grid Row(string label, Control value)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,142"), Height = 26, Margin = new Thickness(0, 6, 0, 0) };
        TextBlock text = Line(Ui.Theme.UiFont, Ui.Theme.FontSize, Ui.Theme.TextDim);
        text.Text = label;
        Grid.SetColumn(value, 1);
        grid.Children.Add(text);
        grid.Children.Add(value);
        return grid;
    }

    // A value that's only read: no well, so it doesn't look like one to type in; the parent's has its link.
    private static Border Well(Control child) => new() { Height = 26, Padding = new Thickness(8, 0), Background = Brushes.Transparent, Child = child };

    private static TextBlock Section(string text)
    {
        TextBlock line = Line(Ui.Theme.UiFont, Ui.Theme.SmallFontSize, Ui.Theme.TextDim, FontWeight.Bold);
        line.Text = text;
        line.LetterSpacing = .8;
        line.Margin = new Thickness(0, 16, 0, 2);
        return line;
    }

    private static TextBlock Caption(string text)
    {
        TextBlock line = Line(Ui.Theme.UiFont, Ui.Theme.FontSize, Ui.Theme.TextDim);
        line.Text = text;
        line.Margin = new Thickness(0, 8, 0, 4);
        return line;
    }

    private static TextBlock Text(string text) => new()
    {
        Text = text, FontFamily = Ui.Theme.UiFont, FontSize = Ui.Theme.FontSize, Foreground = Ui.Theme.TextDim, TextWrapping = TextWrapping.Wrap,
    };

    private static TextBlock Line(FontFamily font, double size, IBrush ink, FontWeight weight = FontWeight.Normal) => new()
    {
        FontFamily = font, FontSize = size, Foreground = ink, FontWeight = weight, TextTrimming = Ui.Theme.NameTrimming, VerticalAlignment = VerticalAlignment.Center,
    };

    private static LucideIcon Icon(string icon, double size) => new()
    {
        IconName = icon, Width = size, Height = size, Weight = 1.6, Stroke = Ui.Theme.TextDim, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
    };

    // A button with its icon over it.
    private static Panel With(ChromeToolButton button, string icon)
    {
        LucideIcon mark = Icon(icon, 15);
        mark.HorizontalAlignment = HorizontalAlignment.Center;
        button.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsEnabledProperty)
                mark.Opacity = button.IsEnabled ? 1 : .4;
        };
        return new Panel { Children = { button, mark } };
    }

    private static ChromeToolButton Button(string tip, Action click)
    {
        var button = new ChromeToolButton { Width = 28, Height = 28, Bordered = false, CornerRadius = Ui.Theme.ControlCorner };
        ThemedToolTip.Set(button, tip);
        AutomationProperties.SetName(button, tip.Split("  ")[0]);
        button.Click += (_, _) => click();
        return button;
    }
}
