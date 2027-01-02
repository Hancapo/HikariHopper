using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Hikari;
using HikariHopper.Core;

namespace HikariHopper.Views;

/// <summary>A line of the shelf's folders: the favourites, one of the game's, one inside it, or, with none, every object.</summary>
/// <param name="Folder">Its folder; none for every object.</param>
/// <param name="Parent">The line of the folder it's in; none for one that's in no other.</param>
/// <param name="Count">How many objects it says are in it.</param>
internal sealed record ObjectFolderLine(WorldObjectFolder? Folder, ObjectFolderLine? Parent, int Count)
{
    public string Name => Folder?.Name ?? "All objects";

    /// <summary>How many folders it's inside of.</summary>
    public int Depth { get; } = Parent is null ? 0 : Parent.Depth + 1;

    /// <summary>Its name after those of the folders it's in: folders in different ones can share a name.</summary>
    public string Path => Parent is null ? Name : $"{Parent.Path}/{Name}";

    public bool Opens => Folder is { Folders.Count: > 0 };

    /// <summary>Whether it's the user's favourites, not one of the game's.</summary>
    public bool Favourites { get; init; }
}

/// <summary>
/// The folders of the shelf's objects, down its left side: all of them, the user's favourites, then each folder with those in it once it's
/// opened. A click shows a folder's objects, and opens one of folders; its chevron opens and closes it only. The arrow
/// keys go through them.
/// </summary>
internal sealed class ObjectFolderTree : ScrollViewer
{
    internal const double RowHeight = Hikari.Theme.PanelRowHeight;

    private readonly ItemsControl list;
    private readonly SmoothScrolling wheel;
    private readonly AvaloniaList<ObjectFolderLine> lines = [];
    private readonly HashSet<string> opened = new(StringComparer.Ordinal); // by their paths
    private HashSet<string>? finding;

    // While something's looked for, those with what was found, and not the ones opened before, which are again after.
    private HashSet<string> open => finding ?? opened;

    public ObjectFolderTree()
    {
        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
        if (Application.Current?.TryGetResource("QuietScrollViewer", null, out object? theme) == true)
            Theme = (ControlTheme)theme!;
        list = new ItemsControl
        {
            Focusable = true,
            FocusAdorner = null,
            Background = Brushes.Transparent,
            ItemsSource = lines,
            ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel()),
            ItemTemplate = new FuncDataTemplate<ObjectFolderLine>((_, _) => new ObjectFolderRow(), supportsRecycling: true),
        };
        AutomationProperties.SetName(list, "Folders of objects");
        Content = list;
        wheel = SmoothScrolling.Attach(this);
        list.KeyDown += OnKey;
    }

    protected override Type StyleKeyOverride => typeof(ScrollViewer);

    /// <summary>Another folder was picked.</summary>
    public event Action? Changed;

    /// <summary>Enter: on to the folder's objects.</summary>
    public event Action? Entered;

    /// <summary>Escape: the keyboard goes back to the world.</summary>
    public event Action? Left;

    /// <summary>The folder picked; null for all the objects.</summary>
    public WorldObjectFolder? Picked { get; private set; }

    /// <summary>The lines shown, from the top.</summary>
    internal IReadOnlyList<ObjectFolderLine> Lines => lines;

    /// <summary>The rows drawn; for tests.</summary>
    internal IEnumerable<ObjectFolderRow> Rows => list.GetRealizedContainers().OfType<ContentPresenter>().Select(place => place.Child).OfType<ObjectFolderRow>();

    /// <summary>What's looked for, marked where a folder's name has it; none while nothing is.</summary>
    internal IReadOnlyList<string> Words { get; private set; } = [];

    /// <summary>
    /// Looks for something, or, with no words, no longer: the folders shown next have what's found of theirs, those of the
    /// paths in <paramref name="over"/> open.
    /// </summary>
    public void Look(IReadOnlyList<string> words, IEnumerable<string> over)
    {
        Words = words;
        finding = words.Count == 0 ? null : new HashSet<string>(over, StringComparer.Ordinal);
    }

    /// <summary>The path of the folder picked; null for all the objects.</summary>
    public string? PickedPath => Picked is null ? null : lines.FirstOrDefault(line => ReferenceEquals(line.Folder, Picked))?.Path;

    /// <summary>
    /// Shows a world's folders: those open stay so, and the one picked too if this world has it, or else the one it was in.
    /// </summary>
    /// <param name="pick">The path of the one to pick in its place, in ones opened to show it; empty for all the objects.</param>
    public void Show(IReadOnlyList<WorldObjectFolder> folders, int count, WorldObjectFolder favourites, string? pick = null)
    {
        string path = pick ?? PickedPath ?? "";
        if (pick is not null)
            for (int at = 0; (at = pick.IndexOf('/', at)) > 0; at++)
                open.Add(pick[..at]);
        lines.Clear();
        lines.Add(new ObjectFolderLine(null, null, count));
        if (finding is null || favourites.Objects.Count > 0 || path == favourites.Name)
            lines.Add(Line(favourites));
        foreach (WorldObjectFolder folder in folders)
        {
            var line = new ObjectFolderLine(folder, null, folder.Objects.Count);
            lines.Add(line);
            if (IsOpen(line))
                lines.AddRange(Inside(line));
        }
        ObjectFolderLine? picked = null;
        while (picked is null && path.Length > 0)
        {
            picked = lines.FirstOrDefault(line => line.Folder is not null && line.Path == path);
            path = path[..Math.Max(0, path.LastIndexOf('/'))];
        }
        Picked = picked?.Folder;
        Refresh();
        if (pick is not null)
            wheel.EnsureVisible(Math.Max(0, picked is null ? 0 : lines.IndexOf(picked)) * RowHeight, (picked is null ? 1 : lines.IndexOf(picked) + 1) * RowHeight);
    }

    private static ObjectFolderLine Line(WorldObjectFolder favourites) => new(favourites, null, favourites.Objects.Count) { Favourites = true };

    /// <summary>The favourites are others; the folder picked, if they were.</summary>
    public void ShowFavourites(WorldObjectFolder favourites)
    {
        for (int i = 0; i < lines.Count; i++)
            if (lines[i].Favourites)
            {
                if (ReferenceEquals(Picked, lines[i].Folder))
                    Picked = favourites;
                lines[i] = Line(favourites);
            }
        Refresh();
    }

    // The lines in one that's open, with those in each of them that is too.
    private IEnumerable<ObjectFolderLine> Inside(ObjectFolderLine line)
    {
        foreach (WorldObjectFolder folder in line.Folder!.Folders)
        {
            var inside = new ObjectFolderLine(folder, line, folder.Objects.Count);
            yield return inside;
            if (IsOpen(inside))
                foreach (ObjectFolderLine deeper in Inside(inside))
                    yield return deeper;
        }
    }

    internal bool IsOpen(ObjectFolderLine line) => line.Opens && open.Contains(line.Path);

    /// <summary>Opens a folder of folders, or closes it; closed over the one picked, it's picked in its place.</summary>
    internal void Toggle(ObjectFolderLine line)
    {
        int at = lines.IndexOf(line);
        if (at < 0 || !line.Opens)
            return;
        if (open.Add(line.Path))
        {
            lines.InsertRange(at + 1, Inside(line));
        }
        else
        {
            open.Remove(line.Path);
            int end = at + 1;
            bool inside = false;
            for (; end < lines.Count && lines[end].Depth > line.Depth; end++)
                inside |= ReferenceEquals(lines[end].Folder, Picked);
            lines.RemoveRange(at + 1, end - at - 1);
            if (inside)
                Pick(line);
        }
        Refresh();
    }

    /// <summary>Picks a line's folder, brought into sight.</summary>
    internal void Pick(ObjectFolderLine line)
    {
        bool same = ReferenceEquals(Picked, line.Folder);
        Picked = line.Folder;
        int at = lines.IndexOf(line);
        wheel.EnsureVisible(at * RowHeight, (at + 1) * RowHeight);
        Refresh();
        if (!same)
            Changed?.Invoke();
    }

    /// <summary>A click on a line, or on its chevron.</summary>
    internal void Click(ObjectFolderLine line, bool chevron)
    {
        list.Focus();
        if (chevron && line.Opens)
        {
            Toggle(line);
            return;
        }
        // One of folders opens as it's picked; once picked, a click closes and opens it.
        if (line.Opens && (!IsOpen(line) || ReferenceEquals(Picked, line.Folder)))
            Toggle(line);
        Pick(line);
    }

    private void Refresh()
    {
        foreach (ObjectFolderRow row in Rows)
            row.Refresh();
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        int at = 0;
        while (at < lines.Count - 1 && !ReferenceEquals(lines[at].Folder, Picked))
            at++;
        if (lines.Count == 0)
            return;
        ObjectFolderLine line = lines[at];
        switch (e.Key)
        {
            case Key.Up:
                Pick(lines[Math.Max(0, at - 1)]);
                break;
            case Key.Down:
                Pick(lines[Math.Min(lines.Count - 1, at + 1)]);
                break;
            case Key.Home:
                Pick(lines[0]);
                break;
            case Key.End:
                Pick(lines[^1]);
                break;
            case Key.Right when line.Opens && !IsOpen(line):
            case Key.Left when IsOpen(line):
                Toggle(line);
                break;
            case Key.Right when line.Opens:
                Pick(lines[at + 1]);
                break;
            case Key.Left when line.Parent is { } parent:
                Pick(parent);
                break;
            case Key.Left or Key.Right:
                break;
            case Key.Enter:
                Entered?.Invoke();
                break;
            case Key.Escape:
                Left?.Invoke();
                break;
            default:
                return;
        }
        e.Handled = true;
    }
}

/// <summary>A folder's row: its chevron, if it has folders, its icon and name, and how many objects are in it.</summary>
internal sealed class ObjectFolderRow : Border
{
    private const double ChevronCell = 20;

    private readonly LucideIcon chevron = new() { Width = 11, Height = 11, Weight = 1.6, Stroke = Hikari.Theme.TextDim, IsHitTestVisible = false };

    private readonly FileGlyph glyph = new() { Kind = "folder", Width = 16, Height = 16, IsHitTestVisible = false };

    // What its objects are for, in place of the folder's.
    private readonly LucideIcon icon = new() { Width = 16, Height = 16, Weight = 1.45, IsHitTestVisible = false };

    private readonly LucideIcon star = new() { IconName = "star", Width = 14, Height = 14, Margin = new Thickness(1, 0), Weight = 1.5, Stroke = Hikari.Theme.Brass, Filled = true, IsHitTestVisible = false };

    private readonly TextBlock label = new()
    {
        FontFamily = Hikari.Theme.UiFont,
        FontSize = Hikari.Theme.FontSize,
        TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        Margin = new Thickness(7, 0, 8, 0),
    };

    private readonly TextBlock count = new()
    {
        FontFamily = Hikari.Theme.MonoFont,
        FontSize = Hikari.Theme.SmallFontSize,
        Foreground = Hikari.Theme.TextFaint,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        Margin = new Thickness(0, 0, 7, 0),
    };

    private readonly Panel cell;

    public ObjectFolderRow()
    {
        Height = ObjectFolderTree.RowHeight;
        BorderThickness = new Thickness(1);
        CornerRadius = Hikari.Theme.ItemCorner;
        cell = new Panel { Width = ChevronCell, Children = { chevron } };
        DockPanel.SetDock(cell, Dock.Left);
        DockPanel.SetDock(glyph, Dock.Left);
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(star, Dock.Left);
        DockPanel.SetDock(count, Dock.Right);
        Child = new DockPanel { Children = { cell, glyph, icon, star, count, label } };
        PointerPressed += (_, e) =>
        {
            if (Line is not { } line || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;
            Tree?.Click(line, e.GetPosition(cell).X < ChevronCell);
            e.Handled = true;
        };
        Refresh();
    }

    /// <summary>The line it shows: its DataContext, which another takes the place of as the folders scroll.</summary>
    public ObjectFolderLine? Line => DataContext as ObjectFolderLine;

    private ObjectFolderTree? Tree => this.FindAncestorOfType<ObjectFolderTree>();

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

    // The few colours there are, each made once.
    private static readonly Dictionary<uint, IBrush> Inks = [];

    private static IBrush Ink(uint colour)
    {
        if (!Inks.TryGetValue(colour, out IBrush? ink))
            Inks[colour] = ink = new SolidColorBrush(Color.FromUInt32(0xFF000000 | colour)).ToImmutable();
        return ink;
    }

    /// <summary>The icon it has in place of a folder's; for tests.</summary>
    internal string? Icon => icon.IsVisible ? icon.IconName : null;

    internal void Refresh()
    {
        if (Line is not { } line)
            return;
        ObjectFolderTree? tree = Tree;
        bool picked = tree is not null && ReferenceEquals(tree.Picked, line.Folder);
        chevron.IsVisible = line.Opens;
        chevron.IconName = tree?.IsOpen(line) == true ? "chevron-down" : "chevron-right";
        cell.Margin = new Thickness(16 * line.Depth, 0, 0, 0);
        icon.IconName = line.Folder is null ? "hh-all" : line.Folder.Icon ?? "";
        icon.Stroke = line.Folder is null ? Hikari.Theme.TextDim : Ink(line.Folder.Colour);
        icon.IsVisible = !line.Favourites && icon.IconName.Length > 0;
        glyph.IsVisible = !line.Favourites && !icon.IsVisible;
        star.IsVisible = line.Favourites;
        Name(line.Folder is null && tree is { Words.Count: > 0 } ? "All results" : line.Name, tree?.Words ?? []);
        label.Foreground = picked ? Hikari.Theme.Text : Hikari.Theme.TextRow;
        count.Text = line.Count.ToString("N0", CultureInfo.CurrentCulture);
        Background = picked ? Hikari.Theme.SelectionWash : IsPointerOver ? Hikari.Theme.HoverChrome : Brushes.Transparent;
        BorderBrush = picked ? Hikari.Theme.SelectionRing : Brushes.Transparent;
        AutomationProperties.SetName(this, line.Name);
    }

    // Its name, with the start of each word that's looked for marked.
    private void Name(string name, IReadOnlyList<string> words)
    {
        (int At, int Length)[] marks = Line!.Folder is null ? [] : [.. words.Select(word => (At: WorldObjectSearch.At(name, word), word.Length)).Where(mark => mark.At >= 0).OrderBy(mark => mark.At)];
        if (marks.Length == 0)
        {
            label.Inlines?.Clear();
            label.Text = name;
            return;
        }
        label.Text = null;
        var runs = new InlineCollection();
        int done = 0;
        foreach (var (at, length) in marks)
        {
            if (at < done)
                continue;
            if (at > done)
                runs.Add(new Run(name[done..at]));
            runs.Add(new Run(name.Substring(at, length)) { Background = Hikari.Theme.AccentMuted, Foreground = Hikari.Theme.Text });
            done = at + length;
        }
        if (done < name.Length)
            runs.Add(new Run(name[done..]));
        label.Inlines = runs;
    }
}
