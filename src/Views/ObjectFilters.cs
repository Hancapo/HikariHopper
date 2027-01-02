using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;
using Hikari;
using HikariHopper.Core;

namespace HikariHopper.Views;

/// <summary>
/// What narrows the shelf's objects to some of them (<see cref="WorldObjectFilter"/>): by size, by what they have and by
/// where they're from. One button in the search field, that opens them all in a panel and says how many are in use.
/// </summary>
internal sealed class ObjectFilterButton : Panel
{
    /// <summary>The accent for words: lighter than its marks, to be read as well as the text beside it.</summary>
    internal static readonly IImmutableSolidColorBrush Ink = new ImmutableSolidColorBrush(Hikari.Theme.Lighter(Hikari.Theme.Accent.Color, 1.2));

    // A size's start, in metres.
    private static readonly double[] Starts = [0, .5, 2, 10, 50];

    internal static readonly (ObjectTraits Trait, string Icon, string Name, string Said, string Tip)[] Has =
    [
        (ObjectTraits.Lights, "lightbulb", "Lights", "lights", "With lights of its own"),
        (ObjectTraits.Collision, "brick-wall", "Collision", "collision", "With its collision in its own file"),
        (ObjectTraits.Breaks, "hh-fragment", "Moving parts", "moving parts", "With pieces that break off or move"),
        (ObjectTraits.Hours, "clock", "Set hours", "set hours", "Only there at some hours"),
    ];

    private readonly ChromeToolButton face = new() { Bordered = false, CornerRadius = Hikari.Theme.InnerCorner };
    private readonly LucideIcon icon = new() { IconName = "list-filter", Width = 13, Height = 13, Weight = 1.5, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock number = new() { FontFamily = Hikari.Theme.MonoFont, FontSize = Hikari.Theme.NoteFontSize, Foreground = Ink, VerticalAlignment = VerticalAlignment.Center };

    private WorldIndex? world;
    private WorldObjectFolder? project;
    private Func<Func<WorldObjectFilter, IReadOnlyList<WorldObject>, IReadOnlyList<WorldObject>>, IReadOnlyList<WorldObject>>? among;
    private DropdownWindow? window;
    private long closedAt;

    public ObjectFilterButton()
    {
        Height = Hikari.Theme.SmallButtonHeight;
        ThemedToolTip.Set(face, "Show only objects of some sizes, with lights or collision, or from some places");
        face.Click += (_, _) => Toggle();
        Children.AddRange([face, new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false, Children = { icon, number },
        }]);
        Refresh();
    }

    /// <summary>Another choice was made: the objects are others.</summary>
    public event Action? Changed;

    /// <summary>What's chosen.</summary>
    public WorldObjectFilter Filter { get; } = new();

    /// <summary>What its panel opens under: the field it's in.</summary>
    public Control? Under { get; init; }

    /// <summary>How many of the three are in use.</summary>
    public int Used => (Filter.Size.Count > 0 ? 1 : 0) + (Filter.Traits != ObjectTraits.None ? 1 : 0) + (Filter.Without.Count > 0 ? 1 : 0);

    /// <summary>What's chosen, in a few words ("0.5 – 10 m, with lights, no map areas"); empty for nothing.</summary>
    public string Says => string.Join(", ", new[] { SaidSize(), SaidTraits(), SaidSource() }.OfType<string>());

    /// <summary>Its choices, while they're open.</summary>
    internal ObjectFilterPanel? Panel { get; private set; }

    /// <summary>Shows what's chosen of a world's objects.</summary>
    /// <param name="project">The folder of the mod open beside the world, a source of its own; none for null.</param>
    /// <param name="among">The objects a choice is counted among, once let through all the filter but its part.</param>
    public void Show(WorldIndex? world, WorldObjectFolder? project, Func<Func<WorldObjectFilter, IReadOnlyList<WorldObject>, IReadOnlyList<WorldObject>>, IReadOnlyList<WorldObject>> among)
    {
        (this.world, this.project, this.among) = (world, project, among);
        Refresh();
    }

    /// <summary>Lets go of all that's chosen.</summary>
    public void Clear() => Change(Filter.Clear);

    internal void Change(Action change)
    {
        change();
        Changed?.Invoke();
        Refresh();
        Panel?.Refresh();
    }

    private void Refresh()
    {
        int used = Used;
        number.IsVisible = used > 0;
        number.Text = used.ToString(CultureInfo.CurrentCulture);
        icon.Stroke = used > 0 ? Ink : window is not null ? Hikari.Theme.Text : Hikari.Theme.TextDim;
        Width = used > 0 ? 36 : 24;
        AutomationProperties.SetName(face, used > 0 ? $"Filters: {Says}" : "Filters");
    }

    internal IReadOnlyList<(string Path, WorldObjectFolder Folder)> Sources => WorldObjectFilter.Sources(world?.ObjectFolders ?? [], project);

    // The folders of where objects are from, one row each, and the paths of the sources in each.
    internal List<WorldObjectFolder> Tops() => [.. project is null ? [] : new[] { project }, .. (world?.ObjectFolders ?? []).Where(folder => folder.BySource)];

    internal static string[] Paths(WorldObjectFolder top) => top.Folders.Count > 0 ? [.. top.Folders.Select(inside => WorldObjectFilter.PathOf(top, inside))] : [top.Name];

    private static string Metres(double length) => length.ToString("0.#", CultureInfo.CurrentCulture);

    /// <summary>A size in full, or those from one to another.</summary>
    internal static string SizeName(int from, int to) => from == 0 ? $"Under {Metres(Starts[to + 1])} m"
        : to == WorldObjectFilter.Sizes - 1 ? $"Over {Metres(Starts[from])} m" : $"{Metres(Starts[from])}–{Metres(Starts[to + 1])} m";

    /// <summary>A size as its segment says it.</summary>
    internal static string ShortSize(int size) => size == 0 ? $"< {Metres(Starts[1])}"
        : size == WorldObjectFilter.Sizes - 1 ? $"> {Metres(Starts[size])} m" : $"{Metres(Starts[size])}–{Metres(Starts[size + 1])}";

    private string? SaidSize() => Filter.Size.Count == 0 ? null
        : Filter.Size.Max - Filter.Size.Min == Filter.Size.Count - 1 ? SizeName(Filter.Size.Min, Filter.Size.Max).ToLowerInvariant() : $"{Filter.Size.Count} sizes";

    private string? SaidTraits()
    {
        string[] has = [.. Has.Where(each => Filter.Traits.HasFlag(each.Trait)).Select(each => each.Said)];
        return has.Length == 0 ? null : has.Length == 1 ? $"with {has[0]}" : $"with {string.Join(", ", has[..^1])} and {has[^1]}";
    }

    private string? SaidSource()
    {
        var sources = Sources;
        string[] left = [.. sources.Select(source => source.Path).Where(path => !Filter.Without.Contains(path))];
        if (left.Length == sources.Count)
            return null;
        // By the folders they're in: all the updates are one. In a sentence, but for a mod's name and DLC.
        string[] Whole(Func<string, bool> has) => [.. Tops().Where(top => Paths(top).All(has))
            .Select(top => top == project || top.Name is [_, var second, ..] && char.IsUpper(second) ? top.Name : top.Name.ToLowerInvariant())];
        string[] with = Whole(path => !Filter.Without.Contains(path)), without = Whole(Filter.Without.Contains);
        bool whole = with.Length + without.Length == Tops().Count;
        return left.Length == 0 ? "from nowhere"
            : whole && with.Length == 1 ? $"only {with[0]}"
            : whole && without.Length is 1 or 2 ? $"no {string.Join(" or ", without)}"
            : left.Length == 1 ? $"from {Last(left[0])}"
            : Filter.Without.Count == 1 ? $"no {Last(Filter.Without.First())}" : $"from {left.Length} places";
        static string Last(string path) => path[(path.LastIndexOf('/') + 1)..];
    }

    /// <summary>The objects a part of the filter is counted among: those all the rest of it lets through.</summary>
    internal IReadOnlyList<WorldObject> Among(bool size = true, bool traits = true, bool sources = true) =>
        world is null || among is null ? [] : among((filter, objects) => filter.Of(objects, world, project, size, traits, sources));

    internal (int Size, ObjectTraits Traits) TraitsOf(WorldObject item) => world!.TraitsOf(item);

    /// <summary>How wide a button's text is.</summary>
    internal static double WidthOf(string text)
    {
        var said = new TextBlock { Text = text, FontFamily = Hikari.Theme.UiFont, FontSize = Hikari.Theme.FontSize };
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
        if (Hikari.MotionClock.Since(closedAt).TotalMilliseconds < 400)
            return;
        Panel = new ObjectFilterPanel(this);
        window = DropdownWindow.OpenUnder(Under ?? this, Panel, 4, left: true, tallest: Panel.Tallest);
        if (window is null)
        {
            Panel = null;
            return;
        }
        window.Closed += (_, _) =>
        {
            window = null;
            Panel = null;
            closedAt = Hikari.MotionClock.Timestamp;
            Refresh();
        };
        Refresh();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        window?.Close();
    }
}

/// <summary>
/// All the choices of <see cref="ObjectFilterButton"/>: the sizes as a switch with any of them on, what objects have, and
/// where they're from, a row each. Those inside another (the updates, the interiors) are in a part of their own that
/// scrolls, shown once it's opened, one at a time.
/// </summary>
internal sealed class ObjectFilterPanel : StackPanel
{
    // Of those inside another, how many are in sight.
    private const double InSight = 8.5;

    // What's about as large as each size.
    private static readonly string[] Like = ["a bottle", "a chair", "a car", "a house", "a block"];

    private readonly ObjectFilterButton owner;
    private readonly ChromeToolButton clear;
    private readonly List<WorldObjectFolder> folders = [];

    // The rows with others inside, and what those are in.
    private readonly List<(ObjectFilterRow Over, ScrollViewer Inside)> groups = [];

    public ObjectFilterPanel(ObjectFilterButton owner)
    {
        this.owner = owner;
        Margin = Hikari.Theme.MenuInset;
        // As wide as the longest update's name asks for, so it isn't wider once they're shown.
        Width = 356;
        clear = new ChromeToolButton { Text = "Clear all", Bordered = false, Width = 62, Height = Hikari.Theme.SmallButtonHeight, CornerRadius = Hikari.Theme.InnerCorner, Foreground = ObjectFilterButton.Ink, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        clear.Click += (_, _) => owner.Clear();
        Sizes = [.. Enumerable.Range(0, WorldObjectFilter.Sizes).Select(SizeSegment)];
        Traits = [.. ObjectFilterButton.Has.Select(TraitRow)];
        Places = PlaceRows();
        Children.AddRange([
            new Panel { Height = 26, Children = { Heading("Size"), clear } },
            new Border
            {
                Height = 26, Margin = new Thickness(6, 0, 6, 4), Padding = new Thickness(2), Background = Hikari.Theme.InsetBg, CornerRadius = Hikari.Theme.ControlCorner,
                Child = Cells(1, WorldObjectFilter.Sizes, Sizes),
            },
            Heading("Has"),
            Cells(2, 2, Traits)]);
        // With only one place there's nothing to choose.
        if (Places.Count > 1)
        {
            Children.Add(Heading("From"));
            Stack();
        }
        Refresh();
        Measure(Size.Infinity);
        Tallest = DesiredSize.Height + (groups.Count > 0 ? ObjectFilterRow.RowHeight * InSight : 0);
        // On the one with only some chosen.
        Open(groups.FirstOrDefault(group => group.Over.IsOn() is null).Over);
    }

    /// <summary>How tall it is with those inside one shown.</summary>
    public double Tallest { get; }

    /// <summary>The sizes, smallest first.</summary>
    internal IReadOnlyList<ChromeToolButton> Sizes { get; }

    /// <summary>What objects can have.</summary>
    internal IReadOnlyList<ObjectFilterRow> Traits { get; }

    /// <summary>Where they can be from, each after the one it's inside.</summary>
    internal IReadOnlyList<ObjectFilterRow> Places { get; }

    private static TextBlock Heading(string text) => new()
    {
        Text = text, FontFamily = Hikari.Theme.UiFont, FontSize = Hikari.Theme.NoteFontSize, Foreground = Hikari.Theme.TextFaint, Height = 26, Padding = new Thickness(6, 6, 0, 0),
    };

    private static UniformGrid Cells(int rows, int columns, IEnumerable<Control> cells)
    {
        var grid = new UniformGrid { Rows = rows, Columns = columns };
        grid.Children.AddRange(cells);
        return grid;
    }

    private ChromeToolButton SizeSegment(int size)
    {
        var segment = new ChromeToolButton { Text = ObjectFilterButton.ShortSize(size), Bordered = false, InWell = true };
        string name = ObjectFilterButton.SizeName(size, size);
        AutomationProperties.SetName(segment, name);
        ThemedToolTip.Set(segment, $"{name}, like {Like[size]}");
        segment.Click += (_, _) => owner.Change(() =>
        {
            SortedSet<int> chosen = owner.Filter.Size;
            if (!chosen.Remove(size))
                chosen.Add(size);
            // All of them are none in particular.
            if (chosen.Count == WorldObjectFilter.Sizes)
                chosen.Clear();
        });
        return segment;
    }

    private ObjectFilterRow TraitRow((ObjectTraits Trait, string Icon, string Name, string Said, string Tip) each)
    {
        var row = new ObjectFilterRow(each.Name, icon: each.Icon, counts: false)
        {
            IsOn = () => owner.Filter.Traits.HasFlag(each.Trait),
            Turn = () => owner.Change(() => owner.Filter.Traits ^= each.Trait),
        };
        ThemedToolTip.Set(row, each.Tip);
        return row;
    }

    private List<ObjectFilterRow> PlaceRows()
    {
        var rows = new List<ObjectFilterRow>();
        HashSet<string> without = owner.Filter.Without;
        void Add(WorldObjectFolder folder, string[] paths, bool inside)
        {
            bool Only() => !paths.Any(without.Contains) && owner.Sources.All(source => paths.Contains(source.Path) || without.Contains(source.Path));
            folders.Add(folder);
            rows.Add(new ObjectFilterRow(folder.Name, icon: inside ? null : folder.Icon ?? "folder", ink: folder.Icon is null ? null : folder.Colour, inside: inside)
            {
                IsOn = () => paths.Count(without.Contains) is var out_ && out_ == 0 ? true : out_ == paths.Length ? false : null,
                Turn = () => owner.Change(() =>
                {
                    if (paths.Any(without.Contains))
                        without.ExceptWith(paths);
                    else
                        without.UnionWith(paths);
                }),
                IsOnly = Only,
                Only = () => owner.Change(() =>
                {
                    bool all = Only();
                    without.Clear();
                    if (!all)
                        without.UnionWith(owner.Sources.Select(source => source.Path).Except(paths));
                }),
            });
        }
        foreach (WorldObjectFolder top in owner.Tops())
        {
            Add(top, ObjectFilterButton.Paths(top), false);
            foreach (WorldObjectFolder inside in top.Folders)
                Add(inside, [WorldObjectFilter.PathOf(top, inside)], true);
        }
        return rows;
    }

    // Where they're from, those inside another in a part of its own.
    private void Stack()
    {
        StackPanel? inside = null;
        ObjectFilterRow? over = null;
        foreach (ObjectFilterRow row in Places)
        {
            if (!row.Inside)
            {
                (inside, over) = (null, row);
                Children.Add(row);
                continue;
            }
            if (inside is null)
            {
                inside = new StackPanel();
                var scroller = new ScrollViewer { MaxHeight = ObjectFilterRow.RowHeight * InSight, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = inside, IsVisible = false };
                if (Application.Current?.TryGetResource("QuietScrollViewer", null, out object? theme) == true)
                    scroller.Theme = (ControlTheme)theme!;
                SmoothScrolling.Attach(scroller);
                Children.Add(scroller);
                ObjectFilterRow its = over!;
                its.Opens = true;
                groups.Add((its, scroller));
                its.OpenRequested += () => Open(its.IsOpen ? null : its);
            }
            inside.Children.Add(row);
        }
        // Its rows are in line whether they open or not.
        foreach (ObjectFilterRow row in groups.Count > 0 ? Places.Where(row => !row.Inside) : [])
            row.HasRoom = true;
    }

    // Shows those inside a row, and no others.
    private void Open(ObjectFilterRow? row)
    {
        foreach (var (over, inside) in groups)
            inside.IsVisible = over.IsOpen = over == row;
    }

    /// <summary>Shows what's chosen, and what there is of the rest.</summary>
    internal void Refresh()
    {
        WorldObjectFilter filter = owner.Filter;
        clear.IsVisible = !filter.IsEmpty;

        int[] sizes = new int[WorldObjectFilter.Sizes];
        foreach (WorldObject item in owner.Among(size: false))
            sizes[owner.TraitsOf(item).Size]++;
        for (int i = 0; i < Sizes.Count; i++)
        {
            bool on = filter.Size.Contains(i);
            Sizes[i].Sunken = on;
            // Rounded where those on begin and end.
            double from = on && !filter.Size.Contains(i - 1) ? Hikari.Theme.InnerCorner.TopLeft : 0, to = on && !filter.Size.Contains(i + 1) ? Hikari.Theme.InnerCorner.TopLeft : 0;
            Sizes[i].CornerRadius = on ? new CornerRadius(from, to, to, from) : Hikari.Theme.InnerCorner;
            Sizes[i].Foreground = on ? Hikari.Theme.Text : sizes[i] == 0 ? Hikari.Theme.TextFaint : Hikari.Theme.TextRow;
            Sizes[i].TakeInk();
        }

        int[] traits = new int[Traits.Count];
        foreach (WorldObject item in owner.Among(traits: false))
        {
            ObjectTraits its = owner.TraitsOf(item).Traits;
            // With what's asked for already: they're to have all of it.
            for (int i = 0; i < traits.Length; i++)
                if ((its & (filter.Traits | ObjectFilterButton.Has[i].Trait)) == (filter.Traits | ObjectFilterButton.Has[i].Trait))
                    traits[i]++;
        }
        for (int i = 0; i < traits.Length; i++)
            Traits[i].Refresh(traits[i]);

        var these = new HashSet<WorldObject>(owner.Among(sources: false), ReferenceEqualityComparer.Instance);
        for (int i = 0; i < Places.Count; i++)
            Places[i].Refresh(folders[i].Objects.Count(these.Contains));
    }
}

/// <summary>A choice of a filter: whether it's made, what it is, and how many objects there are of it; pointed at, a way to choose it alone.</summary>
internal sealed class ObjectFilterRow : Border
{
    internal const double RowHeight = 26;

    private readonly SquareCheckBox box = new() { Padding = new Thickness(6, 5), Width = 24, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center };

    private readonly TextBlock count = new()
    {
        FontFamily = Hikari.Theme.MonoFont, FontSize = Hikari.Theme.SmallFontSize, Foreground = Hikari.Theme.TextFaint, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 0),
    };

    private readonly ChromeToolButton only = new() { Width = 38, Height = Hikari.Theme.SmallButtonHeight, Bordered = false, IsVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 3, 0) };

    private readonly TextBlock label;
    private readonly bool counts;

    public ObjectFilterRow(string name, string? icon = null, uint? ink = null, bool inside = false, bool counts = true)
    {
        (Label, Inside, this.counts) = (name, inside, counts);
        count.IsVisible = counts;
        Height = RowHeight;
        CornerRadius = Hikari.Theme.InnerCorner;
        Background = Brushes.Transparent;
        label = new TextBlock { Text = name, FontFamily = Hikari.Theme.UiFont, FontSize = Hikari.Theme.FontSize, Foreground = Hikari.Theme.TextRow, VerticalAlignment = VerticalAlignment.Center };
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
            said.Children.Add(new LucideIcon { IconName = icon, Width = 14, Height = 14, Weight = 1.5, Stroke = ink is { } colour ? new SolidColorBrush(Color.FromUInt32(0xFF000000 | colour)).ToImmutable() : Hikari.Theme.TextDim, VerticalAlignment = VerticalAlignment.Center });
        said.Children.Add(label);
        DockPanel.SetDock(count, Dock.Right);
        DockPanel.SetDock(only, Dock.Right);
        Child = new DockPanel { Children = { count, only, said } };
        box.Click += (_, _) => Turn!();
        only.Click += (_, _) => Only!();
        PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;
            if (Opens && e.GetPosition(cell).X < cell.Bounds.Width)
                OpenRequested?.Invoke();
            else
                Turn!();
            e.Handled = true;
        };
    }

    private readonly LucideIcon chevron = new() { IconName = "chevron-right", Width = 11, Height = 11, Weight = 1.6, Stroke = Hikari.Theme.TextDim, IsHitTestVisible = false };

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

    /// <summary>Shows whether it's chosen, and how many there are of it.</summary>
    internal void Refresh(int objects)
    {
        bool? on = IsOn();
        box.IsThreeState = on is null;
        box.IsChecked = on;
        only.Text = IsOnly?.Invoke() == true ? "All" : "Only";
        count.Text = objects.ToString("N0", CultureInfo.CurrentCulture);
        label.Foreground = objects == 0 ? Hikari.Theme.TextFaint : Hikari.Theme.TextRow;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != IsPointerOverProperty)
            return;
        Background = IsPointerOver ? Hikari.Theme.HoverChrome : Brushes.Transparent;
        // In the count's place, so it doesn't take room from the name.
        only.IsVisible = IsPointerOver && Only is not null;
        count.IsVisible = counts && !only.IsVisible;
    }
}
