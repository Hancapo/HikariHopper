using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using FiveFury.Drawables;
using HikariHopper.Rendering;
using HikariHopper.Views.Controls;
using HikariHopper.Games.Gta5.Rendering;

namespace HikariHopper.Views;

/// <summary>
/// A number of a shader value: dragged sideways it changes as it goes (Shift for fine steps), and clicked it opens for
/// typing, Enter or leaving it to keep what was typed, Escape to drop it. On its own it is a slider's well, its fill
/// showing where the number sits in <see cref="Range"/>; in a vector it is a segment of the vector's joined well.
/// </summary>
internal sealed class ScrubField : Border
{
    private static readonly IBrush HoverWell = new ImmutableSolidColorBrush(Ui.Theme.Lighter(Ui.Theme.InsetBg.Color, 1.35));
    private static readonly IBrush Fill = new ImmutableSolidColorBrush(Ui.Theme.Accent.Color, .32);

    private readonly TextBlock text;
    private readonly Grid body;
    private readonly Border fill;
    private TextBox? editor;
    // What the field opened with for typing, and whether anything was typed in it since.
    private string shownText = "";
    private bool retyped;
    private Point? pressedAt;
    private float pressedValue;
    private bool dragging;
    private float value;

    /// <param name="segment">Whether it is a segment of a vector's well, which draws the well: no well, no fill, numbers shortened.</param>
    public ScrubField(bool segment = false)
    {
        Segment = segment;
        Height = 19;
        CornerRadius = segment ? default : Ui.Theme.InnerCorner;
        ClipToBounds = true;
        Background = segment ? Brushes.Transparent : Ui.Theme.InsetBg;
        Cursor = new Cursor(StandardCursorType.SizeWestEast);
        text = new TextBlock
        {
            FontFamily = Ui.Theme.MonoFont,
            FontSize = Ui.Theme.SmallFontSize,
            Foreground = Ui.Theme.TextRow,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        fill = new Border { Background = Fill, IsHitTestVisible = false };
        body = new Grid { ColumnDefinitions = new ColumnDefinitions("0*,1*") };
        body.Children.Add(fill);
        Grid.SetColumnSpan(text, 2);
        body.Children.Add(text);
        Child = body;
        PointerEntered += (_, _) => Paint();
        PointerExited += (_, _) => Paint();
    }

    /// <summary>
    /// A number of an object's, in a well of its own: after the letters of its axis, if it has one, shown as
    /// <paramref name="pattern"/> has it before its <paramref name="unit"/>, and dragged by <paramref name="step"/> a pixel.
    /// With a <paramref name="range"/> it's a slider: its fill's end follows the pointer, and stops at either end.
    /// </summary>
    public ScrubField(IReadOnlyList<(string Letter, IBrush Ink)> axis, string pattern, float step, string unit = "", (float Min, float Max)? range = null) : this()
    {
        (this.pattern, this.step, this.unit, Range) = (pattern, step, unit, range);
        text.Margin = new Thickness(8, 0);
        text.HorizontalAlignment = range is not null ? HorizontalAlignment.Center : axis.Count > 0 ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        if (axis.Count == 0)
            return;
        letters = new TextBlock
        {
            FontFamily = Ui.Theme.MonoFont, FontSize = Ui.Theme.SmallFontSize, Margin = new Thickness(8, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
        };
        foreach (var (letter, ink) in axis)
            letters.Inlines!.Add(new Avalonia.Controls.Documents.Run(letter) { Foreground = ink });
        Grid.SetColumnSpan(letters, 2);
        body.Children.Add(letters);
    }

    private readonly TextBlock? letters;
    private readonly string? pattern;
    private readonly float? step;
    private readonly bool tight;

    /// <summary>Whether it's one of three in a narrow row: nearer its well's sides, and a long number shown with fewer decimals.</summary>
    public bool Tight
    {
        get => tight;
        init
        {
            tight = value;
            text.Margin = new Thickness(value ? 5 : 8, 0);
            letters?.Margin = text.Margin;
        }
    }

    // As many characters as there's room for.
    private const int TightRoom = 6;

    private static string Fitted(string shown, float number)
    {
        int point = shown.IndexOf('.');
        if (shown.Length > TightRoom && point >= 0)
            shown = number.ToString("0." + new string('#', Math.Max(0, TightRoom - point - 1)), CultureInfo.InvariantCulture);
        return shown.All(each => each is '-' or '0' or '.') ? "0" : shown;
    }

    private readonly string unit = "";
    private bool mixed;

    /// <summary>Whether what it's for has more than one number, or one that isn't known: none is shown, and one can only be typed.</summary>
    public bool Mixed
    {
        get => mixed;
        set
        {
            if (mixed == value)
                return;
            mixed = value;
            text.Text = value ? "–" : Shown(this.value);
            fill.Opacity = value ? 0 : 1;
            Cursor = new Cursor(value ? StandardCursorType.Ibeam : StandardCursorType.SizeWestEast);
        }
    }

    /// <summary>Whether it's being dragged.</summary>
    public bool Dragging => dragging;

    private string Shown(float number) => pattern is null ? Segment ? Short(number) : Format(number)
        : tight ? Fitted(number.ToString(pattern, CultureInfo.InvariantCulture), number) : number.ToString(pattern, CultureInfo.InvariantCulture) + unit;

    /// <summary>Whether it is a segment of a vector's joined well.</summary>
    public bool Segment { get; }

    /// <summary>What the fill spans, for a slider; none for a segment.</summary>
    public (float Min, float Max)? Range { get; set; }

    /// <summary>Whether a slider's every step multiplies the number rather than adding to it, for one from very small to very large.</summary>
    public bool Logarithmic { get; init; }

    // Where a number is along the slider, 0 to 1, and the number there.
    private static double Along((float Min, float Max) range, float value, bool logarithmic) =>
        logarithmic ? Math.Log(Math.Max(value, range.Min) / range.Min) / Math.Log(range.Max / range.Min) : (value - range.Min) / (range.Max - range.Min);

    /// <summary>How far a drag can take the number, for one that isn't a slider.</summary>
    public (float Least, float Most)? Limits { get; init; }

    /// <summary>The number shown.</summary>
    public float Value
    {
        get => value;
        set
        {
            // Unchanged, it is left as it is: a drag refreshes every field at each step.
            if (value == this.value && text.Text is not null)
                return;
            this.value = value;
            text.Text = mixed ? "–" : Shown(value);
            if (Segment)
                ThemedToolTip.Set(this, Format(value));
            double at = Range is { } range && range.Max > range.Min ? Math.Clamp(Along(range, value, Logarithmic), 0, 1) : 0;
            body.ColumnDefinitions[0].Width = new GridLength(at, GridUnitType.Star);
            body.ColumnDefinitions[1].Width = new GridLength(1 - at, GridUnitType.Star);
            fill.IsVisible = at > 0;
        }
    }

    /// <summary>Whether it differs from the file's: its number in full ink.</summary>
    public bool Changed
    {
        set
        {
            IBrush ink = value ? Ui.Theme.Text : Ui.Theme.TextRow;
            if (text.Foreground != ink)
                text.Foreground = ink;
        }
    }

    /// <summary>The number changed, by a drag or by typing; <c>Continuing</c> while a drag goes on after its first step.</summary>
    public event Action<float, bool>? Edited;

    /// <summary>A drag or a typed number ended.</summary>
    public event Action? Ended;

    /// <summary>The field opened for typing: the keyboard is needed in its window.</summary>
    public event Action? TypingStarted;

    /// <summary>Typing ended: the keyboard can go back.</summary>
    public event Action? TypingEnded;

    /// <summary>Whether it is open for typing.</summary>
    public bool Typing => editor is not null;

    /// <summary>A number as a slider shows it: up to four decimals, no trailing zeros.</summary>
    internal static string Format(float value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    /// <summary>
    /// A number as a vector's segment shows it, to fit: two decimals (three for one under a hundredth, so it doesn't
    /// read as nothing), without the leading zero: .23, -.5, .001.
    /// </summary>
    internal static string Short(float value)
    {
        string shown = value.ToString(value != 0 && Math.Abs(value) < .01f ? "0.###" : "0.##", CultureInfo.InvariantCulture);
        return shown.StartsWith("0.", StringComparison.Ordinal) ? shown[1..] : shown.StartsWith("-0.", StringComparison.Ordinal) ? "-" + shown[2..] : shown;
    }

    /// <summary>How much a pixel of drag changes a number: a hundredth of it, at least a thousandth; Shift a tenth of that.</summary>
    internal static float Step(float from, bool fine) => Math.Max(Math.Abs(from) * .01f, .001f) * (fine ? .1f : 1);

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (editor is not null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        pressedAt = e.GetPosition(this);
        pressedValue = value;
        dragging = false;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (pressedAt is not { } from || mixed)
            return;
        double dx = e.GetPosition(this).X - from.X;
        if (!dragging && Math.Abs(dx) < 3)
            return;
        bool first = !dragging;
        dragging = true;
        Drag((float)dx, (e.KeyModifiers & KeyModifiers.Shift) != 0, !first);
    }

    /// <summary>Changes the number by a drag of <paramref name="dx"/> pixels from where it was pressed.</summary>
    internal void Drag(float dx, bool fine, bool continuing)
    {
        float next = pressedValue + dx * (step is { } own ? own * (fine ? .1f : 1) : Step(pressedValue, fine));
        // Rounded to what a slider shows, so a drag back lands where it started.
        next = float.Parse(Format(next), CultureInfo.InvariantCulture);
        if (Limits is var (lowest, highest))
            next = Math.Clamp(next, lowest, highest);
        if (step is not null && Range is var (least, most))
        {
            float across = (Bounds.Width > 0 ? dx / (float)Bounds.Width : 0) * (fine ? .1f : 1);
            float moved = Logarithmic ? Math.Clamp(pressedValue, least, most) * MathF.Pow(most / least, across) : pressedValue + (most - least) * across;
            next = float.Parse(Math.Clamp(moved, least, most).ToString(pattern, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        }
        Value = next;
        Edited?.Invoke(next, continuing);
    }

    /// <summary>Starts a drag from the number shown, as a press does.</summary>
    internal void BeginDrag() => pressedValue = value;

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (pressedAt is null)
            return;
        pressedAt = null;
        e.Pointer.Capture(null);
        if (dragging)
        {
            dragging = false;
            Ended?.Invoke();
        }
        else
            StartTyping();
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (pressedAt is null)
            return;
        pressedAt = null;
        if (dragging)
        {
            dragging = false;
            Ended?.Invoke();
        }
    }

    /// <summary>Opens the number for typing, all of it selected.</summary>
    internal void StartTyping()
    {
        if (editor is not null)
            return;
        shownText = mixed ? "" : Format(value);
        var box = editor = new TextBox
        {
            Text = shownText,
            FontFamily = Ui.Theme.MonoFont,
            FontSize = Ui.Theme.SmallFontSize,
            Foreground = Ui.Theme.Text,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(2, 0),
            MinHeight = 0,
            MinWidth = 0,
            VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = step is null ? HorizontalAlignment.Center : text.HorizontalAlignment,
        };
        // The field's own well is round it: the theme's, for a box of its own, would cover it.
        foreach (string state in new[] { "", "PointerOver", "Focused" })
            editor.Resources["TextControlBackground" + state] = Brushes.Transparent;
        editor.Resources["TextControlBorderThemeThicknessFocused"] = new Thickness(0);
        if (step is not null)
            editor.Padding = new Thickness(tight ? 4 : 7, 1, tight ? 4 : 7, 0);
        editor.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Escape)
            {
                FinishTyping(e.Key == Key.Enter);
                e.Handled = true;
            }
        };
        editor.LostFocus += (_, _) => FinishTyping(true);
        // Typed over, even with the same text, it is what was asked for: a number shown as 0 typed as 0 is 0.
        retyped = false;
        editor.AddHandler(TextInputEvent, (_, _) => retyped = true, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        editor.AddHandler(KeyDownEvent, (_, e) => retyped |= e.Key is Key.Back or Key.Delete
            || e.Key is Key.V or Key.X && (e.KeyModifiers & KeyModifiers.Control) != 0, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        editor.PropertyChanged += (_, e) => retyped |= e.Property == TextBox.TextProperty;
        Child = editor;
        Cursor = null;
        Paint();
        TypingStarted?.Invoke();
        // Another field open for typing closes as this one takes the focus, and what that does can close this one too.
        box.Focus();
        box.SelectAll();
    }

    /// <summary>Closes the field, keeping the number typed when <paramref name="keep"/> and it is one.</summary>
    internal void FinishTyping(bool keep)
    {
        if (editor is not { } open)
            return;
        editor = null;
        string typed = (open.Text ?? "").Trim().Replace(',', '.');
        Child = body;
        Cursor = new Cursor(mixed ? StandardCursorType.Ibeam : StandardCursorType.SizeWestEast);
        Paint();
        // Left as it opened, it isn't typed: the number shown is rounded, and kept it would change the value.
        if (keep && (retyped || typed != shownText)
            && float.TryParse(typed, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) && float.IsFinite(parsed)
            && (mixed || parsed != value))
        {
            Mixed = false;
            Value = parsed;
            Edited?.Invoke(parsed, false);
        }
        Ended?.Invoke();
        TypingEnded?.Invoke();
    }

    /// <summary>The number as shown, for tests.</summary>
    internal string Text => text.Text ?? "";

    /// <summary>The open field's text box, for tests.</summary>
    internal TextBox? Editor => editor;

    // The well brightens under the pointer, as the app's fields do, and takes the accent's border while typing.
    private void Paint()
    {
        Background = editor is not null || IsPointerOver ? HoverWell : Segment ? Brushes.Transparent : Ui.Theme.InsetBg;
        BorderBrush = editor is not null ? Ui.Theme.BorderAccent : null;
        BorderThickness = new Thickness(editor is not null ? 1 : 0);
    }
}

/// <summary>
/// The values of the shader entry a picked geometry is drawn with, in a card over the view's top left: in groups that
/// fold (the rarely used ones folded to start with, and as left after that), with readable names. A number is a slider
/// to drag or type, a vector one joined well, a colour has its swatch, and a vehicle's paint slot is named and picked
/// from a list. A change is drawn as it is made; a value that differs from the file's has a reset, and Reset all puts
/// back every one. Textures and the shader itself aren't edited here.
/// </summary>
internal sealed class ShaderValuesCard : Border
{
    // The card's width, the room a value's control has, and the room of a colour's numbers beside its swatch.
    private const double CardWidth = 300, ControlWidth = 140, SwatchWidth = 30;

    /// <summary>How far the notch that points at the picked row reaches out of the card's right edge.</summary>
    public const double NotchWidth = 8;

    // The notch, on the card's right edge, pointing at the row picked in the parts panel.
    private readonly Avalonia.Controls.Shapes.Path notch;

    // The slots a vehicle paint's colour can be, (2, n, n), as SurfaceMaterial.PaintColour reads them.
    internal static readonly string[] PaintSlots = ["Primary", "Secondary", "Pearlescent", "Wheels", "Unpainted", "Interior", "Dashboard"];

    // Which groups are open, by name, as last left: the next card opens them the same way.
    private static readonly Dictionary<string, bool> Opened = new(StringComparer.Ordinal);

    private readonly ShaderEdits edits;
    // What the geometry belongs to: the card shows it as the row it points at, not as a title.
    private string title = "";
    private readonly StackPanel groups;
    private readonly ScrollViewer scroller;
    private readonly ChromeToolButton resetAll;
    private readonly List<Row> rows = [];
    private readonly List<(string Name, Control Header, Control Body)> sections = [];
    // On a shared entry: whether a change goes to every geometry drawn with it, or to the picked one alone.
    private readonly SegmentedSwitch applyTo;
    private readonly DockPanel applyRow;
    private int shared = 1;
    // What else the picked geometry is drawn on: a geometry split by bone is a part under each.
    private readonly TextBlock alsoOn;

    // A value's row: its fields, one per number, its reset, and the swatch or paint slot it shows instead of numbers.
    private sealed record Row(ShaderValue Value, ScrubField[] Fields, ChromeToolButton Reset, Border? Swatch, Control? Numbers, Border? Slot, TextBlock Label);

    public ShaderValuesCard(ShaderEdits edits)
    {
        this.edits = edits;
        Width = CardWidth + NotchWidth;
        groups = new StackPanel();
        scroller = new ScrollViewer
        {
            Content = groups,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };
        resetAll = new ChromeToolButton
        {
            Width = 24,
            Height = 22,
            Bordered = false,
            IconKind = "reset",
            IconSize = 13,
            IconThickness = 1.6,
            CornerRadius = Ui.Theme.InnerCorner,
            VerticalAlignment = VerticalAlignment.Center,
        };
        resetAll.SetValue(ToolTip.ShowOnDisabledProperty, true);
        resetAll.Click += (_, _) =>
        {
            if (Material is { } material)
                edits.ResetAll(material);
        };
        Avalonia.Automation.AutomationProperties.SetName(resetAll, "Reset all the values");
        ThemedToolTip.Set(resetAll, "Reset all: put every value back as the file has it");
        DockPanel.SetDock(resetAll, Dock.Right);
        alsoOn = new TextBlock
        {
            FontSize = Ui.Theme.SmallFontSize,
            Foreground = Ui.Theme.TextFaint,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 5),
            IsVisible = false,
        };
        applyTo = new SegmentedSwitch { Height = 22, VerticalAlignment = VerticalAlignment.Center };
        applyTo.Sides.Add(new SwitchSide { Text = "Shared", Width = 78, Label = "Every geometry sharing this shader entry" });
        applyTo.Sides.Add(new SwitchSide
        {
            Text = "Selected",
            Width = 66,
            Label = "The selected geometry alone",
            ToolTip = "The selected geometry alone: it gets a copy of the shader entry at its first change",
        });
        applyTo.RefreshSides();
        applyTo.SideRequested += (_, side) => applyTo.SelectedIndex = side;
        Avalonia.Automation.AutomationProperties.SetName(applyTo, "Apply to");
        var applyLabel = new TextBlock { Text = "Apply to", FontSize = Ui.Theme.FontSize, Foreground = Ui.Theme.TextDim, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(applyTo, Dock.Right);
        applyRow = new DockPanel { Margin = new Thickness(0, 0, 10, 0), IsVisible = false, Children = { applyTo, applyLabel } };
        // The foot: on a shared entry, what else the geometry is drawn on, and Apply to beside Reset all.
        var foot = new Border
        {
            BorderBrush = Ui.Theme.BorderHard,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(10, 6, 10, 6),
            Child = new StackPanel { Children = { alsoOn, new DockPanel { Children = { resetAll, applyRow } } } },
        };
        DockPanel.SetDock(foot, Dock.Bottom);
        // Its close mark, at its top right, on the first group's heading: a click lets go of the pick.
        var close = new ChromeToolButton
        {
            Width = 20,
            Height = 20,
            Margin = new Thickness(0, 2, 6, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Bordered = false,
            IconKind = "close",
            IconSize = 10,
            IconThickness = 1.4,
            CornerRadius = Ui.Theme.InnerCorner,
        };
        close.Click += (_, _) => RequestClose();
        ThemedToolTip.Set(close, "Close");
        Avalonia.Automation.AutomationProperties.SetName(close, "Close the shader parameters");
        var face = new Border
        {
            Background = Ui.Theme.ChromeBg,
            BorderBrush = Ui.Theme.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = Ui.Theme.PanelCorner,
            ClipToBounds = true,
            Margin = new Thickness(0, 0, NotchWidth, 0),
            Child = new Panel { Children = { new DockPanel { Children = { foot, scroller } }, close } },
        };
        // Its fill covers the card's edge where it meets it; its outline is the card's.
        notch = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse($"M 0,0 L {NotchWidth},7 L 0,14"),
            Fill = Ui.Theme.ChromeBg,
            Stroke = Ui.Theme.Border,
            StrokeThickness = 1,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            IsVisible = false,
        };
        Child = new Panel { Children = { face, notch } };
        Avalonia.Automation.AutomationProperties.SetName(this, "Shader parameters");
        edits.Changed += material =>
        {
            if (material == Material)
                Refresh();
        };
        // Saved, its values are the file's: no resets.
        edits.Saved += Refresh;
    }

    /// <summary>
    /// Points the notch at <paramref name="y"/>, down from the card's top (the middle of the row picked), kept clear of
    /// its corners; none hides it.
    /// </summary>
    public void PointAt(double? y)
    {
        notch.IsVisible = y is not null;
        if (y is { } at)
            notch.Margin = new Thickness(0, Math.Clamp(at - 7, 8, Math.Max(8, Bounds.Height - 22)), 0, 0);
    }

    /// <summary>Where the notch points, down from the card's top; none while it's hidden.</summary>
    internal double? PointedAt => notch.IsVisible ? notch.Margin.Top + 7 : null;

    /// <summary>Its close mark was clicked: the viewer lets go of the pick, and the card goes with it.</summary>
    public event Action? CloseRequested;

    /// <summary>Closes the card, as its close mark does.</summary>
    internal void RequestClose() => CloseRequested?.Invoke();

    /// <summary>The shader entry shown; none while nothing is picked.</summary>
    public DrawableMaterial? Material { get; private set; }

    /// <summary>The values listed, in order.</summary>
    internal IReadOnlyList<ShaderValue> Values => [.. rows.Select(row => row.Value)];

    /// <summary>The groups, in order.</summary>
    internal IReadOnlyList<string> Groups => [.. sections.Select(section => section.Name)];

    /// <summary>Whether a group is open, its values shown.</summary>
    internal bool IsOpen(string group) => sections.FirstOrDefault(section => section.Name == group).Body?.IsVisible == true;

    /// <summary>Opens or folds a group, as a click on its heading does; the next card keeps it so.</summary>
    internal void SetOpen(string group, bool open)
    {
        Opened[group] = open;
        foreach ((string name, Control header, Control body) in sections)
            if (name == group)
            {
                body.IsVisible = open;
                if (header is Border { Child: DockPanel { Children: [LucideIcon chevron, ..] } })
                    chevron.IconName = open ? "chevron-down" : "chevron-right";
            }
    }

    /// <summary>Whether Reset all can be used: a value differs from the file's.</summary>
    internal bool ResetAllShown => resetAll.IsEnabled;

    /// <summary>The title shown: what the geometry belongs to.</summary>
    internal string Title => title;

    /// <summary>The field of one number of a value; none when it isn't listed.</summary>
    internal ScrubField? Field(string name, int component = 0) =>
        rows.FirstOrDefault(row => row.Value.Name == name)?.Fields.ElementAtOrDefault(component);

    /// <summary>The paint slot a value shows, by name; none when it isn't one.</summary>
    internal string? SlotShown(string name) =>
        rows.FirstOrDefault(row => row.Value.Name == name)?.Slot is { IsVisible: true, Child: DockPanel { Children: [.., TextBlock shown] } } ? shown.Text : null;

    /// <summary>Whether a value has its reset shown, as one that differs from the file's.</summary>
    internal bool ResetShown(string name) => rows.FirstOrDefault(row => row.Value.Name == name)?.Reset.IsVisible == true;

    /// <summary>Resets one value, as its reset does.</summary>
    internal void ResetValue(string name)
    {
        if (Material is { } material && rows.Any(row => row.Value.Name == name))
            edits.Reset(material, name);
    }

    /// <summary>
    /// Asked, at the first change in This one, to give the picked geometry an entry of its own: the viewer copies the
    /// entry, hands it over with <see cref="Adopt"/> and returns it, and the change goes to the copy; none when it
    /// can't, and then the change isn't made.
    /// </summary>
    public Func<DrawableMaterial?>? SplitRequested { get; set; }

    /// <summary>How many geometries are drawn with the entry shown: Apply to is offered when more than one.</summary>
    internal int Shared => shared;

    /// <summary>Whether Apply to is offered, the entry being shared.</summary>
    internal bool ApplyToShown => applyRow.IsVisible;

    /// <summary>Whether changes go to the picked geometry alone (This one), on a shared entry.</summary>
    internal bool ApplyToOne
    {
        get => shared > 1 && applyTo.SelectedIndex == 1;
        set => applyTo.SelectedIndex = value ? 1 : 0;
    }

    /// <summary>How many geometries are drawn with the entry shown, as the scene now counts them.</summary>
    public void SetShared(int count)
    {
        shared = Math.Max(1, count);
        applyTo.Sides[0].Text = $"Shared ({shared})";
        applyTo.Sides[0].Label = $"All {shared} geometries sharing this shader entry";
        applyTo.Sides[0].ToolTip = $"All {shared} geometries sharing this shader entry";
        applyTo.RefreshSides();
        applyRow.IsVisible = shared > 1;
    }

    /// <summary>Takes the picked geometry's own copy of the entry shown, which its changes go to from now on.</summary>
    public void Adopt(DrawableMaterial copy)
    {
        Material = copy;
        SetShared(1);
    }

    /// <summary>What the card says the geometry is also drawn on; empty when only on the part picked.</summary>
    internal string AlsoOn => alsoOn.IsVisible ? alsoOn.Text ?? "" : "";

    /// <summary>
    /// Says what else the picked geometry is drawn on, the parts its bones split it into or the other places its
    /// drawable is put: a change to it, This one included, shows on them too.
    /// </summary>
    public void SetAlsoOn(IReadOnlyList<string> parts)
    {
        alsoOn.IsVisible = parts.Count > 0;
        alsoOn.Text = parts.Count switch
        {
            0 => "",
            1 => $"Also drawn on {parts[0]}",
            2 => $"Also drawn on {parts[0]} and {parts[1]}",
            3 => $"Also drawn on {parts[0]}, {parts[1]} and {parts[2]}",
            _ => $"Also drawn on {parts[0]}, {parts[1]} and {parts.Count - 2} more",
        };
    }

    /// <summary>A field opened for typing, and needs the keyboard in the card's window.</summary>
    public event Action? TypingStarted;

    /// <summary>Typing ended: the keyboard goes back to the viewer.</summary>
    public event Action? TypingEnded;

    /// <summary>The tallest the card grows; its values scroll past that.</summary>
    public double Room
    {
        set => scroller.MaxHeight = Math.Max(80, value - 70);
    }

    /// <summary>
    /// Shows a shader entry's values, under <paramref name="name"/> (what the geometry belongs to), or nothing; drawn
    /// with it are <paramref name="geometries"/> geometries, and a change goes to all of them until This one is picked.
    /// </summary>
    public void Show(string name, DrawableMaterial? material, int geometries = 1)
    {
        // A field being typed in keeps what was typed, for the entry it was and as Apply to was then.
        FinishTyping();
        applyTo.SelectedIndex = 0;
        SetShared(geometries);
        Material = material;
        rows.Clear();
        sections.Clear();
        groups.Children.Clear();
        if (material is null)
            return;
        title = name;
        foreach (IGrouping<string, ShaderValue> group in ShaderEdits.ValuesOf(material).GroupBy(value => value.Group))
        {
            var body = new StackPanel { Margin = new Thickness(10, 0, 10, 5) };
            foreach (ShaderValue value in group)
                body.Children.Add(Build(material, value));
            Control header = Heading(group.Key, sections.Count > 0);
            sections.Add((group.Key, header, body));
            groups.Children.Add(header);
            groups.Children.Add(body);
            SetOpen(group.Key, Opened.TryGetValue(group.Key, out bool open) ? open : !ShaderEdits.StartsFolded(group.Key));
        }
        if (rows.Count == 0)
            groups.Children.Add(new TextBlock
            {
                Text = "This shader has no values to edit.",
                FontSize = Ui.Theme.SmallFontSize,
                Foreground = Ui.Theme.TextDim,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(10, 8),
            });
        Refresh();
    }

    /// <summary>Closes a field being typed in, keeping what was typed.</summary>
    public void FinishTyping()
    {
        foreach (Row row in rows.ToArray())
            foreach (ScrubField field in row.Fields)
                field.FinishTyping(true);
    }

    // A group's heading: a chevron and its name; a click opens or folds it.
    private Control Heading(string group, bool rule)
    {
        var chevron = new LucideIcon { IconName = "chevron-down", Width = 9, Height = 9, Weight = 1.8, Stroke = Ui.Theme.TextFaint, VerticalAlignment = VerticalAlignment.Center };
        var name = new TextBlock { Text = group, FontSize = Ui.Theme.SmallFontSize, FontWeight = FontWeight.Medium, Foreground = Ui.Theme.TextFaint, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(chevron, Dock.Left);
        var heading = new Border
        {
            Height = 24,
            Padding = new Thickness(10, 0),
            Background = Brushes.Transparent,
            BorderBrush = Ui.Theme.BorderHard,
            BorderThickness = new Thickness(0, rule ? 1 : 0, 0, 0),
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = new DockPanel { Children = { chevron, name } },
        };
        heading.PointerEntered += (_, _) => (name.Foreground, chevron.Stroke) = (Ui.Theme.TextRow, Ui.Theme.TextRow);
        heading.PointerExited += (_, _) => (name.Foreground, chevron.Stroke) = (Ui.Theme.TextFaint, Ui.Theme.TextFaint);
        heading.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left)
                SetOpen(group, !IsOpen(group));
        };
        Avalonia.Automation.AutomationProperties.SetName(heading, group);
        return heading;
    }

    // A value's row: its label, its reset, and its control: a slider, a vector's joined well (four to a line), a colour's
    // swatch and numbers, or a vehicle paint's slot.
    private Control Build(DrawableMaterial material, ShaderValue value)
    {
        var label = new TextBlock
        {
            Text = value.Label,
            FontSize = Ui.Theme.FontSize,
            Foreground = Ui.Theme.TextRow,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        ThemedToolTip.Set(label, value.Name);
        var reset = new ChromeToolButton
        {
            Width = 16,
            Height = 16,
            Bordered = false,
            IconKind = "reset",
            IconSize = 10,
            IconThickness = 1.7,
            Foreground = Ui.Theme.Accent,
            CornerRadius = Ui.Theme.InnerCorner,
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = false,
        };
        reset.Click += (_, _) => edits.Reset(Material ?? material, value.Name);
        ThemedToolTip.Set(reset, "Put it back as the file has it");
        Avalonia.Automation.AutomationProperties.SetName(reset, $"Reset {value.Label}");

        float[] first = ShaderEdits.Current(material, value.Name);
        bool vector = value.Components > 1;
        var fields = new ScrubField[value.Components];
        for (int i = 0; i < fields.Length; i++)
        {
            int component = i;
            var field = new ScrubField(segment: vector) { Range = vector ? null : value.Range ?? RangeOf(first.ElementAtOrDefault(0)) };
            Avalonia.Automation.AutomationProperties.SetName(field, fields.Length == 1 ? value.Label : $"{value.Label} {component + 1}");
            field.Edited += (number, continuing) =>
            {
                // In This one, the first change gives the geometry its own copy of the entry, which it then goes to.
                DrawableMaterial target = Material ?? material;
                if (!continuing && ApplyToOne)
                {
                    if (SplitRequested?.Invoke() is not { } copy)
                        return;
                    target = copy;
                }
                float[] values = ShaderEdits.Current(target, value.Name);
                if (component < values.Length)
                {
                    values[component] = number;
                    edits.Set(target, value.Name, values, continuing);
                }
            };
            field.Ended += edits.Close;
            field.TypingStarted += () => TypingStarted?.Invoke();
            // Not when it ended because another field was opened: the keyboard is that one's.
            field.TypingEnded += () =>
            {
                if (!rows.Any(row => row.Fields.Any(other => other.Typing)))
                    TypingEnded?.Invoke();
            };
            fields[i] = field;
        }

        // The numbers: a slider, or for a vector its joined wells, a line of up to four each.
        bool colour = value.Colour && value.Components >= 3;
        var lines = new StackPanel { Spacing = 3, HorizontalAlignment = HorizontalAlignment.Right };
        if (!vector)
        {
            fields[0].Width = ControlWidth;
            lines.Children.Add(fields[0]);
        }
        else
            for (int start = 0; start < fields.Length; start += 4)
                lines.Children.Add(Joined(fields[start..Math.Min(fields.Length, start + 4)], colour && start == 0 ? ControlWidth - SwatchWidth - 6 : ControlWidth));
        Border? swatch = null;
        Control numbers = lines;
        if (colour)
        {
            swatch = new Border { Width = SwatchWidth, Height = 19, CornerRadius = Ui.Theme.InnerCorner, BorderBrush = Ui.Theme.BorderHard, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Top };
            numbers = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right, Children = { swatch, lines } };
        }
        // A vehicle paint's colour is one of its paint slots, (2, n, n), which the game fills in.
        Border? slot = value.Legacy.Equals("matDiffuseColor", StringComparison.OrdinalIgnoreCase) && value.Components >= 3 ? Slot(material, value) : null;
        var control = new Panel { Width = ControlWidth, VerticalAlignment = VerticalAlignment.Center, Children = { numbers } };
        if (slot is not null)
            control.Children.Add(slot);
        rows.Add(new Row(value, fields, reset, swatch, numbers, slot, label));

        var line = new DockPanel { MinHeight = 24, Margin = new Thickness(0, vector && fields.Length > 4 ? 2 : 0, 0, vector && fields.Length > 4 ? 2 : 0) };
        DockPanel.SetDock(control, Dock.Right);
        DockPanel.SetDock(reset, Dock.Right);
        reset.Margin = new Thickness(4, 0, 4, 0);
        line.Children.Add(control);
        line.Children.Add(new Panel { Width = 24, Children = { reset } });
        DockPanel.SetDock(line.Children[^1], Dock.Right);
        line.Children.Add(label);
        label.VerticalAlignment = fields.Length > 4 ? VerticalAlignment.Top : VerticalAlignment.Center;
        if (fields.Length > 4)
            label.Margin = new Thickness(0, 3, 0, 0);
        return line;
    }

    // A vector's numbers in one well, a hairline between each.
    private static Border Joined(ScrubField[] fields, double width)
    {
        var grid = new Grid();
        for (int i = 0; i < fields.Length; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
            Grid.SetColumn(fields[i], i);
            grid.Children.Add(fields[i]);
            if (i > 0)
            {
                var hairline = new Border { Width = 1, Background = Ui.Theme.BorderHard, HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false };
                Grid.SetColumn(hairline, i);
                grid.Children.Add(hairline);
            }
        }
        return new Border { Width = width, Height = 19, Background = Ui.Theme.InsetBg, CornerRadius = Ui.Theme.InnerCorner, ClipToBounds = true, Child = grid };
    }

    /// <summary>
    /// What a slider's fill spans when Gta5/values.json doesn't say: 0 to 1, or for a number past that, 0 to twice it, so the
    /// file's value sits halfway; the same below zero.
    /// </summary>
    internal static (float Min, float Max) RangeOf(float value)
    {
        float size = Math.Abs(value) <= 1 ? 1 : Nice(Math.Abs(value) * 2);
        return value < 0 ? (-size, size) : (0, size);

        static float Nice(float value)
        {
            float power = MathF.Pow(10, MathF.Floor(MathF.Log10(value)));
            float step = value / power;
            return (step <= 1 ? 1 : step <= 2 ? 2 : step <= 5 ? 5 : 10) * power;
        }
    }

    /// <summary>The paint slot a colour is, 1 to 7, when it is one: (2, n, n).</summary>
    internal static int? SlotOf(ReadOnlySpan<float> values) =>
        values.Length >= 3 && MathF.Abs(values[0] - 2) < .001f && MathF.Round(values[1]) is >= 1 and <= 7 && MathF.Abs(values[1] - MathF.Round(values[1])) < .001f
            ? (int)MathF.Round(values[1]) : null;

    // A vehicle paint's slot, named: a click lists the slots, and "Own colour" makes it a colour of its own.
    private Border Slot(DrawableMaterial material, ShaderValue value)
    {
        var shown = new TextBlock { FontSize = Ui.Theme.FontSize - 1, Foreground = Ui.Theme.TextRow, VerticalAlignment = VerticalAlignment.Center };
        var number = new TextBlock { FontSize = Ui.Theme.SmallFontSize, Foreground = Ui.Theme.TextFaint, VerticalAlignment = VerticalAlignment.Center };
        var caret = new LucideIcon { IconName = "chevron-down", Width = 8, Height = 8, Weight = 1.7, Stroke = Ui.Theme.TextDim, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(caret, Dock.Right);
        DockPanel.SetDock(number, Dock.Right);
        var well = new Border
        {
            Height = 19,
            Padding = new Thickness(7, 0),
            Background = Ui.Theme.InsetBg,
            CornerRadius = Ui.Theme.InnerCorner,
            Cursor = new Cursor(StandardCursorType.Hand),
            VerticalAlignment = VerticalAlignment.Top,
            Child = new DockPanel { Children = { caret, number, shown } },
        };
        well.PropertyChanged += (_, e) =>
        {
            if (e.Property == TagProperty && well.Tag is int at)
            {
                shown.Text = PaintSlots[at - 1];
                number.Text = $"slot {at}";
            }
        };
        Avalonia.Automation.AutomationProperties.SetName(well, value.Label);
        ThemedToolTip.Set(well, "The paint slot the game fills in: pick another, or a colour of its own");
        well.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left)
                OpenSlots(well, value);
        };
        return well;
    }

    private DropdownWindow? slots;

    // The list of paint slots under the well, and Own colour at its foot.
    private void OpenSlots(Border well, ShaderValue value)
    {
        slots?.Close();
        var list = new StackPanel { Margin = Ui.Theme.MenuInset, MinWidth = 150 };
        void Item(string text, string? detail, Action pick)
        {
            var name = new TextBlock { Text = text, FontSize = Ui.Theme.FontSize, Foreground = Ui.Theme.TextRow, VerticalAlignment = VerticalAlignment.Center };
            var right = new TextBlock { Text = detail ?? "", FontSize = Ui.Theme.SmallFontSize, Foreground = Ui.Theme.TextFaint, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(right, Dock.Right);
            var row = new Border { Height = Ui.Theme.MenuItemHeight, Padding = new Thickness(9, 0), CornerRadius = Ui.Theme.InnerCorner, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand), Child = new DockPanel { Children = { right, name } } };
            row.PointerEntered += (_, _) => row.Background = Ui.Theme.HoverChrome;
            row.PointerExited += (_, _) => row.Background = Brushes.Transparent;
            row.PointerReleased += (_, e) =>
            {
                if (e.InitialPressMouseButton != MouseButton.Left)
                    return;
                slots?.Close();
                pick();
            };
            list.Children.Add(row);
        }
        for (int i = 0; i < PaintSlots.Length; i++)
        {
            int at = i + 1;
            Item(PaintSlots[i], $"slot {at}", () => PickSlot(value, at));
        }
        Item("Own colour", null, () => PickSlot(value, null));
        slots = DropdownWindow.OpenUnder(well, list, 3);
        if (slots is not null)
            slots.Closed += (_, _) => slots = null;
    }

    /// <summary>Makes a vehicle paint's colour a paint slot (1 to 7), or a colour of its own (white) for none, as one change.</summary>
    internal void PickSlot(ShaderValue value, int? slot)
    {
        if (Material is not { } material)
            return;
        float[] values = ShaderEdits.Current(material, value.Name);
        if (values.Length < 3)
            return;
        (float, float, float) picked = slot is int at ? (2f, at, at) : (1f, 1f, 1f);
        // The slot it has already: no change, and no entry of its own.
        if ((values[0], values[1], values[2]) == picked)
            return;
        if (ApplyToOne)
        {
            if (SplitRequested?.Invoke() is not { } copy)
                return;
            material = copy;
            values = ShaderEdits.Current(material, value.Name);
        }
        (values[0], values[1], values[2]) = picked;
        edits.Set(material, value.Name, values);
        edits.Close();
    }

    /// <summary>Shows the entry's values as they are now, with a reset beside each that differs from the file's.</summary>
    private void Refresh()
    {
        if (Material is not { } material)
            return;
        // Read once for every row: a drag refreshes the card at each step.
        Dictionary<string, float[]> now = ShaderEdits.CurrentAll(material);
        foreach (Row row in rows)
        {
            float[] values = now.GetValueOrDefault(row.Value.Name) ?? [];
            bool changed = edits.IsChanged(material, row.Value.Name, values);
            for (int i = 0; i < row.Fields.Length; i++)
            {
                if (!row.Fields[i].Typing && i < values.Length)
                    row.Fields[i].Value = values[i];
                row.Fields[i].Changed = changed;
            }
            if (row.Swatch is { } swatch && values.Length >= 3)
                swatch.Background = new ImmutableSolidColorBrush(Color.FromRgb(Channel(values[0]), Channel(values[1]), Channel(values[2])));
            if (row.Slot is { } slot)
            {
                int? at = SlotOf(values);
                slot.IsVisible = at is not null;
                slot.Tag = at;
                if (row.Numbers is { } numbers)
                    numbers.IsVisible = at is null;
            }
            row.Reset.IsVisible = changed;
            IBrush ink = changed ? Ui.Theme.Text : Ui.Theme.TextRow;
            if (row.Label.Foreground != ink)
                row.Label.Foreground = ink;
        }
        resetAll.IsEnabled = rows.Any(row => row.Reset.IsVisible);

        static byte Channel(float value) => (byte)Math.Round(Math.Clamp(value, 0, 1) * 255);
    }
}
