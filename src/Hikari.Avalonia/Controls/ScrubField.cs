using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Hikari;

/// <summary>
/// A number of a shader value: dragged sideways it changes as it goes (Shift for fine steps), and clicked it opens for
/// typing, Enter or leaving it to keep what was typed, Escape to drop it. On its own it is a slider's well, its fill
/// showing where the number sits in <see cref="Range"/>; in a vector it is a segment of the vector's joined well.
/// </summary>
internal sealed class ScrubField : Border
{
    private static readonly IBrush HoverWell = new ImmutableSolidColorBrush(Hikari.Theme.Lighter(Hikari.Theme.InsetBg.Color, 1.35));
    private static readonly IBrush Fill = new ImmutableSolidColorBrush(Hikari.Theme.Accent.Color, .32);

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
        CornerRadius = segment ? default : Hikari.Theme.InnerCorner;
        ClipToBounds = true;
        Background = segment ? Brushes.Transparent : Hikari.Theme.InsetBg;
        Cursor = new Cursor(StandardCursorType.SizeWestEast);
        text = new TextBlock
        {
            FontFamily = Hikari.Theme.MonoFont,
            FontSize = Hikari.Theme.SmallFontSize,
            Foreground = Hikari.Theme.TextRow,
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
            FontFamily = Hikari.Theme.MonoFont, FontSize = Hikari.Theme.SmallFontSize, Margin = new Thickness(8, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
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
            IBrush ink = value ? Hikari.Theme.Text : Hikari.Theme.TextRow;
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
            FontFamily = Hikari.Theme.MonoFont,
            FontSize = Hikari.Theme.SmallFontSize,
            Foreground = Hikari.Theme.Text,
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
        Background = editor is not null || IsPointerOver ? HoverWell : Segment ? Brushes.Transparent : Hikari.Theme.InsetBg;
        BorderBrush = editor is not null ? Hikari.Theme.BorderAccent : null;
        BorderThickness = new Thickness(editor is not null ? 1 : 0);
    }
}
