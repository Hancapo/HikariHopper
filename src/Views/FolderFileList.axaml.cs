using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Hikari;
using HikariHopper.ViewModels;
using PathSegment = HikariHopper.ViewModels.PathSegment;

namespace HikariHopper.Views;

/// <summary>
/// The files of an open one's folder, of its kind, that one marked. A click shows another in the temporary tab, a
/// double-click keeps it. A switch lists its files of another kind, when it has any. Its DataContext is the tab.
/// </summary>
public partial class FolderFileList : UserControl
{
    private readonly SmoothScrolling wheel;
    private ExplorerViewModel? tab;
    // The kinds the switch offers, side by side.
    private IReadOnlyList<TabFileKind> kinds = [];

    public FolderFileList()
    {
        InitializeComponent();
        wheel = SmoothScrolling.Attach(Scroller);
        KindSwitch.SideRequested += (_, side) => tab?.ListedKind = kinds[side];
        Avalonia.Automation.AutomationProperties.SetName(KindSwitch, "Files listed");
    }

    internal string Current => tab?.FileName ?? "";

    // Names that go by with another extension beside them (a model and its collision): those rows say theirs.
    private HashSet<string> shared = [];

    /// <summary>
    /// What a row says: the name alone, or whole when only its extension tells it from another; a text's always, whose
    /// extension says what it is for.
    /// </summary>
    internal string LabelOf(string name) => tab?.ListedKind == TabFileKind.Text ? name
        : Path.GetFileNameWithoutExtension(name) is var stem && shared.Contains(stem) ? name : stem;

    /// <summary>The rows drawn, for tests.</summary>
    internal IReadOnlyList<FolderFileRow> Rows =>
        [.. Files.GetRealizedContainers().OfType<ContentPresenter>().Select(row => row.Child).OfType<FolderFileRow>()];

    internal void Open(string name, bool keep) => tab?.OpenFolderFile(name, keep);

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (tab is not null)
            tab.PropertyChanged -= OnTabChanged;
        tab = DataContext as ExplorerViewModel;
        if (tab is not null)
            tab.PropertyChanged += OnTabChanged;
        Refresh();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Refresh();
    }

    private void OnTabChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ExplorerViewModel.TabTitle) or nameof(ExplorerViewModel.FilePath)
            or nameof(ExplorerViewModel.ListedKind) or nameof(ExplorerViewModel.FolderKinds))
            Refresh();
    }

    private void Refresh()
    {
        if (tab is null)
            return;
        PathSegment? folder = tab.NavigationPathSegments.LastOrDefault();
        FolderName.Text = folder?.Label ?? tab.RootTitle;
        FolderGlyph.Kind = folder?.Archive == true || folder is null && tab.ArchiveIsRoot ? "archive" : "folder";
        RefreshKinds(tab);
        shared = [.. tab.FolderFiles.GroupBy(item => Path.GetFileNameWithoutExtension(item.Name), StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Skip(1).Any()).Select(group => group.Key)];
        foreach (FolderFileRow row in Rows)
            row.Refresh();
        Dispatcher.UIThread.Post(ShowCurrent, DispatcherPriority.Loaded);
    }

    private void RefreshKinds(ExplorerViewModel tab)
    {
        if (!kinds.SequenceEqual(tab.FolderKinds))
        {
            kinds = tab.FolderKinds;
            KindSwitch.Sides.Clear();
            KindSwitch.Sides.AddRange(kinds.Select(kind => new SwitchSide
            {
                Icon = kind switch { TabFileKind.Model => "models", TabFileKind.Textures => "textures", TabFileKind.Animation => "play", _ => "text" },
                Label = kind switch { TabFileKind.Model => "Models", TabFileKind.Textures => "Texture dictionaries", TabFileKind.Animation => "Animations", _ => "Text files" },
                Width = 26, IconSize = 13,
            }));
        }
        KindSwitch.IsVisible = kinds.Count > 1;
        KindSwitch.SelectedIndex = kinds.ToList().IndexOf(tab.ListedKind);
    }

    private void ShowCurrent()
    {
        int index = tab?.FolderFiles.ToList().FindIndex(item => string.Equals(item.Name, Current, StringComparison.OrdinalIgnoreCase)) ?? -1;
        if (index >= 0)
            wheel.EnsureVisible(index * Hikari.Theme.RowHeight, (index + 1) * Hikari.Theme.RowHeight);
    }
}

/// <summary>One file of the folder: its mark and its name, washed as the folder tree's current row when it is the one open.</summary>
public sealed class FolderFileRow : Border
{
    public static readonly StyledProperty<EntryItem?> ItemProperty = AvaloniaProperty.Register<FolderFileRow, EntryItem?>(nameof(Item));

    private readonly TextBlock label = new()
    {
        FontFamily = Hikari.Theme.MonoFont, FontSize = Hikari.Theme.FontSize, TextTrimming = Hikari.Theme.NameTrimming,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private readonly FileGlyph glyph = new() { Width = 15, Height = 15, VerticalAlignment = VerticalAlignment.Center };

    public FolderFileRow()
    {
        Height = Hikari.Theme.RowHeight;
        CornerRadius = Hikari.Theme.ItemCorner;
        BorderThickness = new Thickness(1);
        Padding = new Thickness(8, 0);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8 };
        row.Children.Add(glyph);
        Grid.SetColumn(label, 1);
        row.Children.Add(label);
        Child = row;
        PointerClick.Attach(this, _ => Clicked());
        Refresh();
    }

    public EntryItem? Item
    {
        get => GetValue(ItemProperty);
        set => SetValue(ItemProperty, value);
    }

    /// <summary>Whether it is the file the tab shows.</summary>
    public bool IsCurrent { get; private set; }

    private FolderFileList? List => this.FindAncestorOfType<FolderFileList>();

    // One for every row: the first click may bring another tab's list under the pointer, whose row takes the second.
    private static (string Name, long At) lastClick;

    private void Clicked()
    {
        if (Item is not { } item || List is not { } list)
            return;
        long now = Environment.TickCount64;
        bool twice = lastClick.Name == item.Name && now - lastClick.At < 500;
        lastClick = twice ? default : (item.Name, now);
        list.Open(item.Name, twice);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ItemProperty || change.Property == IsPointerOverProperty)
            Refresh();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Refresh();
    }

    internal void Refresh()
    {
        string name = Item?.Name ?? "";
        IsCurrent = name.Length > 0 && string.Equals(name, List?.Current, StringComparison.OrdinalIgnoreCase);
        glyph.FileKind = Core.RpfProvider.FileKind(name);
        // Its mark says its kind: the name alone, whole when pointed at.
        label.Text = List?.LabelOf(name) ?? Path.GetFileNameWithoutExtension(name);
        label.Foreground = IsCurrent ? Hikari.Theme.Text : Hikari.Theme.TextRow;
        if (name.Length > 0)
            ThemedToolTip.Set(this, name);
        Background = IsCurrent ? Hikari.Theme.SelectionWash : IsPointerOver ? Hikari.Theme.HoverChrome : Brushes.Transparent;
        BorderBrush = IsCurrent ? Hikari.Theme.SelectionRing : Brushes.Transparent;
    }
}
