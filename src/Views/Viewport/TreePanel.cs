using Avalonia;
using Avalonia.Automation;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using HikariHopper.Rendering;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

/// <summary>A line of a model's tree: a bone or a shape, or with several trees the name of one (<see cref="Item"/> -1).</summary>
/// <param name="Open">Whether what's under it is listed; null for one with nothing.</param>
/// <param name="Runs">The levels above whose guides run on past it: a bit for each that has more to come.</param>
/// <param name="Found">Whether it's what the filter looks for, not only on the way to it.</param>
internal sealed record TreeLine(int Tree, int Item, int Depth, bool? Open, ulong Runs, bool Found)
{
    public ScenePick Pick => new(Tree, Item);
}

/// <summary>
/// A tree of what a model has, its bones or the shapes it collides with, each under what it hangs from, and below it the
/// properties of the one picked, here or on the model. The line between them is dragged to give either more room.
/// </summary>
internal abstract class TreePanel : UserControl
{
    internal const double RowHeight = 22;

    // Up to this many are all listed at first; of more, only the first levels.
    private const int AllOpen = 80;
    private const int FirstLevels = 3;

    // The room each level is set in by, less where the tree goes deep: a hand's bones are a dozen levels down.
    private const double WidestStep = 14, NarrowestStep = 6, NameRoom = 160;

    private readonly ItemsControl list;
    private readonly SmoothScrolling wheel;
    private readonly AvaloniaList<TreeLine> lines = [];
    private readonly HashSet<ScenePick> open = [];
    private readonly Control properties;
    private readonly TextBlock none = new()
    {
        Margin = new Thickness(12, 8), FontFamily = Ui.Theme.UiFont, FontSize = Ui.Theme.FontSize, Foreground = Ui.Theme.TextFaint, IsVisible = false,
    };

    // How tall the properties are, as they were last left, in every tree.
    private static double propertiesHeight = 304;
    private double? dragged;

    private IReadOnlyList<SceneTree> trees = [];

    /// <param name="things">What it lists, in lower case: "bones".</param>
    protected TreePanel(string things, Control properties)
    {
        this.properties = properties;
        none.Text = $"No {things} match";
        Filter = new FlatTextField { Height = 26, LeadingIcon = "search", PlaceholderText = $"Filter {things}" };
        AutomationProperties.SetName(Filter, $"Filter {things}");
        ExpandButton = new ChromeToolButton
        {
            Width = 26, Height = 26, Bordered = false, InWell = true, CornerRadius = Ui.Theme.InnerCorner, IconKind = "expand-all", IconSize = 14,
            IconThickness = 1.5, Focusable = false, Margin = new Thickness(6, 0, 0, 0),
        };
        ExpandButton.Click += (_, _) => ExpandAll(!AllExpanded);
        DockPanel.SetDock(ExpandButton, Dock.Right);
        var tools = new DockPanel { Margin = new Thickness(8, 6, 8, 6), Children = { ExpandButton, Filter } };
        DockPanel.SetDock(tools, Dock.Top);
        list = new ItemsControl
        {
            Focusable = true,
            FocusAdorner = null,
            Background = Brushes.Transparent,
            Margin = new Thickness(4, 0),
            ItemsSource = lines,
            ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel()),
            ItemTemplate = new FuncDataTemplate<TreeLine>((_, _) => new TreeRow(), supportsRecycling: true),
        };
        AutomationProperties.SetName(list, char.ToUpperInvariant(things[0]) + things[1..]);
        var scroller = Quiet(new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = list });
        wheel = SmoothScrolling.Attach(scroller);

        // The line between the two, with a grip at its middle.
        Divider = new Border
        {
            Height = 11,
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.SizeNorthSouth),
            Child = new Panel
            {
                Children =
                {
                    new Border { Height = 1, Background = Ui.Theme.BorderHard, VerticalAlignment = VerticalAlignment.Center },
                    new Border
                    {
                        Width = 24, Height = 3, CornerRadius = new CornerRadius(1.5), Background = Ui.Theme.TextFaint,
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    },
                },
            },
        };
        Divider.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(Divider).Properties.IsLeftButtonPressed)
                return;
            dragged = e.GetPosition(this).Y + properties.Height;
            e.Pointer.Capture(Divider);
            e.Handled = true;
        };
        Divider.PointerMoved += (_, e) =>
        {
            if (dragged is { } foot)
                ResizeProperties(foot - e.GetPosition(this).Y);
        };
        Divider.PointerReleased += (_, e) =>
        {
            dragged = null;
            e.Pointer.Capture(null);
        };
        Divider.PointerCaptureLost += (_, _) => dragged = null;
        DockPanel.SetDock(Divider, Dock.Bottom);
        properties.Height = propertiesHeight;
        DockPanel.SetDock(properties, Dock.Bottom);
        Content = new DockPanel { Children = { tools, properties, Divider, new Panel { Children = { scroller, none } } } };
        Filter.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty)
                Fill();
        };
        Filter.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && Filter.Text is { Length: > 0 })
                Filter.Text = "";
            else if (e.Key == Key.Down && lines.FirstOrDefault(line => line.Found) is { } first)
                Click(first, chevron: false, twice: false);
            else
                return;
            e.Handled = true;
        };
        list.KeyDown += (_, e) => e.Handled = e.Handled || HandleKey(e.Key, e.KeyModifiers);
        Fill();
    }

    /// <summary>Another is picked, or none.</summary>
    public event Action? PickChanged;

    /// <summary>Asks for the camera to be turned to the one picked.</summary>
    public event Action? FrameRequested;

    internal FlatTextField Filter { get; }

    /// <summary>Lists them all, or only those that hang from none.</summary>
    internal ChromeToolButton ExpandButton { get; }

    /// <summary>The line dragged to give the tree or the properties more room.</summary>
    internal Border Divider { get; }

    /// <summary>The lines listed, from the top.</summary>
    internal IReadOnlyList<TreeLine> Lines => lines;

    /// <summary>The rows drawn; for tests.</summary>
    internal IEnumerable<TreeRow> Rows => list.GetRealizedContainers().OrderBy(list.IndexFromContainer).OfType<ContentPresenter>()
        .Select(place => place.Child).OfType<TreeRow>();

    /// <summary>How far in each level is set.</summary>
    internal double Step { get; private set; } = WidestStep;

    /// <summary>The one picked.</summary>
    public ScenePick? Picked { get; private set; }

    /// <summary>What's listed. The same things again, as when a model is read again, keep what is open and picked.</summary>
    internal IReadOnlyList<SceneTree> Trees => trees;

    protected void Use(IReadOnlyList<SceneTree> value)
    {
        bool same = trees.Count > 0 && value.Count == trees.Count && value.Zip(trees).All(pair => pair.First.Same(pair.Second));
        trees = value;
        if (!same)
        {
            Picked = null;
            open.Clear();
            Filter.Text = "";
            Changed();
            bool all = value.Sum(tree => tree.Count) <= AllOpen;
            for (int i = 0; i < value.Count; i++)
            {
                open.Add(new ScenePick(i, -1));
                foreach (int root in value[i].Roots)
                    Open(i, root, all ? int.MaxValue : FirstLevels);
            }
        }
        Fill();
        ShowProperties();
        if (!same)
            PickChanged?.Invoke();
    }

    /// <summary>Other things are listed: what was set for those before goes.</summary>
    protected virtual void Changed()
    {
    }

    /// <summary>Whether the filter finds one.</summary>
    protected abstract bool Matches(SceneTree tree, int item, string filter);

    /// <summary>Shows the properties of the one picked; of none, when there's no tree.</summary>
    protected abstract void ShowProperties(SceneTree? tree, int item);

    /// <summary>One's icon, and its ink.</summary>
    internal abstract (string Icon, IBrush Ink) IconOf(TreeLine line);

    /// <summary>The colours at the end of one's row, one for each material it has.</summary>
    internal virtual IReadOnlyList<uint> ColoursOf(TreeLine line) => [];

    /// <summary>Whether one is drawn, for its row's eye; null for one that has none.</summary>
    internal virtual bool? ShownOf(TreeLine line) => null;

    /// <summary>A click on a row's eye.</summary>
    internal virtual void ClickEye(TreeLine line, bool alone)
    {
    }

    private void Open(int tree, int item, int levels)
    {
        if (levels == 0 || trees[tree].Under(item).Count == 0)
            return;
        open.Add(new ScenePick(tree, item));
        foreach (int each in trees[tree].Under(item))
            Open(tree, each, levels - 1);
    }

    internal string NameOf(TreeLine line) => line.Item < 0 ? trees[line.Tree].Name : trees[line.Tree].NameOf(line.Item);

    /// <summary>Picks one, the tree opened to it and it brought into sight; null picks none.</summary>
    public void Pick(ScenePick? pick)
    {
        if (pick is { } one)
        {
            open.Add(new ScenePick(one.Tree, -1));
            for (int above = trees[one.Tree].Above(one.Item); above >= 0; above = trees[one.Tree].Above(above))
                open.Add(one with { Item = above });
            // One the filter leaves out is picked on the model: the filter gives way.
            if (!lines.Any(line => line.Pick == one))
            {
                Filter.Text = "";
                Fill();
            }
        }
        bool changed = pick != Picked;
        Picked = pick;
        int at = pick is null ? -1 : IndexOf(pick.Value);
        if (at >= 0)
            wheel.EnsureVisible(at * RowHeight, (at + 1) * RowHeight);
        Refresh();
        if (!changed)
            return;
        ShowProperties();
        PickChanged?.Invoke();
    }

    private void ShowProperties()
    {
        if (Picked is { } pick)
            ShowProperties(trees[pick.Tree], pick.Item);
        else
            ShowProperties(null, 0);
    }

    private int IndexOf(ScenePick pick)
    {
        for (int i = 0; i < lines.Count; i++)
            if (lines[i].Pick == pick)
                return i;
        return -1;
    }

    // The lines as what's open and the filter have them; those that stay keep their rows.
    private void Fill()
    {
        string filter = Filter.Text?.Trim() ?? "";
        var now = new List<TreeLine>();
        for (int t = 0; t < trees.Count; t++)
        {
            SceneTree tree = trees[t];
            bool[]? kept = filter.Length > 0 ? Kept(tree, filter) : null;
            int[] roots = [.. tree.Roots.Where(root => kept?[root] != false)];
            if (roots.Length == 0)
                continue;
            bool named = trees.Count > 1, listed = !named || kept is not null || open.Contains(new ScenePick(t, -1));
            if (named)
                now.Add(new TreeLine(t, -1, 0, listed, 0, true));
            if (listed)
                for (int i = 0; i < roots.Length; i++)
                    Add(t, tree, kept, roots[i], named ? 1 : 0, 0, i == roots.Length - 1);
        }

        void Add(int t, SceneTree tree, bool[]? kept, int item, int depth, ulong runs, bool last)
        {
            // Its own level's guide runs on past it while it isn't the last there.
            if (depth is > 0 and < 64 && !last)
                runs |= 1ul << depth - 1;
            int[] under = [.. tree.Under(item).Where(each => kept?[each] != false)];
            bool shown = kept is not null || open.Contains(new ScenePick(t, item));
            now.Add(new TreeLine(t, item, depth, under.Length > 0 ? shown : null, runs, kept is null || Matches(tree, item, filter)));
            if (shown)
                for (int i = 0; i < under.Length; i++)
                    Add(t, tree, kept, under[i], depth + 1, runs, i == under.Length - 1);
        }

        if (!now.SequenceEqual(lines))
        {
            int top = 0, foot = 0, least = Math.Min(now.Count, lines.Count);
            while (top < least && now[top] == lines[top])
                top++;
            while (foot < least - top && now[^(foot + 1)] == lines[lines.Count - foot - 1])
                foot++;
            if (lines.Count - foot > top)
                lines.RemoveRange(top, lines.Count - foot - top);
            if (now.Count - foot > top)
                lines.InsertRange(top, now[top..(now.Count - foot)]);
        }
        none.IsVisible = lines.Count == 0 && filter.Length > 0;
        bool all = AllExpanded;
        ExpandButton.IconKind = all ? "collapse-all" : "expand-all";
        ExpandButton.IsEnabled = filter.Length == 0;
        ThemedToolTip.Set(ExpandButton, all ? "Collapse all" : "Expand all");
        AutomationProperties.SetName(ExpandButton, all ? "Collapse all" : "Expand all");
        Fit();
        Refresh();
    }

    // Which the filter keeps: those it finds and all they hang from.
    private bool[] Kept(SceneTree tree, string filter)
    {
        var kept = new bool[tree.Count];
        for (int i = 0; i < kept.Length; i++)
            if (Matches(tree, i, filter))
                for (int at = i; at >= 0 && !kept[at]; at = tree.Above(at))
                    kept[at] = true;
        return kept;
    }

    // Sets the levels in by what the deepest line listed leaves its name.
    private void Fit()
    {
        double width = Bounds.Width > 0 ? Bounds.Width : 264;
        int deepest = lines.Count > 0 ? lines.Max(line => line.Depth) : 0;
        double step = deepest == 0 ? WidestStep : Math.Clamp(Math.Floor((width - NameRoom) / deepest), NarrowestStep, WidestStep);
        if (step == Step)
            return;
        Step = step;
        Refresh();
    }

    protected void Refresh()
    {
        foreach (TreeRow row in Rows)
            row.Refresh();
    }

    /// <summary>Whether every one with some under it is open.</summary>
    internal bool AllExpanded => trees.Count > 0 && trees.Select((tree, t) => (tree, t))
        .All(each => Enumerable.Range(0, each.tree.Count).All(item => each.tree.Under(item).Count == 0 || open.Contains(new ScenePick(each.t, item))));

    internal void ExpandAll(bool all)
    {
        open.Clear();
        for (int t = 0; t < trees.Count; t++)
        {
            open.Add(new ScenePick(t, -1));
            if (all)
                foreach (int root in trees[t].Roots)
                    Open(t, root, int.MaxValue);
        }
        Fill();
    }

    private void Toggle(TreeLine line)
    {
        // Filtered, all that's kept is open.
        if (line.Open is null || Filter.Text?.Trim() is { Length: > 0 })
            return;
        if (!open.Remove(line.Pick))
            open.Add(line.Pick);
        Fill();
    }

    /// <summary>A click on a line, on its chevron, or its second.</summary>
    internal void Click(TreeLine line, bool chevron, bool twice)
    {
        list.Focus();
        if (chevron || line.Item < 0)
        {
            Toggle(line);
            return;
        }
        Pick(line.Pick);
        if (twice)
            FrameRequested?.Invoke();
    }

    /// <summary>A key pressed on the tree: true when it is the tree's.</summary>
    internal virtual bool HandleKey(Key key, KeyModifiers keys)
    {
        TreeLine[] items = [.. lines.Where(line => line.Item >= 0)];
        if (items.Length == 0)
            return false;
        int at = Picked is { } pick ? Array.FindIndex(items, line => line.Pick == pick) : -1;
        switch (key)
        {
            case Key.Up:
                Pick(items[Math.Max(0, at - 1)].Pick);
                return true;
            case Key.Down:
                Pick(items[Math.Min(items.Length - 1, at + 1)].Pick);
                return true;
            case Key.Home:
                Pick(items[0].Pick);
                return true;
            case Key.End:
                Pick(items[^1].Pick);
                return true;
            case Key.Right when at >= 0:
                if (items[at].Open == false)
                    Toggle(items[at]);
                else if (items[at].Open == true)
                    Pick(items[at + 1].Pick);
                return true;
            case Key.Left when at >= 0:
                if (items[at].Open == true && Filter.Text is not { Length: > 0 })
                    Toggle(items[at]);
                else if (trees[items[at].Tree].Above(items[at].Item) is >= 0 and var above)
                    Pick(items[at].Pick with { Item = above });
                return true;
            case Key.Enter when at >= 0:
                FrameRequested?.Invoke();
                return true;
            case Key.C when keys == KeyModifiers.Control && at >= 0:
                CopyName();
                return true;
            case Key.Escape when Picked is not null:
                Pick(null);
                return true;
        }
        return false;
    }

    /// <summary>Copies the picked one's name.</summary>
    internal void CopyName()
    {
        if (Picked is { } pick)
            _ = Infrastructure.AppServices.Clipboard.SetTextAsync(trees[pick.Tree].NameOf(pick.Item));
    }

    /// <summary>Sets how tall the properties are, as dragging the line over them does: both keep some room.</summary>
    internal void ResizeProperties(double height)
    {
        propertiesHeight = Math.Max(60, height);
        FitProperties();
    }

    private void FitProperties() => properties.Height = Bounds.Height > 0 ? Math.Clamp(propertiesHeight, 0, Math.Max(60, Bounds.Height - 150)) : propertiesHeight;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        // Shown again, it's as the other tree was left.
        if (change.Property == IsVisibleProperty && IsVisible)
            FitProperties();
        if (change.Property != BoundsProperty)
            return;
        Fit();
        FitProperties();
    }

    // The app's quiet scroller, its bar over what it scrolls.
    internal static ScrollViewer Quiet(ScrollViewer scroller)
    {
        if (Application.Current?.TryGetResource("QuietOverlayScrollViewer", null, out object? theme) == true)
            scroller.Theme = (ControlTheme)theme!;
        return scroller;
    }
}

/// <summary>A row of a model's tree: its guides, its chevron, its icon and name, and at its end its materials' colours and its eye.</summary>
internal sealed class TreeRow : Border
{
    private const double ChevronCell = 16;

    private readonly Guides guides = new() { Height = TreePanel.RowHeight - 2 };
    private readonly LucideIcon chevron = new() { Width = 10, Height = 10, Weight = 1.8, Stroke = Ui.Theme.TextDim, IsHitTestVisible = false };
    private readonly LucideIcon icon = new() { Width = 13, Height = 13, Weight = 1.5, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center };
    private readonly Panel cell;

    private readonly TextBlock label = new()
    {
        FontFamily = Ui.Theme.UiFont,
        FontSize = Ui.Theme.FontSize,
        TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(6, 0, 4, 0),
    };

    // The most colours a row has room for.
    private const int MostColours = 4;

    private readonly StackPanel colours = new() { Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 6, 0), IsHitTestVisible = false };
    private readonly LucideIcon eyeIcon = new() { Width = 13, Height = 13, Weight = 1.5, Stroke = Ui.Theme.TextDim, IsHitTestVisible = false };
    private readonly Border eye;

    public TreeRow()
    {
        Height = TreePanel.RowHeight;
        BorderThickness = new Thickness(1);
        CornerRadius = Ui.Theme.ItemCorner;
        cell = new Panel { Width = ChevronCell, Children = { chevron } };
        foreach (Control left in new Control[] { guides, cell, icon })
            DockPanel.SetDock(left, Dock.Left);
        eye = new Border { Width = 20, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand), Child = eyeIcon, IsVisible = false };
        eye.PointerPressed += (_, e) =>
        {
            if (Line is not { } line || !e.GetCurrentPoint(eye).Properties.IsLeftButtonPressed)
                return;
            Tree?.ClickEye(line, e.KeyModifiers == KeyModifiers.Alt);
            e.Handled = true;
        };
        DockPanel.SetDock(colours, Dock.Right);
        DockPanel.SetDock(eye, Dock.Right);
        Child = new DockPanel { Children = { colours, eye, guides, cell, icon, label } };
        PointerPressed += (_, e) =>
        {
            if (Line is not { } line || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;
            double x = e.GetPosition(cell).X;
            Tree?.Click(line, line.Open is not null && x >= 0 && x < ChevronCell, e.ClickCount == 2);
            e.Handled = true;
        };
    }

    /// <summary>The line it shows: its DataContext, which another takes the place of as the tree scrolls.</summary>
    public TreeLine? Line => DataContext as TreeLine;

    /// <summary>The name shown; for tests.</summary>
    internal string Text => label.Text ?? "";

    /// <summary>Whether it's marked as the one picked.</summary>
    internal bool Marked { get; private set; }

    /// <summary>The colours shown at its end; for tests.</summary>
    internal int Colours => colours.Children.Count;

    /// <summary>Its eye, when it shows; for tests.</summary>
    internal string? Eye => eye.IsVisible ? eyeIcon.IconName : null;

    private TreePanel? Tree => this.FindAncestorOfType<TreePanel>();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsPointerOverProperty)
            Refresh();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Refresh();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Refresh();
    }

    private IReadOnlyList<uint> swatches = [];

    /// <summary>A material's colour, as a small square.</summary>
    internal static Border Swatch(uint colour, double size) => new()
    {
        Width = size, Height = size, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center,
        Background = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.FromRgb((byte)colour, (byte)(colour >> 8), (byte)(colour >> 16))),
    };

    internal void Refresh()
    {
        // A row let go of may still have a line that's no longer there.
        if (Line is not { } line || Tree is not { } tree || line.Tree >= tree.Trees.Count || line.Item >= tree.Trees[line.Tree].Count)
            return;
        Marked = line.Item >= 0 && tree.Picked == line.Pick;
        guides.Show(line, tree.Step);
        chevron.IsVisible = line.Open is not null;
        chevron.IconName = line.Open == true ? "chevron-down" : "chevron-right";
        (string name, IBrush ink) = line.Item < 0 ? ("box", Ui.Theme.TextDim) : tree.IconOf(line);
        icon.IconName = name;
        icon.Stroke = Marked ? Ui.Theme.Selection : line.Found ? ink : Ui.Theme.TextDim;
        // Its eye while the pointer is on it, or for as long as it's hidden.
        bool? shown = line.Item < 0 ? null : tree.ShownOf(line);
        eye.IsVisible = shown is not null && (IsPointerOver || shown == false);
        eyeIcon.IconName = shown == false ? "eye-off" : "eye";
        ThemedToolTip.Set(eye, shown == false ? "Show  (Alt+click: show only this)" : "Hide  (Alt+click: show only this)");
        icon.Opacity = label.Opacity = colours.Opacity = shown == false && !Marked ? .5 : 1;
        IReadOnlyList<uint> worn = line.Item < 0 ? [] : tree.ColoursOf(line);
        if (!worn.SequenceEqual(swatches))
        {
            swatches = worn;
            colours.Children.Clear();
            colours.Children.AddRange(worn.Take(MostColours).Select(colour => Swatch(colour, 8)));
        }
        colours.IsVisible = worn.Count > 0;
        label.Text = tree.NameOf(line);
        label.Foreground = Marked ? Ui.Theme.Text : line.Found ? Ui.Theme.TextRow : Ui.Theme.TextFaint;
        Background = Marked ? Ui.Theme.SelectionWash : IsPointerOver ? Ui.Theme.HoverBg : Brushes.Transparent;
        BorderBrush = Marked ? Ui.Theme.SelectionRing : Brushes.Transparent;
        AutomationProperties.SetName(this, label.Text);
    }

    // The tree's dotted guides: a line down for each level above that has more to come, and one across to the row.
    private sealed class Guides : Control
    {
        private TreeLine? line;
        private double step;

        public Guides() => IsHitTestVisible = false;

        public void Show(TreeLine shown, double room)
        {
            if (shown == line && room == step)
                return;
            (line, step) = (shown, room);
            Width = 2 + shown.Depth * room;
            InvalidateVisual();
        }

        public override void Render(DrawingContext context)
        {
            if (line is null)
                return;
            double middle = Math.Floor(Bounds.Height / 2);
            for (int depth = 0; depth < line.Depth; depth++)
            {
                // Under the chevron of the level above.
                double x = 2 + depth * step + Math.Floor(ChevronCell / 2);
                bool own = depth == line.Depth - 1, runs = depth >= 64 || (line.Runs & 1ul << depth) != 0;
                if (own || runs)
                    for (double y = -1; y < (runs ? Bounds.Height + 1 : middle + 1); y += 3)
                        context.FillRectangle(Ui.Theme.Guide, new Rect(x, y, 1, 1));
                if (own)
                    for (double at = x + 3; at < x + step - (line.Open is null ? 0 : 4); at += 3)
                        context.FillRectangle(Ui.Theme.Guide, new Rect(at, middle, 1, 1));
            }
        }
    }
}
