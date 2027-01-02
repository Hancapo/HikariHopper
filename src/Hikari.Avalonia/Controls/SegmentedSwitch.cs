using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Metadata;

namespace Hikari;

/// <summary>
/// One side of a <see cref="SegmentedSwitch"/>: a glyph or a word, its width, and its ink.
/// </summary>
public sealed class SwitchSide
{
    /// <summary>A <see cref="ChromeIcon"/> kind, before <see cref="Text"/> when it has both.</summary>
    public string Icon { get; set; } = "";

    public string Text { get; set; } = "";

    /// <summary>What it says faintly after its word: how many it has.</summary>
    public string Note { get; set; } = "";

    /// <summary>Whether it can be asked for; one that can't is faint, its glyph struck through, and shows no hand.</summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>Its name for screen readers, and what its tooltip says when <see cref="ToolTip"/> is empty.</summary>
    public string Label { get; set; } = "";

    public string ToolTip { get; set; } = "";

    public double Width { get; set; } = 28;

    public double IconSize { get; set; } = 14;

    /// <summary>Its ink while it is in use, or under the pointer; the bright text colour if unset.</summary>
    public IBrush? Ink { get; set; }

    /// <summary>Its ink otherwise; the dim text colour if unset.</summary>
    public IBrush? DimInk { get; set; }
}

/// <summary>
/// A choice among a few sides, as one switch in the toolbar's well styling: a sunken well holding every
/// side, and the raised segment under the side in use, which slides to another side when it changes. The
/// segment belongs to the switch, not to a button of its own: it is rounded only where it reaches an end of
/// the well, and straight wherever it meets a neighbour.
/// </summary>
/// <remarks>
/// A click on a side asks for it; Left / Right ask for the neighbour, and Space for the next side (with
/// two, the other one). It never moves itself: it raises <see cref="SideRequested"/>, and the owner sets
/// <see cref="SelectedIndex"/>. At <c>-1</c> no side is in use, and the segment is hidden.
/// </remarks>
public sealed class SegmentedSwitch : Control
{
    public static readonly StyledProperty<int> SelectedIndexProperty =
        AvaloniaProperty.Register<SegmentedSwitch, int>(nameof(SelectedIndex));

    // The segment sits this far inside the well, all round, as a button does in a well.
    private const double Inset = 2;

    /// <summary>How long the segment takes to slide to another side.</summary>
    internal static TimeSpan SlideDuration { get; set; } = TimeSpan.FromMilliseconds(150);

    private readonly Border well = new()
    {
        Background = Hikari.Theme.InsetBg,
        CornerRadius = Hikari.Theme.ControlCorner,
        // A rim only while focus comes from the keyboard; clear otherwise, so nothing moves when it shows.
        BorderBrush = Brushes.Transparent,
        BorderThickness = new Thickness(1),
        Padding = new Thickness(Inset - 1),
    };

    private readonly Border segment = new()
    {
        Background = Hikari.Theme.ChromeRaised,
        HorizontalAlignment = HorizontalAlignment.Left,
        Transitions =
        [
            new TransformOperationsTransition
            {
                Property = RenderTransformProperty,
                Duration = SlideDuration,
                Easing = new CubicEaseOut(),
            },
            new DoubleTransition
            {
                Property = WidthProperty,
                Duration = SlideDuration,
                Easing = new CubicEaseOut(),
            },
        ],
    };

    private readonly StackPanel row = new() { Orientation = Orientation.Horizontal };
    private readonly List<SideView> views = [];
    private int hovered = -1;

    public SegmentedSwitch()
    {
        Focusable = true;
        Cursor = new Cursor(StandardCursorType.Hand);
        Height = Hikari.Theme.ButtonHeight;
        VerticalAlignment = VerticalAlignment.Center;
        // It is as wide as its well; a stretched one would take clicks far from it.
        HorizontalAlignment = HorizontalAlignment.Left;
        well.Child = new Panel { Children = { segment, row } };
        VisualChildren.Add(well);
        LogicalChildren.Add(well);
        Sides.CollectionChanged += (_, _) => Rebuild();
    }

    /// <summary>The user asked for the side at this index.</summary>
    public event EventHandler<int>? SideRequested;

    /// <summary>The sides, first to last.</summary>
    [Content]
    public AvaloniaList<SwitchSide> Sides { get; } = [];

    /// <summary>The side in use, or <c>-1</c> for none.</summary>
    public int SelectedIndex
    {
        get => GetValue(SelectedIndexProperty);
        set => SetValue(SelectedIndexProperty, value);
    }

    /// <summary>The raised segment, which slides between the sides.</summary>
    internal Border Segment => segment;

    /// <summary>How far the segment sits from the first side.</summary>
    internal double SegmentOffset => segment.RenderTransform is TransformOperations operations ? operations.Value.M31 : 0;

    /// <summary>Whether focus came from the keyboard (<c>:focus-visible</c>), the only time it shows.</summary>
    internal bool KeyboardFocused => IsFocused && Classes.Contains(":focus-visible");

    /// <summary>The ink a side is drawn in now.</summary>
    internal IBrush InkOf(int index) => views[index].CurrentInk;

    /// <summary>Where a side starts, from the switch's left edge.</summary>
    public double SideStart(int index) => Inset + Sides.Take(index).Sum(side => side.Width);

    /// <summary>Asks for the next side, wrapping round, as Space does.</summary>
    public void Advance()
    {
        for (int step = 1; step <= Sides.Count; step++)
            if ((SelectedIndex < 0 ? step - 1 : (SelectedIndex + step) % Sides.Count) is var next && Sides[next].IsEnabled)
            {
                if (next != SelectedIndex)
                    SideRequested?.Invoke(this, next);
                return;
            }
    }

    /// <summary>Applies changes made to the sides themselves (their ink, words or widths).</summary>
    public void RefreshSides() => Rebuild();

    /// <summary>Asks for a side as a click on it does, unless it is already in use: for screen readers.</summary>
    internal void Pick(int index) => Request(index);

    /// <summary>The panel a side is drawn in, which stands for it to screen readers.</summary>
    internal Control SideElement(int index) => views[index].Content;

    /// <summary>
    /// To screen readers it is a list whose items are the sides, one of them selected; selecting another
    /// asks for it, as a click does.
    /// </summary>
    protected override AutomationPeer OnCreateAutomationPeer() => new SegmentedSwitchPeer(this);

    protected override Size MeasureOverride(Size availableSize)
    {
        well.Measure(availableSize);
        return well.DesiredSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        well.Arrange(new Rect(finalSize));
        return finalSize;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SelectedIndexProperty || change.Property == IsFocusedProperty || change.Property == IsEffectivelyEnabledProperty)
            Refresh();
        if (change.Property == SelectedIndexProperty && ControlAutomationPeer.FromElement(this) is SegmentedSwitchPeer peer)
            peer.SelectionMoved(change.GetOldValue<int>(), change.GetNewValue<int>());
    }

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        Refresh();
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        Refresh();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        SetHovered(SideAt(e.GetPosition(this).X));
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        SetHovered(-1);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        if (SideAt(e.GetPosition(this).X) is var side and >= 0)
            Request(side);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        switch (e.Key)
        {
            case Key.Space:
                Advance();
                break;
            case Key.Left:
                Request(Math.Max(0, SelectedIndex - 1));
                break;
            case Key.Right:
                Request(Math.Min(Sides.Count - 1, SelectedIndex + 1));
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    /// <summary>Asks for <paramref name="index"/>, unless it is already in use.</summary>
    private void Request(int index)
    {
        if (index >= 0 && index < Sides.Count && index != SelectedIndex && Sides[index].IsEnabled)
            SideRequested?.Invoke(this, index);
    }

    /// <summary>The side under <paramref name="x"/>, or <c>-1</c> off the sides.</summary>
    private int SideAt(double x)
    {
        double start = Inset;
        for (int index = 0; index < Sides.Count; index++)
        {
            start += Sides[index].Width;
            if (x < start)
                return index;
        }
        return Sides.Count - 1;
    }

    private void SetHovered(int index)
    {
        if (hovered == index)
            return;
        hovered = index;
        RefreshInk();
    }

    private void Rebuild()
    {
        row.Children.Clear();
        views.Clear();
        (ControlAutomationPeer.FromElement(this) as SegmentedSwitchPeer)?.InvalidateChildren();
        foreach (SwitchSide side in Sides)
        {
            var view = new SideView(side);
            views.Add(view);
            row.Children.Add(view.Content);
            string tip = side.ToolTip.Length > 0 ? side.ToolTip : side.Label;
            if (tip.Length > 0)
                ThemedToolTip.Set(view.Content, tip);
        }
        Refresh();
    }

    private void Refresh()
    {
        well.BorderBrush = KeyboardFocused ? Hikari.Theme.Accent : Brushes.Transparent;
        int index = SelectedIndex;
        bool shown = index >= 0 && index < Sides.Count;
        segment.IsVisible = shown;
        if (shown)
        {
            // Rounded only where it reaches an end of the well; straight where it meets a neighbour.
            double radius = Hikari.Theme.InnerRadius;
            double left = index == 0 ? radius : 0;
            double right = index == Sides.Count - 1 ? radius : 0;
            segment.CornerRadius = new CornerRadius(left, right, right, left);
            segment.Width = Sides[index].Width;
            TransformOperations.Builder slide = TransformOperations.CreateBuilder(1);
            slide.AppendTranslate(SideStart(index) - Inset, 0);
            segment.RenderTransform = slide.Build();
        }
        RefreshInk();
        AutomationProperties.SetName(this, shown ? Sides[index].Label : "");
    }

    /// <summary>The side in use is in full ink, and so is the one under the pointer.</summary>
    private void RefreshInk()
    {
        bool enabled = IsEffectivelyEnabled;
        for (int index = 0; index < views.Count; index++)
            views[index].Paint(!enabled || !Sides[index].IsEnabled ? null : index == SelectedIndex || index == hovered, enabled);
    }

    /// <summary>One side as drawn: a glyph or a word, centred in its width.</summary>
    private sealed class SideView
    {
        private readonly SwitchSide side;
        private readonly ChromeIcon icon;
        private readonly TextBlock text;
        private readonly Line? strike;

        // How much is left of a side that can't be asked for.
        private const double OffOpacity = 0.5;

        public SideView(SwitchSide side)
        {
            this.side = side;
            icon = new ChromeIcon
            {
                Kind = side.Icon,
                Width = side.IconSize,
                Height = side.IconSize,
                Thickness = 1.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsVisible = side.Icon.Length > 0,
            };
            text = new TextBlock
            {
                Text = side.Text,
                FontFamily = Hikari.Theme.UiFont,
                FontSize = Hikari.Theme.FontSize,
                VerticalAlignment = VerticalAlignment.Center,
                IsVisible = side.Text.Length > 0,
            };
            var glyph = new Panel { VerticalAlignment = VerticalAlignment.Center, Children = { icon } };
            if (!side.IsEnabled && icon.IsVisible)
            {
                // A line across it, clear of the glyph by a rim of the well's colour.
                Line Across(IBrush stroke, double thickness) => new()
                {
                    StartPoint = new Point(0.5, 0.5), EndPoint = new Point(side.IconSize - 0.5, side.IconSize - 0.5),
                    Stroke = stroke, StrokeThickness = thickness, StrokeLineCap = PenLineCap.Round,
                };
                glyph.Children.Add(Across(Hikari.Theme.InsetBg, 4.5));
                glyph.Children.Add(strike = Across(Hikari.Theme.TextFaint, 1.5));
            }
            var words = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Children = { glyph, text } };
            if (side.Icon.Length > 0 && side.Text.Length > 0)
                text.Margin = new Thickness(6, 0, 0, 0);
            if (side.Note.Length > 0)
                words.Children.Add(new TextBlock
                {
                    Text = side.Note, FontFamily = Hikari.Theme.MonoFont, FontSize = Hikari.Theme.SmallFontSize, Foreground = Hikari.Theme.TextFaint,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(7, 0, 0, 0),
                });
            // A clear background, so the side takes the pointer for its tooltip.
            Content = new Panel { Width = side.Width, Background = Brushes.Transparent, Children = { words } };
            if (!side.IsEnabled)
            {
                words.Opacity = OffOpacity;
                Content.Cursor = Cursor.Default;
            }
        }

        public Panel Content { get; }

        public IBrush CurrentInk { get; private set; } = Hikari.Theme.TextDim;

        /// <summary>Bright in use or under the pointer, dim otherwise, faint (<see langword="null"/>) when disabled.</summary>
        public void Paint(bool? bright, bool enabled)
        {
            CurrentInk = !enabled || bright is null ? Hikari.Theme.TextFaint
                : bright.Value ? side.Ink ?? Hikari.Theme.Text
                : side.DimInk ?? Hikari.Theme.TextDim;
            icon.Stroke = CurrentInk;
            text.Foreground = CurrentInk;
            strike?.Stroke = CurrentInk;
        }
    }
}

/// <summary>A <see cref="SegmentedSwitch"/> to screen readers: a list of its sides, one of them selected.</summary>
internal sealed class SegmentedSwitchPeer(SegmentedSwitch owner) : ControlAutomationPeer(owner), ISelectionProvider
{
    private readonly List<SidePeer> sides = [];

    private new SegmentedSwitch Owner => (SegmentedSwitch)base.Owner;

    public bool CanSelectMultiple => false;

    // With no side in use (Fit / 1:1 at some other zoom) nothing is selected.
    public bool IsSelectionRequired => false;

    public IReadOnlyList<AutomationPeer> GetSelection()
    {
        int index = Owner.SelectedIndex;
        return index >= 0 && index < Sides().Count ? [Sides()[index]] : [];
    }

    /// <summary>Tells screen readers which side lost the selection and which gained it.</summary>
    public void SelectionMoved(int from, int to)
    {
        IReadOnlyList<SidePeer> all = Sides();
        if (from >= 0 && from < all.Count)
            all[from].RaisePropertyChangedEvent(SelectionItemPatternIdentifiers.IsSelectedProperty, true, false);
        if (to >= 0 && to < all.Count)
            all[to].RaisePropertyChangedEvent(SelectionItemPatternIdentifiers.IsSelectedProperty, false, true);
        RaisePropertyChangedEvent(SelectionPatternIdentifiers.SelectionProperty, null, null);
    }

    public new void InvalidateChildren()
    {
        sides.Clear();
        base.InvalidateChildren();
    }

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.List;

    protected override IReadOnlyList<AutomationPeer>? GetChildrenCore() => Sides();

    private IReadOnlyList<SidePeer> Sides()
    {
        if (sides.Count != Owner.Sides.Count)
        {
            sides.Clear();
            for (int index = 0; index < Owner.Sides.Count; index++)
                sides.Add(new SidePeer(Owner, this, index));
        }
        return sides;
    }

    /// <summary>One side: a list item, named by its label, selected while it is in use.</summary>
    internal sealed class SidePeer(SegmentedSwitch owner, SegmentedSwitchPeer list, int index)
        : ControlAutomationPeer(owner.SideElement(index)), ISelectionItemProvider
    {
        public bool IsSelected => owner.SelectedIndex == index;

        public ISelectionProvider? SelectionContainer => list;

        public void Select() => owner.Pick(index);

        public void AddToSelection() => owner.Pick(index);

        public void RemoveFromSelection()
        {
            // One side is always the one in use, or none: there is nothing to take away.
        }

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ListItem;

        protected override string? GetNameCore() => owner.Sides[index].Label;

        protected override AutomationPeer? GetParentCore() => list;

        protected override bool IsKeyboardFocusableCore() => false;
    }
}
