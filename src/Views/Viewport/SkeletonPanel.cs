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

/// <summary>A line of the skeleton's tree: a bone, or with several skeletons the name of one (<see cref="Bone"/> -1).</summary>
/// <param name="Open">Whether the bones under it are listed; null for one with none.</param>
/// <param name="Runs">The levels above whose guides run on past it: a bit for each that has more to come.</param>
/// <param name="Found">Whether it's what the filter looks for, not only on the way to it.</param>
internal sealed record BoneLine(int Skeleton, int Bone, int Depth, bool? Open, ulong Runs, bool Found)
{
    public BoneShapes.Pick Pick => new(Skeleton, Bone);
}

/// <summary>
/// A model's skeleton: its bones as a tree, each under the one it hangs from, and below it the properties of the one
/// picked, here or on the model. The line between them is dragged to give either more room.
/// </summary>
internal sealed class SkeletonPanel : UserControl
{
    internal const double RowHeight = 22;

    // Up to this many bones are all listed at first; of more, only the first levels.
    private const int AllOpen = 80;
    private const int FirstLevels = 3;

    // The room each level is set in by, less where the tree goes deep: a hand's bones are a dozen levels down.
    private const double WidestStep = 14, NarrowestStep = 6, NameRoom = 160;

    private readonly ItemsControl list;
    private readonly SmoothScrolling wheel;
    private readonly AvaloniaList<BoneLine> lines = [];
    private readonly HashSet<BoneShapes.Pick> open = [];
    private readonly TextBlock none = new()
    {
        Text = "No bones match", Margin = new Thickness(12, 8), FontFamily = Ui.Theme.UiFont, FontSize = Ui.Theme.FontSize, Foreground = Ui.Theme.TextFaint, IsVisible = false,
    };

    // How tall the properties are, as they were last left.
    private static double propertiesHeight = 304;
    private double? dragged;

    private IReadOnlyList<SceneSkeleton> skeletons = [];

    public SkeletonPanel()
    {
        Filter = new FlatTextField { Height = 26, LeadingIcon = "search", PlaceholderText = "Filter bones" };
        AutomationProperties.SetName(Filter, "Filter bones");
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
            ItemTemplate = new FuncDataTemplate<BoneLine>((_, _) => new BoneRow(), supportsRecycling: true),
        };
        AutomationProperties.SetName(list, "Bones");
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
            dragged = e.GetPosition(this).Y + Properties.Height;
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
        Properties.Height = propertiesHeight;
        Properties.ParentRequested += () =>
        {
            if (Picked is { } pick && skeletons[pick.Skeleton].Above(pick.Bone) is >= 0 and var above)
                Pick(new BoneShapes.Pick(pick.Skeleton, above));
        };
        DockPanel.SetDock(Properties, Dock.Bottom);
        Content = new DockPanel { Children = { tools, Properties, Divider, new Panel { Children = { scroller, none } } } };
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

    /// <summary>Another bone is picked, or none.</summary>
    public event Action? PickChanged;

    /// <summary>Asks for the camera to be turned to the bone picked.</summary>
    public event Action? FrameRequested;

    internal FlatTextField Filter { get; }

    /// <summary>Lists every bone, or only those that hang from none.</summary>
    internal ChromeToolButton ExpandButton { get; }

    /// <summary>The line dragged to give the tree or the properties more room.</summary>
    internal Border Divider { get; }

    /// <summary>The picked bone's properties.</summary>
    internal BoneProperties Properties { get; } = new();

    /// <summary>The lines listed, from the top.</summary>
    internal IReadOnlyList<BoneLine> Lines => lines;

    /// <summary>The rows drawn; for tests.</summary>
    internal IEnumerable<BoneRow> Rows => list.GetRealizedContainers().OrderBy(list.IndexFromContainer).OfType<ContentPresenter>()
        .Select(place => place.Child).OfType<BoneRow>();

    /// <summary>How far in each level is set.</summary>
    internal double Step { get; private set; } = WidestStep;

    /// <summary>The bone picked.</summary>
    public BoneShapes.Pick? Picked { get; private set; }

    /// <summary>The skeletons listed. The same bones again, as when a model is read again, keep what is open and picked.</summary>
    public IReadOnlyList<SceneSkeleton> Skeletons
    {
        get => skeletons;
        set
        {
            bool same = skeletons.Count > 0 && value.Count == skeletons.Count && value.Zip(skeletons).All(pair => pair.First.Same(pair.Second));
            skeletons = value;
            if (!same)
            {
                Picked = null;
                open.Clear();
                Filter.Text = "";
                bool all = value.Sum(skeleton => skeleton.Bones.Count) <= AllOpen;
                for (int i = 0; i < value.Count; i++)
                {
                    open.Add(new BoneShapes.Pick(i, -1));
                    foreach (int root in value[i].Roots)
                        Open(i, root, all ? int.MaxValue : FirstLevels);
                }
            }
            Fill();
            ShowProperties();
            if (!same)
                PickChanged?.Invoke();
        }
    }

    private void Open(int skeleton, int bone, int levels)
    {
        if (levels == 0 || skeletons[skeleton].Under(bone).Count == 0)
            return;
        open.Add(new BoneShapes.Pick(skeleton, bone));
        foreach (int each in skeletons[skeleton].Under(bone))
            Open(skeleton, each, levels - 1);
    }

    /// <summary>The bone picked, by name; for its row, its properties and copying.</summary>
    internal SceneBone? PickedBone => Picked is { } pick ? skeletons[pick.Skeleton].Bones[pick.Bone] : null;

    internal SceneBone BoneOf(BoneLine line) => skeletons[line.Skeleton].Bones[line.Bone];

    internal string NameOf(BoneLine line) => line.Bone < 0 ? skeletons[line.Skeleton].Name : BoneOf(line).Name;

    /// <summary>Picks a bone, the tree opened to it and it brought into sight; null picks none.</summary>
    public void Pick(BoneShapes.Pick? pick)
    {
        if (pick is { } bone)
        {
            open.Add(new BoneShapes.Pick(bone.Skeleton, -1));
            for (int above = skeletons[bone.Skeleton].Above(bone.Bone); above >= 0; above = skeletons[bone.Skeleton].Above(above))
                open.Add(bone with { Bone = above });
            // One the filter leaves out is picked on the model: the filter gives way.
            if (!lines.Any(line => line.Pick == bone))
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
            Properties.Show(skeletons[pick.Skeleton], pick.Bone);
        else
            Properties.Show(null, 0);
    }

    private int IndexOf(BoneShapes.Pick pick)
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
        var now = new List<BoneLine>();
        for (int s = 0; s < skeletons.Count; s++)
        {
            SceneSkeleton skeleton = skeletons[s];
            bool[]? kept = filter.Length > 0 ? Kept(skeleton, filter) : null;
            int[] roots = [.. skeleton.Roots.Where(root => kept?[root] != false)];
            if (roots.Length == 0)
                continue;
            bool named = skeletons.Count > 1, listed = !named || kept is not null || open.Contains(new BoneShapes.Pick(s, -1));
            if (named)
                now.Add(new BoneLine(s, -1, 0, listed, 0, true));
            if (listed)
                for (int i = 0; i < roots.Length; i++)
                    Add(s, skeleton, kept, roots[i], named ? 1 : 0, 0, i == roots.Length - 1);
        }

        void Add(int s, SceneSkeleton skeleton, bool[]? kept, int bone, int depth, ulong runs, bool last)
        {
            // Its own level's guide runs on past it while it isn't the last there.
            if (depth is > 0 and < 64 && !last)
                runs |= 1ul << depth - 1;
            int[] under = [.. skeleton.Under(bone).Where(each => kept?[each] != false)];
            bool shown = kept is not null || open.Contains(new BoneShapes.Pick(s, bone));
            now.Add(new BoneLine(s, bone, depth, under.Length > 0 ? shown : null, runs, kept is null || Matches(skeleton.Bones[bone], filter)));
            if (shown)
                for (int i = 0; i < under.Length; i++)
                    Add(s, skeleton, kept, under[i], depth + 1, runs, i == under.Length - 1);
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

    private static bool Matches(SceneBone bone, string filter) => bone.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
        || bone.Tag.ToString(System.Globalization.CultureInfo.InvariantCulture) == filter;

    // Which bones the filter keeps: those it finds and all they hang from.
    private static bool[] Kept(SceneSkeleton skeleton, string filter)
    {
        var kept = new bool[skeleton.Bones.Count];
        for (int i = 0; i < kept.Length; i++)
            if (Matches(skeleton.Bones[i], filter))
                for (int at = i; at >= 0 && !kept[at]; at = skeleton.Above(at))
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

    private void Refresh()
    {
        foreach (BoneRow row in Rows)
            row.Refresh();
    }

    /// <summary>Whether every bone with some under it is open.</summary>
    internal bool AllExpanded => skeletons.Count > 0 && skeletons.Select((skeleton, s) => (skeleton, s))
        .All(each => Enumerable.Range(0, each.skeleton.Bones.Count).All(bone => each.skeleton.Under(bone).Count == 0 || open.Contains(new BoneShapes.Pick(each.s, bone))));

    internal void ExpandAll(bool all)
    {
        open.Clear();
        for (int s = 0; s < skeletons.Count; s++)
        {
            open.Add(new BoneShapes.Pick(s, -1));
            if (all)
                foreach (int root in skeletons[s].Roots)
                    Open(s, root, int.MaxValue);
        }
        Fill();
    }

    private void Toggle(BoneLine line)
    {
        // Filtered, all that's kept is open.
        if (line.Open is null || Filter.Text?.Trim() is { Length: > 0 })
            return;
        if (!open.Remove(line.Pick))
            open.Add(line.Pick);
        Fill();
    }

    /// <summary>A click on a line, on its chevron, or its second.</summary>
    internal void Click(BoneLine line, bool chevron, bool twice)
    {
        list.Focus();
        if (chevron || line.Bone < 0)
        {
            Toggle(line);
            return;
        }
        Pick(line.Pick);
        if (twice)
            FrameRequested?.Invoke();
    }

    /// <summary>A key pressed on the tree: true when it is the tree's.</summary>
    internal bool HandleKey(Key key, KeyModifiers keys)
    {
        BoneLine[] bones = [.. lines.Where(line => line.Bone >= 0)];
        if (bones.Length == 0)
            return false;
        int at = Picked is { } pick ? Array.FindIndex(bones, line => line.Pick == pick) : -1;
        switch (key)
        {
            case Key.Up:
                Pick(bones[Math.Max(0, at - 1)].Pick);
                return true;
            case Key.Down:
                Pick(bones[Math.Min(bones.Length - 1, at + 1)].Pick);
                return true;
            case Key.Home:
                Pick(bones[0].Pick);
                return true;
            case Key.End:
                Pick(bones[^1].Pick);
                return true;
            case Key.Right when at >= 0:
                if (bones[at].Open == false)
                    Toggle(bones[at]);
                else if (bones[at].Open == true)
                    Pick(bones[at + 1].Pick);
                return true;
            case Key.Left when at >= 0:
                if (bones[at].Open == true && Filter.Text is not { Length: > 0 })
                    Toggle(bones[at]);
                else if (skeletons[bones[at].Skeleton].Above(bones[at].Bone) is >= 0 and var above)
                    Pick(bones[at].Pick with { Bone = above });
                return true;
            case Key.Enter when at >= 0:
                FrameRequested?.Invoke();
                return true;
            case Key.C when keys == KeyModifiers.Control && at >= 0:
                Properties.CopyName();
                return true;
            case Key.Escape when Picked is not null:
                Pick(null);
                return true;
        }
        return false;
    }

    /// <summary>Sets how tall the properties are, as dragging the line over them does: both keep some room.</summary>
    internal void ResizeProperties(double height)
    {
        propertiesHeight = Math.Max(60, height);
        FitProperties();
    }

    private void FitProperties() => Properties.Height = Bounds.Height > 0 ? Math.Clamp(propertiesHeight, 0, Math.Max(60, Bounds.Height - 150)) : propertiesHeight;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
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

/// <summary>A row of the skeleton's tree: its guides, its chevron, and its name.</summary>
internal sealed class BoneRow : Border
{
    private const double ChevronCell = 16;

    private readonly Guides guides = new() { Height = SkeletonPanel.RowHeight - 2 };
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

    public BoneRow()
    {
        Height = SkeletonPanel.RowHeight;
        BorderThickness = new Thickness(1);
        CornerRadius = Ui.Theme.ItemCorner;
        cell = new Panel { Width = ChevronCell, Children = { chevron } };
        foreach (Control left in new Control[] { guides, cell, icon })
            DockPanel.SetDock(left, Dock.Left);
        Child = new DockPanel { Children = { guides, cell, icon, label } };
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
    public BoneLine? Line => DataContext as BoneLine;

    /// <summary>The name shown; for tests.</summary>
    internal string Text => label.Text ?? "";

    /// <summary>Whether it's marked as the bone picked.</summary>
    internal bool Marked { get; private set; }

    private SkeletonPanel? Tree => this.FindAncestorOfType<SkeletonPanel>();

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

    internal void Refresh()
    {
        // A row let go of may still have a line that's no longer there.
        if (Line is not { } line || Tree is not { } tree || line.Skeleton >= tree.Skeletons.Count || line.Bone >= tree.Skeletons[line.Skeleton].Bones.Count)
            return;
        Marked = line.Bone >= 0 && tree.Picked == line.Pick;
        guides.Show(line, tree.Step);
        chevron.IsVisible = line.Open is not null;
        chevron.IconName = line.Open == true ? "chevron-down" : "chevron-right";
        icon.IconName = line.Bone < 0 ? "box" : "bone";
        icon.Stroke = Marked ? Ui.Theme.Selection : line.Bone < 0 || !line.Found ? Ui.Theme.TextDim : BoneProperties.Ink;
        label.Text = tree.NameOf(line);
        label.Foreground = Marked ? Ui.Theme.Text : line.Found ? Ui.Theme.TextRow : Ui.Theme.TextFaint;
        Background = Marked ? Ui.Theme.SelectionWash : IsPointerOver ? Ui.Theme.HoverBg : Brushes.Transparent;
        BorderBrush = Marked ? Ui.Theme.SelectionRing : Brushes.Transparent;
        AutomationProperties.SetName(this, label.Text);
    }

    // The tree's dotted guides: a line down for each level above that has more to come, and one across to the row.
    private sealed class Guides : Control
    {
        private BoneLine? line;
        private double step;

        public Guides() => IsHitTestVisible = false;

        public void Show(BoneLine shown, double room)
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
