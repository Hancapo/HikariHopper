using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using HikariHopper.Core;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

/// <summary>
/// What narrows the shelf's objects to some of them (<see cref="WorldObjectFilter"/>): by size, by what they have and by
/// where they're from. A button each, that opens its choices and, with some made, says them and lets go of them.
/// </summary>
internal sealed class ObjectFilterBar : StackPanel
{
    // A size, what's about as large, and the letters of where it starts.
    private static readonly string[] Like = ["a bottle", "a chair", "a car", "a house", "a block"];
    private static readonly double[] Starts = [0, .5, 2, 10, 50];

    private static readonly (ObjectTraits Trait, string Icon, string Name, string Short)[] Has =
    [
        (ObjectTraits.Lights, "lightbulb", "Lights", "Lights"),
        (ObjectTraits.Collision, "brick-wall", "Embedded collision", "Collision"),
        (ObjectTraits.Breaks, "hh-fragment", "Pieces that break or move", "Breaks"),
        (ObjectTraits.Hours, "clock", "Only there at some hours", "Some hours"),
    ];

    private WorldIndex? world;
    private WorldObjectFolder? project;
    private Func<Func<WorldObjectFilter, IReadOnlyList<WorldObject>, IReadOnlyList<WorldObject>>, IReadOnlyList<WorldObject>>? among;

    public ObjectFilterBar()
    {
        Orientation = Orientation.Horizontal;
        Spacing = 6;
        BySize = new ObjectFilterButton("ruler", "Size", "Show only objects of some sizes", SizeRows);
        ByTrait = new ObjectFilterButton("list-filter", "Has", "Show only objects with lights, collision or moving pieces", TraitRows);
        BySource = new ObjectFilterButton("globe", "From", "Show only objects from some interiors, areas or DLCs", SourceRows);
        BySize.Cleared += () => Change(Filter.Size.Clear);
        ByTrait.Cleared += () => Change(() => Filter.Traits = ObjectTraits.None);
        BySource.Cleared += () => Change(Filter.Without.Clear);
        Children.AddRange([BySize, ByTrait, BySource]);
    }

    /// <summary>Another choice was made: the objects are others.</summary>
    public event Action? Changed;

    /// <summary>What's chosen.</summary>
    public WorldObjectFilter Filter { get; } = new();

    internal ObjectFilterButton BySize { get; }

    internal ObjectFilterButton ByTrait { get; }

    internal ObjectFilterButton BySource { get; }

    /// <summary>Whether its buttons are only their icons, for want of room.</summary>
    public bool Compact
    {
        set
        {
            foreach (ObjectFilterButton button in Children.OfType<ObjectFilterButton>())
                button.Compact = value;
        }
    }

    /// <summary>How wide it is with their names on its buttons.</summary>
    public double WholeWidth
    {
        get
        {
            ObjectFilterButton[] shown = [.. Children.OfType<ObjectFilterButton>().Where(button => button.IsVisible)];
            return shown.Sum(button => button.WholeWidth) + Spacing * (shown.Length - 1);
        }
    }

    /// <summary>Shows what's chosen of a world's objects.</summary>
    /// <param name="project">The folder of the mod open beside the world, a source of its own; none for null.</param>
    /// <param name="among">The objects a choice is counted among, once let through all the filter but its part.</param>
    public void Show(WorldIndex? world, WorldObjectFolder? project, Func<Func<WorldObjectFilter, IReadOnlyList<WorldObject>, IReadOnlyList<WorldObject>>, IReadOnlyList<WorldObject>> among)
    {
        (this.world, this.project, this.among) = (world, project, among);
        BySource.IsVisible = Sources.Count > 1;
        BySize.Says = SaidSize();
        var has = Has.Where(each => Filter.Traits.HasFlag(each.Trait)).ToArray();
        ByTrait.Says = has.Length == 0 ? null : has.Length <= 2 ? string.Join(", ", has.Select(each => each.Short)) : $"{has.Length} things";
        BySource.Says = SaidSource();
    }

    /// <summary>Lets go of all that's chosen.</summary>
    public void Clear() => Change(Filter.Clear);

    private void Change(Action change)
    {
        change();
        Changed?.Invoke();
    }

    private IReadOnlyList<(string Path, WorldObjectFolder Folder)> Sources => WorldObjectFilter.Sources(world?.ObjectFolders ?? [], project);

    private static string Metres(double length) => length.ToString("0.#", CultureInfo.CurrentCulture);

    private static string SizeName(int from, int to) => from == 0 ? $"Under {Metres(Starts[to + 1])} m"
        : to == WorldObjectFilter.Sizes - 1 ? $"Over {Metres(Starts[from])} m" : $"{Metres(Starts[from])} – {Metres(Starts[to + 1])} m";

    private string? SaidSize() => Filter.Size.Count == 0 ? null
        : Filter.Size.Max - Filter.Size.Min == Filter.Size.Count - 1 ? SizeName(Filter.Size.Min, Filter.Size.Max) : $"{Filter.Size.Count} sizes";

    private string? SaidSource()
    {
        var sources = Sources;
        string[] left = [.. sources.Select(source => source.Path).Where(path => !Filter.Without.Contains(path))];
        if (left.Length == sources.Count)
            return null;
        // By the folders they're in: all the updates are one.
        string[] Whole(Func<string, bool> has) => [.. Tops().Where(top => Paths(top).All(has)).Select(top => top.Name)];
        string[] with = Whole(path => !Filter.Without.Contains(path)), without = Whole(Filter.Without.Contains);
        return left.Length == 0 ? "Nothing"
            : left.Length == 1 ? left[0][(left[0].LastIndexOf('/') + 1)..]
            : with.Length == 1 && with.Length + without.Length == Tops().Count ? with[0]
            : without.Length == 1 && with.Length + without.Length == Tops().Count ? $"Without {without[0]}" : $"{left.Length} sources";
    }

    // The folders of where objects are from, one row each, and the paths of the sources in each.
    private List<WorldObjectFolder> Tops() => [.. project is null ? [] : new[] { project }, .. (world?.ObjectFolders ?? []).Where(folder => folder.BySource)];

    private static string[] Paths(WorldObjectFolder top) => top.Folders.Count > 0 ? [.. top.Folders.Select(inside => WorldObjectFilter.PathOf(top, inside))] : [top.Name];

    private IReadOnlyList<WorldObject> Among(bool size = true, bool traits = true, bool sources = true) =>
        world is null || among is null ? [] : among((filter, objects) => filter.Of(objects, world, project, size, traits, sources));

    private Control SizeRows() => new ObjectFilterRows([.. Enumerable.Range(0, WorldObjectFilter.Sizes).Select(size => new ObjectFilterRow(SizeName(size, size), Like[size])
    {
        IsOn = () => Filter.Size.Contains(size),
        Turn = () => Change(() =>
        {
            if (!Filter.Size.Remove(size))
                Filter.Size.Add(size);
            // All of them are none in particular.
            if (Filter.Size.Count == WorldObjectFilter.Sizes)
                Filter.Size.Clear();
        }),
    })], () =>
    {
        int[] counts = new int[WorldObjectFilter.Sizes];
        foreach (WorldObject item in Among(size: false))
            counts[world!.TraitsOf(item).Size]++;
        return counts;
    });

    private Control TraitRows() => new ObjectFilterRows([.. Has.Select(each => new ObjectFilterRow(each.Name, icon: each.Icon)
    {
        IsOn = () => Filter.Traits.HasFlag(each.Trait),
        Turn = () => Change(() => Filter.Traits ^= each.Trait),
    })], () =>
    {
        int[] counts = new int[Has.Length];
        foreach (WorldObject item in Among(traits: false))
        {
            ObjectTraits its = world!.TraitsOf(item).Traits;
            // With what's asked for already: they're to have all of it.
            for (int i = 0; i < Has.Length; i++)
                if ((its & (Filter.Traits | Has[i].Trait)) == (Filter.Traits | Has[i].Trait))
                    counts[i]++;
        }
        return counts;
    });

    private Control SourceRows()
    {
        var rows = new List<ObjectFilterRow>();
        var folders = new List<WorldObjectFolder>();
        void Add(WorldObjectFolder folder, string[] paths, bool inside)
        {
            bool Only() => !paths.Any(Filter.Without.Contains) && Sources.All(source => paths.Contains(source.Path) || Filter.Without.Contains(source.Path));
            folders.Add(folder);
            rows.Add(new ObjectFilterRow(folder.Name, icon: inside ? null : folder.Icon ?? "folder", ink: folder.Icon is null ? null : folder.Colour, inside: inside)
            {
                IsOn = () => paths.Count(Filter.Without.Contains) is var out_ && out_ == 0 ? true : out_ == paths.Length ? false : null,
                Turn = () => Change(() =>
                {
                    if (paths.Any(Filter.Without.Contains))
                        Filter.Without.ExceptWith(paths);
                    else
                        Filter.Without.UnionWith(paths);
                }),
                IsOnly = Only,
                Only = () => Change(() =>
                {
                    bool all = Only();
                    Filter.Without.Clear();
                    if (!all)
                        Filter.Without.UnionWith(Sources.Select(source => source.Path).Except(paths));
                }),
            });
        }
        foreach (WorldObjectFolder top in Tops())
        {
            Add(top, Paths(top), false);
            foreach (WorldObjectFolder inside in top.Folders)
                Add(inside, [WorldObjectFilter.PathOf(top, inside)], true);
        }
        return new ObjectFilterRows(rows, () =>
        {
            var these = new HashSet<WorldObject>(Among(sources: false), ReferenceEqualityComparer.Instance);
            return [.. folders.Select(folder => folder.Objects.Count(these.Contains))];
        });
    }
}

/// <summary>A button of <see cref="ObjectFilterBar"/>: what it narrows by, or what's chosen, ringed, with a cross that lets go of it.</summary>
internal sealed class ObjectFilterButton : Panel
{
    private readonly string name;
    private readonly ChromeToolButton face, clear;
    private readonly Border ring;
    private readonly LucideIcon icon, chevron;
    private readonly Func<Control> rows;
    private DropdownWindow? window;
    private long closedAt;
    private string? says;
    private bool compact;

    public ObjectFilterButton(string icon, string name, string tip, Func<Control> rows)
    {
        (this.name, this.rows) = (name, rows);
        Height = 26;
        face = new ChromeToolButton { Raised = true, CornerRadius = Ui.Theme.ControlCorner };
        ThemedToolTip.Set(face, tip);
        face.Click += (_, _) => Toggle();
        ring = new Border { BorderThickness = new Thickness(1), BorderBrush = Ui.Theme.BorderAccent, Background = Ui.Theme.AccentWash, CornerRadius = Ui.Theme.ControlCorner, IsHitTestVisible = false, IsVisible = false };
        this.icon = new LucideIcon { IconName = icon, Width = 13, Height = 13, Margin = new Thickness(8, 0), Weight = 1.5, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        chevron = new LucideIcon { IconName = "chevron-down", Width = 9, Height = 9, Margin = new Thickness(8, 0), Weight = 1.6, Stroke = Ui.Theme.TextDim, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        clear = new ChromeToolButton { IconKind = "close", IconSize = 10, Bordered = false, Width = 20, Height = 20, Margin = new Thickness(0, 0, 3, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(clear, $"Clear {name.ToLowerInvariant()} filter");
        clear.Click += (_, _) => Cleared?.Invoke();
        Children.AddRange([face, ring, this.icon, chevron, clear]);
        Refresh();
    }

    /// <summary>What's chosen is to be let go of.</summary>
    public event Action? Cleared;

    /// <summary>What's chosen, in a few words; null for nothing.</summary>
    public string? Says
    {
        get => says;
        set
        {
            says = value;
            Refresh();
        }
    }

    /// <summary>Whether it's only its icon.</summary>
    public bool Compact
    {
        get => compact;
        set
        {
            if (compact == value)
                return;
            compact = value;
            Refresh();
        }
    }

    /// <summary>Its choices, while they're open.</summary>
    internal ObjectFilterRows? Rows { get; private set; }

    private void Refresh()
    {
        string text = compact ? "" : says ?? name;
        face.Text = text;
        AutomationProperties.SetName(face, says is null ? name : $"{name}: {says}");
        if (says is null)
            face.ClearValue(Avalonia.Controls.Primitives.TemplatedControl.ForegroundProperty);
        else
            face.Foreground = Ui.Theme.Text;
        face.TakeInk();
        icon.Stroke = says is null ? Ui.Theme.TextDim : Ui.Theme.Text;
        icon.HorizontalAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        ring.IsVisible = says is not null;
        chevron.IsVisible = says is null && !compact;
        clear.IsVisible = says is not null && !compact;
        WholeWidth = WidthOf(says ?? name) + 52;
        Width = compact ? 30 : WholeWidth;
    }

    /// <summary>How wide it is when it's not only its icon.</summary>
    public double WholeWidth { get; private set; }

    /// <summary>How wide a button's text is.</summary>
    internal static double WidthOf(string text)
    {
        var said = new TextBlock { Text = text, FontFamily = Ui.Theme.UiFont, FontSize = Ui.Theme.FontSize };
        said.Measure(Size.Infinity);
        return Math.Ceiling(said.DesiredSize.Width);
    }

    /// <summary>Opens its choices, or closes them.</summary>
    internal void Toggle()
    {
        if (window is not null)
        {
            window.Close();
            return;
        }
        // The click may be the one that closed them.
        if (Ui.MotionClock.Since(closedAt).TotalMilliseconds < 400)
            return;
        Rows = (ObjectFilterRows)rows();
        window = DropdownWindow.OpenUnder(this, Rows, 4, left: true, tallest: Rows.Tallest);
        if (window is null)
        {
            Rows = null;
            return;
        }
        face.Sunken = true;
        window.Closed += (_, _) =>
        {
            window = null;
            Rows = null;
            closedAt = Ui.MotionClock.Timestamp;
            face.Sunken = false;
        };
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        window?.Close();
    }
}

/// <summary>
/// The choices of a filter, a row each; those inside another (the updates, the interiors), in a part of their own that
/// scrolls, shown once it's opened, one at a time.
/// </summary>
internal sealed class ObjectFilterRows : StackPanel
{
    // Of those inside another, how many are in sight.
    private const double InSight = 8.5;

    private readonly Func<IReadOnlyList<int>> count;

    public ObjectFilterRows(IReadOnlyList<ObjectFilterRow> rows, Func<IReadOnlyList<int>> count)
    {
        this.count = count;
        All = rows;
        Margin = Ui.Theme.MenuInset;
        MinWidth = 270;
        StackPanel? inside = null;
        ObjectFilterRow? over = null;
        foreach (ObjectFilterRow row in rows)
        {
            row.Chosen += Refresh;
            if (!row.Inside)
            {
                (inside, over) = (null, row);
                Children.Add(row);
                continue;
            }
            if (inside is null)
            {
                inside = new StackPanel();
                var scroller = new ScrollViewer { MaxHeight = ObjectFilterRow.RowHeight * InSight, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = inside };
                if (Application.Current?.TryGetResource("QuietScrollViewer", null, out object? theme) == true)
                    scroller.Theme = (ControlTheme)theme!;
                SmoothScrolling.Attach(scroller);
                scroller.IsVisible = false;
                Children.Add(scroller);
                ObjectFilterRow its = over!;
                its.Opens = true;
                groups.Add((its, scroller));
                its.OpenRequested += () => Open(its.IsOpen ? null : its);
            }
            inside.Children.Add(row);
        }
        // Its rows are in line whether they open or not.
        foreach (ObjectFilterRow row in groups.Count > 0 ? rows.Where(row => !row.Inside) : [])
            row.HasRoom = true;
        // As wide as the longest update's name asks for, so it isn't wider once they're shown.
        if (groups.Count > 0)
            MinWidth = 356;
        Tallest = ObjectFilterRow.RowHeight * (rows.Count(row => !row.Inside) + (groups.Count > 0 ? InSight : 0));
        // On the one with only some chosen.
        Open(groups.FirstOrDefault(group => group.Over.IsOn() is null).Over);
        Refresh();
    }

    // The rows with others inside, and what those are in.
    private readonly List<(ObjectFilterRow Over, ScrollViewer Inside)> groups = [];

    /// <summary>How tall they are with those inside one shown.</summary>
    public double Tallest { get; }

    // Shows those inside a row, and no others.
    private void Open(ObjectFilterRow? row)
    {
        foreach (var (over, inside) in groups)
            inside.IsVisible = over.IsOpen = over == row;
    }

    /// <summary>All of them, from the top.</summary>
    internal IReadOnlyList<ObjectFilterRow> All { get; }

    private void Refresh()
    {
        IReadOnlyList<int> counts = count();
        for (int i = 0; i < All.Count; i++)
            All[i].Refresh(counts[i]);
    }
}

/// <summary>A choice of a filter: whether it's made, what it is, and how many objects there are of it; pointed at, a way to choose it alone.</summary>
internal sealed class ObjectFilterRow : Border
{
    internal const double RowHeight = 26;

    private readonly SquareCheckBox box = new() { Padding = new Thickness(6, 5), Width = 24, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center };

    private readonly TextBlock count = new()
    {
        FontFamily = Ui.Theme.MonoFont, FontSize = Ui.Theme.SmallFontSize, Foreground = Ui.Theme.TextFaint, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 0),
    };

    private readonly ChromeToolButton only = new() { Width = 38, Height = 20, Bordered = false, IsVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 3, 0) };

    private readonly TextBlock label;

    public ObjectFilterRow(string name, string? hint = null, string? icon = null, uint? ink = null, bool inside = false)
    {
        (Label, Inside) = (name, inside);
        Height = RowHeight;
        CornerRadius = Ui.Theme.InnerCorner;
        Background = Brushes.Transparent;
        label = new TextBlock { Text = name, FontFamily = Ui.Theme.UiFont, FontSize = Ui.Theme.FontSize, Foreground = Ui.Theme.TextRow, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(box, name);
        AutomationProperties.SetName(only, $"Only {name}");
        var said = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Children = { cell, box } };
        chevron.IsVisible = false;
        cell.Children.Add(chevron);
        cell.Margin = new Thickness(0, 0, -7, 0);
        AutomationProperties.SetName(this, name);
        if (inside)
            box.Margin = new Thickness(38, 0, 0, 0);
        if (icon is not null)
            said.Children.Add(new LucideIcon { IconName = icon, Width = 14, Height = 14, Weight = 1.5, Stroke = ink is { } colour ? new SolidColorBrush(Color.FromUInt32(0xFF000000 | colour)).ToImmutable() : Ui.Theme.TextDim, VerticalAlignment = VerticalAlignment.Center });
        said.Children.Add(label);
        if (hint is not null)
            said.Children.Add(new TextBlock { Text = hint, FontFamily = Ui.Theme.UiFont, FontSize = 11, Foreground = Ui.Theme.TextFaint, VerticalAlignment = VerticalAlignment.Center });
        DockPanel.SetDock(count, Dock.Right);
        DockPanel.SetDock(only, Dock.Right);
        Child = new DockPanel { Children = { count, only, said } };
        box.Click += (_, _) => Choose(Turn);
        only.Click += (_, _) => Choose(Only);
        PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;
            if (Opens && e.GetPosition(cell).X < cell.Bounds.Width)
                OpenRequested?.Invoke();
            else
                Choose(Turn);
            e.Handled = true;
        };
    }

    private readonly LucideIcon chevron = new() { IconName = "chevron-right", Width = 11, Height = 11, Weight = 1.6, Stroke = Ui.Theme.TextDim, IsHitTestVisible = false };

    private readonly Panel cell = new() { Width = 18, Background = Brushes.Transparent, IsVisible = false };

    /// <summary>What's inside it is to be shown, or no longer.</summary>
    public event Action? OpenRequested;

    /// <summary>Whether there's room before it for a chevron.</summary>
    public bool HasRoom
    {
        set => cell.IsVisible = value;
    }

    /// <summary>Whether there are others inside it.</summary>
    public bool Opens
    {
        get => chevron.IsVisible;
        set => chevron.IsVisible = value;
    }

    /// <summary>Whether those are shown.</summary>
    public bool IsOpen
    {
        get;
        set
        {
            field = value;
            chevron.IconName = value ? "chevron-down" : "chevron-right";
        }
    }

    /// <summary>It was chosen, or no longer is, or alone.</summary>
    public event Action? Chosen;

    public string Label { get; }

    /// <summary>Whether it's one of those inside the one before.</summary>
    public bool Inside { get; }

    /// <summary>Whether it's chosen; null for some of what's inside it.</summary>
    public required Func<bool?> IsOn { get; init; }

    /// <summary>Chooses it, or no longer.</summary>
    public required Action Turn { get; init; }

    /// <summary>Whether it's the only one chosen.</summary>
    public Func<bool>? IsOnly { get; init; }

    /// <summary>Chooses it alone, or all of them again; none for null.</summary>
    public Action? Only { get; init; }

    /// <summary>How many objects it says there are of it; for tests.</summary>
    internal string? Counted => count.Text;

    private void Choose(Action? how)
    {
        how?.Invoke();
        Chosen?.Invoke();
    }

    /// <summary>Shows whether it's chosen, and how many there are of it.</summary>
    internal void Refresh(int objects)
    {
        bool? on = IsOn();
        box.IsThreeState = on is null;
        box.IsChecked = on;
        only.Text = IsOnly?.Invoke() == true ? "All" : "Only";
        count.Text = objects.ToString("N0", CultureInfo.CurrentCulture);
        label.Foreground = objects == 0 ? Ui.Theme.TextFaint : Ui.Theme.TextRow;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != IsPointerOverProperty)
            return;
        Background = IsPointerOver ? Ui.Theme.HoverChrome : Brushes.Transparent;
        // In the count's place, so it doesn't take room from the name.
        only.IsVisible = IsPointerOver && Only is not null;
        count.IsVisible = !only.IsVisible;
    }
}
