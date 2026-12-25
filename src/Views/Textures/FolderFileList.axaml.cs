using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using HikariHopper.ViewModels;
using HikariHopper.Views.Controls;
using PathSegment = HikariHopper.ViewModels.PathSegment;

namespace HikariHopper.Views;

/// <summary>
/// The texture dictionaries of an open one's folder, that one marked. A click shows another in the temporary tab, a
/// double-click keeps it. Its DataContext is the tab.
/// </summary>
public partial class FolderFileList : UserControl
{
    private readonly SmoothScrolling wheel;
    private ExplorerViewModel? tab;

    public FolderFileList()
    {
        InitializeComponent();
        wheel = SmoothScrolling.Attach(Scroller);
        HideButton.Click += (_, _) => tab?.SetFoldersVisible(false);
        ThemedToolTip.Set(HideButton, "Hide the folder’s files");
    }

    internal string Current => tab?.TextureViewer.SourceName ?? "";

    /// <summary>The rows drawn, for tests.</summary>
    internal IReadOnlyList<FolderFileRow> Rows =>
        [.. Files.GetRealizedContainers().OfType<ContentPresenter>().Select(row => row.Child).OfType<FolderFileRow>()];

    internal void Open(string name, bool keep) => tab?.OpenFolderDictionary(name, keep);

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
        if (e.PropertyName is nameof(ExplorerViewModel.TabTitle) or nameof(ExplorerViewModel.FilePath))
            Refresh();
    }

    private void Refresh()
    {
        if (tab is null)
            return;
        PathSegment? folder = tab.NavigationPathSegments.LastOrDefault();
        FolderName.Text = folder?.Label ?? tab.RootTitle;
        FolderGlyph.Kind = folder?.Archive == true || folder is null && tab.ArchiveIsRoot ? "archive" : "folder";
        foreach (FolderFileRow row in Rows)
            row.Refresh();
        Dispatcher.UIThread.Post(ShowCurrent, DispatcherPriority.Loaded);
    }

    private void ShowCurrent()
    {
        int index = tab?.FolderDictionaries.ToList().FindIndex(item => string.Equals(item.Name, Current, StringComparison.OrdinalIgnoreCase)) ?? -1;
        if (index >= 0)
            wheel.EnsureVisible(index * Ui.Theme.RowHeight, (index + 1) * Ui.Theme.RowHeight);
    }
}

/// <summary>One dictionary of the folder: its mark and its name, washed as the folder tree's current row when it is the one open.</summary>
public sealed class FolderFileRow : Border
{
    public static readonly StyledProperty<EntryItem?> ItemProperty = AvaloniaProperty.Register<FolderFileRow, EntryItem?>(nameof(Item));

    private readonly TextBlock label = new()
    {
        FontFamily = Ui.Theme.MonoFont, FontSize = Ui.Theme.FontSize, TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center,
    };

    public FolderFileRow()
    {
        Height = Ui.Theme.RowHeight;
        CornerRadius = Ui.Theme.ItemCorner;
        BorderThickness = new Thickness(1);
        Padding = new Thickness(8, 0);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8 };
        row.Children.Add(new FileGlyph { FileKind = "Texture Dictionary", Width = 15, Height = 15, VerticalAlignment = VerticalAlignment.Center });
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

    /// <summary>Whether it is the dictionary the tab shows.</summary>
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
        // Every one is a dictionary: the name alone, whole when pointed at.
        label.Text = Path.GetFileNameWithoutExtension(name);
        label.Foreground = IsCurrent ? Ui.Theme.Text : Ui.Theme.TextRow;
        if (name.Length > 0)
            ThemedToolTip.Set(this, name);
        Background = IsCurrent ? Ui.Theme.SelectionWash : IsPointerOver ? Ui.Theme.HoverChrome : Brushes.Transparent;
        BorderBrush = IsCurrent ? Ui.Theme.SelectionRing : Brushes.Transparent;
    }
}
