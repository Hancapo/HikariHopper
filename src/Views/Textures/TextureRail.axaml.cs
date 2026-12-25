using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using HikariHopper.ViewModels;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

/// <summary>
/// The texture list on the left of the texture window (port of <c>TextureRail.qml</c>).
/// </summary>
/// <remarks>
/// A left click selects (Ctrl toggles, Shift extends) and focuses the list; a right press makes the
/// row current without dropping a selection that contains it, and the click opens
/// <see cref="TextureContextMenu"/> at the pointer, as does a right click on empty space. Up/Down
/// (with modifiers), Home/End, Ctrl+A, the Menu key and Shift+F10 work while the list has focus.
/// The current row is scrolled into view whenever it changes. Commands that need a dialog are
/// raised as events for <see cref="TextureEditor"/>.
/// </remarks>
public partial class TextureRail : UserControl
{
    private readonly TextureContextMenu contextMenu = new();
    private TextureViewerViewModel? viewModel;
    private int currentIndex = -1;

    public TextureRail()
    {
        InitializeComponent();
        FlickScrolling.Attach(Scroller);
        SmoothScrolling.Attach(Scroller);
        Scroller.TemplateApplied += (_, e) =>
        {
            if (e.NameScope.Find<QuietScrollBar>("PART_VerticalScrollBar") is { } bar)
                bar.AccessibleName = "Texture list scroll bar";
        };
        Scroller.PropertyChanged += (_, e) =>
        {
            if (e.Property == ScrollViewer.ExtentProperty || e.Property == ScrollViewer.ViewportProperty)
                UpdateScrollable();
        };
        List.AddHandler(PointerPressedEvent, RowPressed);
        List.AddHandler(PointerReleasedEvent, RowReleased);
        List.KeyDown += ListKeyDown;
        Scroller.AddHandler(PointerReleasedEvent, EmptyReleased);
        ClearButton.Click += (_, _) => ClearSearch();
        ClearEmptySearch.Click += (_, _) => ClearSearch();
        FiltersButton.Click += (_, _) => FiltersRequested?.Invoke(this, EventArgs.Empty);
        ThemedToolTip.Set(FiltersButton, "Filter by format, resolution, alpha, mipmaps or changes");
        SortButton.Click += (_, _) => OpenSortMenu();
        FolderButton.Click += (_, _) => ShowFolderRequested?.Invoke(this, EventArgs.Empty);
        ThemedToolTip.Set(FolderButton, "Show the folder’s files");
        ThemedToolTip.Set(ClearButton, "Clear search (Esc)");
        ThemedToolTip.Set(SortButton, "Sort textures");
        contextMenu.ResizeRequested += (_, _) => ResizeRequested?.Invoke(this, EventArgs.Empty);
        contextMenu.PowerOfTwoRequested += (_, _) => PowerOfTwoRequested?.Invoke(this, EventArgs.Empty);
        contextMenu.MipmapsRequested += (_, _) => MipmapsRequested?.Invoke(this, EventArgs.Empty);
        contextMenu.FormatRequested += (_, _) => FormatRequested?.Invoke(this, EventArgs.Empty);
        contextMenu.RenameRequested += (_, _) => RenameRequested?.Invoke(this, EventArgs.Empty);
        contextMenu.RemoveRequested += (_, _) => RemoveRequested?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? ResizeRequested;

    public event EventHandler? PowerOfTwoRequested;

    public event EventHandler? MipmapsRequested;

    public event EventHandler? FormatRequested;

    public event EventHandler? RenameRequested;

    public event EventHandler? RemoveRequested;

    internal event EventHandler? FiltersRequested;

    /// <summary>The folder's other dictionaries, hidden, should be shown again.</summary>
    internal event EventHandler? ShowFolderRequested;

    /// <summary>How far out the button that brings those back is, from 0, gone, to 1.</summary>
    internal void ShowFolderButton(double shown)
    {
        FolderSlot.IsVisible = shown > 0;
        FolderSlot.Width = (FolderButton.Margin.Left + FolderButton.Width) * shown;
        FolderSlot.Opacity = shown;
    }

    /// <summary>The rail's context menu (QML <c>textureContextMenu</c>).</summary>
    public TextureContextMenu ContextMenuPopup => contextMenu;

    internal RetroMenu? SortMenu { get; private set; }

    private void OpenSortMenu()
    {
        if (viewModel is not { } model || SortMenu is not null)
            return;
        var menu = new RetroMenu();
        void Option(string label, bool active, Action select)
        {
            var item = new RetroMenuItem { Text = label, Checkable = true, IsChecked = active };
            item.Triggered += (_, _) => select();
            menu.Items.Add(item);
        }

        void Column(string label, TextureSort sort) =>
            Option(label, model.SortBy == sort, () => model.SortTextures(sort, model.SortBy == sort ? !model.SortDescending : null));

        Column("Dictionary order", TextureSort.Dictionary);
        menu.Items.Add(new RetroMenuSeparator());
        Column("Name", TextureSort.Name);
        Column("Resolution", TextureSort.Resolution);
        Column("Format", TextureSort.Format);
        Column("File size", TextureSort.FileSize);
        if (model.SortBy != TextureSort.Dictionary)
        {
            menu.Items.Add(new RetroMenuSeparator());
            Option("Ascending", !model.SortDescending, () => model.SortTextures(model.SortBy, false));
            Option("Descending", model.SortDescending, () => model.SortTextures(model.SortBy, true));
        }
        SortMenu = menu;
        SortButton.Sunken = true;
        menu.Closed += (_, _) =>
        {
            SortButton.Sunken = model.SortBy != TextureSort.Dictionary;
            SortMenu = null;
        };
        menu.OpenUnder(SortButton, 4);
    }

    /// <summary>The focusable texture list (QML <c>textureSelectionList</c>).</summary>
    public ItemsControl SelectionList => List;

    /// <summary>Whether the rows give up the scrollbar's gutter (QML <c>textureScrollBar.enabled</c>).</summary>
    public bool Scrollable { get; private set; }

    /// <summary>Opens the context menu with its top-left corner at (<paramref name="x"/>, <paramref name="y"/>) in
    /// <paramref name="relativeTo"/>'s coordinates.</summary>
    public void OpenContextMenu(Visual relativeTo, double x, double y)
    {
        Point point = relativeTo.TranslatePoint(new Point(x, y), this) ?? new Point(x, y);
        RetroMenuPlacement.Open(contextMenu, this, point);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (viewModel is not null)
            viewModel.PropertyChanged -= ViewModelChanged;
        viewModel = DataContext as TextureViewerViewModel;
        contextMenu.DataContext = viewModel;
        if (viewModel is not null)
            viewModel.PropertyChanged += ViewModelChanged;
        currentIndex = viewModel?.SelectedIndex ?? -1;
        ShowResults();
    }

    private void ViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TextureViewerViewModel.VisibleTextures))
            ShowResults();
        if (e.PropertyName == nameof(TextureViewerViewModel.SelectedIndex) && viewModel is not null && viewModel.SelectedIndex != currentIndex)
        {
            currentIndex = viewModel.SelectedIndex;
            if (viewModel.CurrentResult is >= 0 and var result)
                List.ScrollIntoView(result);
        }
    }

    private void ShowResults()
    {
        if (viewModel is null)
            return;
        bool searching = viewModel.TextureSearch.Length > 0;
        SortButton.Sunken = SortMenu is not null || viewModel.SortBy != TextureSort.Dictionary;
        ClearButton.IsVisible = searching;
        SearchField.LeadingColor = searching ? Ui.Theme.Brass : Ui.Theme.TextFaint;
        SearchField.TrailingSpace = searching ? ClearButton.Width : 0;
        bool filtered = viewModel.Filters != default;
        FiltersButton.Sunken = filtered;
        FiltersButton.Foreground = filtered ? Ui.Theme.Brass : Ui.Theme.TextDim;
        NoResults.IsVisible = viewModel.Filtering && viewModel.VisibleTextures.Count == 0 && !viewModel.ReadingAlpha;
        if (NoResults.IsVisible)
        {
            bool noChanges = viewModel.Filters.ModifiedOnly && !viewModel.TexturesModel.Any(item => item.Modified);
            NoResultsTitle.Text = noChanges ? "No modified textures" : "No matching textures";
            NoResultsHint.Text = noChanges ? "Turn off Modified only to see saved textures."
                : !filtered ? "Try a different name." : searching ? "Try a different name or fewer filters." : "Try fewer filters.";
            ClearEmptySearch.IsVisible = searching && !noChanges;
        }
        Scroller.ScrollToHome();
        if (!searching && viewModel.CurrentResult is >= 0 and var result)
            List.ScrollIntoView(result);
    }

    internal void FocusSearch()
    {
        SearchField.Focus();
        SearchField.SelectAll();
    }

    internal bool ClearSearch()
    {
        if (string.IsNullOrEmpty(SearchField.Text) && !SearchField.IsKeyboardFocusWithin)
            return false;
        SearchField.Clear();
        List.Focus();
        return true;
    }

    internal bool SearchKey(Key key)
    {
        if (viewModel is null || key is not (Key.Up or Key.Down or Key.Enter))
            return false;
        int result = viewModel.CurrentResult;
        if (key == Key.Enter)
        {
            if (viewModel.VisibleTextures.Count > 0)
            {
                int target = Math.Max(0, result);
                viewModel.SelectResult(target);
                List.ScrollIntoView(target);
                List.Focus();
            }
        }
        else
            Move(key, result, KeyModifiers.None);
        return true;
    }

    private void Move(Key key, int result, KeyModifiers modifiers)
    {
        if (viewModel is null)
            return;
        int next = key == Key.Down ? result + 1 : result < 0 ? viewModel.VisibleTextures.Count - 1 : result - 1;
        viewModel.SelectResult(next, modifiers);
    }

    private void UpdateScrollable()
    {
        bool scrollable = Scroller.Extent.Height > Scroller.Viewport.Height;
        if (scrollable == Scrollable)
            return;
        Scrollable = scrollable;
        List.Margin = new Thickness(0, 0, scrollable ? Ui.Theme.ScrollbarWidth : 0, 0);
        List.Classes.Set("scrollable", scrollable);
    }

    private (Control Row, int Index)? RowAt(object? source)
    {
        if (viewModel is null || source is not Visual visual)
            return null;
        foreach (Visual ancestor in visual.GetSelfAndVisualAncestors())
        {
            if (ancestor == List)
                return null;
            if (ancestor is Control { DataContext: TextureItem item } control && control.Classes.Contains("row"))
            {
                int index = viewModel.TexturesModel.IndexOf(item);
                return index >= 0 ? (control, index) : null;
            }
        }
        return null;
    }

    private void RowPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(List).Properties.IsRightButtonPressed && RowAt(e.Source) is { } row)
            viewModel?.SelectContextTexture(row.Index);
    }

    private void RowReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (RowAt(e.Source) is not { } row || viewModel is null)
            return;
        // QML onClicked: released over the row that took the press.
        Point position = e.GetPosition(row.Row);
        if (!new Rect(row.Row.Bounds.Size).Contains(position))
            return;
        if (e.InitialPressMouseButton == MouseButton.Left)
        {
            viewModel.SelectTexture(row.Index, e.KeyModifiers);
            List.Focus(NavigationMethod.Pointer);
            e.Handled = true;
        }
        else if (e.InitialPressMouseButton == MouseButton.Right)
        {
            List.Focus(NavigationMethod.Pointer);
            OpenContextMenu(row.Row, position.X, position.Y);
            e.Handled = true;
        }
    }

    private void EmptyReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.Handled || e.InitialPressMouseButton != MouseButton.Right)
            return;
        Point position = e.GetPosition(this);
        if (!new Rect(Bounds.Size).Contains(position))
            return;
        OpenContextMenu(this, position.X, position.Y);
        e.Handled = true;
    }

    private void ListKeyDown(object? sender, KeyEventArgs e)
    {
        if (viewModel is null)
            return;
        int selected = viewModel.CurrentResult;
        int count = viewModel.VisibleTextures.Count;
        switch (e.Key)
        {
            case Key.Up:
            case Key.Down:
                Move(e.Key, selected, e.KeyModifiers);
                e.Handled = true;
                break;
            case Key.A when e.KeyModifiers.HasFlag(KeyModifiers.Control):
                viewModel.SelectAllTextures();
                e.Handled = true;
                break;
            case Key.Home when count > 0:
                viewModel.SelectResult(0, e.KeyModifiers);
                e.Handled = true;
                break;
            case Key.End when count > 0:
                viewModel.SelectResult(count - 1, e.KeyModifiers);
                e.Handled = true;
                break;
            case Key.Apps:
            case Key.F10 when e.KeyModifiers.HasFlag(KeyModifiers.Shift):
                if (selected >= 0 && List.ContainerFromIndex(selected) is Control container && container.IsVisible)
                {
                    OpenContextMenu(container, 76, container.Bounds.Height / 2);
                    e.Handled = true;
                }
                break;
        }
        // Qt's ListView has key navigation off and its Flickable ignores keys: nothing else scrolls the list.
        if (e.Key is Key.PageUp or Key.PageDown or Key.Home or Key.End)
            e.Handled = true;
    }
}

// Only realised rows need text runs. Refresh them when a recycled row changes its item or selection.
internal sealed class TextureName : TextBlock
{
    public static readonly StyledProperty<string?> QueryProperty = AvaloniaProperty.Register<TextureName, string?>(nameof(Query));

    public string? Query
    {
        get => GetValue(QueryProperty);
        set => SetValue(QueryProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(TextBlock);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if ((change.Property == DataContextProperty || change.Property == QueryProperty || change.Property == ForegroundProperty)
            && DataContext is TextureItem item)
            EntryText.MarkMatch(Inlines!, item.Name, Query?.Trim(), item.TextureSelected ? Ui.Theme.SelectionText : Ui.Theme.Brass);
    }
}
