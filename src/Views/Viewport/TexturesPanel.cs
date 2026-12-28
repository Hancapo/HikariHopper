using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using HikariHopper.ViewModels;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

/// <summary>
/// The textures a model carries, to look at and change beside it: a list of them with their pictures, and below it the
/// properties of the one picked, with what uses it on the model.
/// </summary>
internal sealed class TexturesPanel : UserControl
{
    internal const double RowHeight = 45;

    private static readonly PropertiesHeight Height = new(336);

    private readonly TextureViewerViewModel textures;
    private readonly TextureDialogs dialogs;
    private readonly TextureImageDropArea drop;
    private readonly PropertiesSplit split;
    private readonly ItemsControl list;
    private readonly TextBlock none = new()
    {
        Margin = new Thickness(12, 8), FontFamily = Ui.Theme.UiFont, FontSize = Ui.Theme.FontSize, Foreground = Ui.Theme.TextFaint, TextWrapping = TextWrapping.Wrap, IsVisible = false,
    };

    private DropdownWindow? menu;
    private string[] told = [];

    public TexturesPanel(TextureViewerViewModel textures)
    {
        this.textures = textures;
        dialogs = new TextureDialogs(textures, dialog => dialog.Open(this));
        Filter = new FlatTextField { Height = 26, LeadingIcon = "search", PlaceholderText = "Filter textures" };
        AutomationProperties.SetName(Filter, "Filter textures");
        AddButton = new ChromeToolButton
        {
            Width = 26, Height = 26, Bordered = false, InWell = true, CornerRadius = Ui.Theme.InnerCorner, IconKind = "plus", IconSize = 14,
            IconThickness = 1.5, Focusable = false, Margin = new Thickness(6, 0, 0, 0),
        };
        ThemedToolTip.Set(AddButton, "Add textures from images  (Ctrl+I)");
        AutomationProperties.SetName(AddButton, "Add textures");
        AddButton.Click += (_, _) => _ = textures.ImportImagesFromFiles();
        DockPanel.SetDock(AddButton, Dock.Right);
        var tools = new DockPanel { Margin = new Thickness(8, 6, 8, 6), Children = { AddButton, Filter } };
        list = new ItemsControl
        {
            Focusable = true,
            FocusAdorner = null,
            Background = Brushes.Transparent,
            Margin = new Thickness(4, 0),
            ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel()),
            ItemTemplate = new FuncDataTemplate<TextureItem>((_, _) => new TextureRow(), supportsRecycling: true),
        };
        AutomationProperties.SetName(list, "Textures");
        var scroller = TreePanel.Quiet(new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = list });
        SmoothScrolling.Attach(scroller);
        Properties = new TextureProperties(textures);
        split = new PropertiesSplit(tools, new Panel { Children = { scroller, none } }, Properties, Height);
        var work = new LoadingOverlay { IsVisible = false };
        _ = new TextureWork(work, textures);
        drop = new TextureImageDropArea { DataContext = textures, Body = split };
        Content = new Panel { Children = { drop, work } };

        Filter.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty)
                textures.TextureSearch = Filter.Text ?? "";
        };
        Filter.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && Filter.Text is { Length: > 0 })
                Filter.Text = "";
            else if (e.Key == Key.Down && textures.VisibleTextures.Count > 0)
            {
                list.Focus();
                textures.SelectResult(0);
            }
            else
                return;
            e.Handled = true;
        };
        scroller.AddHandler(PointerPressedEvent, (_, e) =>
        {
            // On the empty room under the rows: nothing picked.
            if (e.Handled || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;
            list.Focus();
            textures.SelectNothing();
        });
        Properties.CopyRequested += CopyName;
        Properties.LargeRequested += () => LargeRequested?.Invoke();
        Properties.ToolRequested += tool => dialogs.Open(tool);
        Properties.UseRequested += use => UseRequested?.Invoke(use);
        dialogs.Changed += ShowState;
        textures.PropertyChanged += OnTexturesChanged;
        ((INotifyCollectionChanged)textures.TexturesModel).CollectionChanged += (_, _) =>
        {
            ShowState();
            CountChanged?.Invoke();
        };
        ShowList();
        ShowState();
    }

    /// <summary>Others are picked, or none.</summary>
    public event Action? PickChanged;

    /// <summary>How many there are is another.</summary>
    public event Action? CountChanged;

    /// <summary>Asks for the one picked to be shown large, in place of the model.</summary>
    public event Action? LargeRequested;

    /// <summary>What uses the one picked was clicked: asks for it to be picked among the parts.</summary>
    public event Action<TextureUse>? UseRequested;

    internal FlatTextField Filter { get; }

    internal ChromeToolButton AddButton { get; }

    internal TextureProperties Properties { get; }

    internal TextureDialogs Dialogs => dialogs;

    /// <summary>The menu a right click opened, while it's open.</summary>
    internal DropdownWindow? Menu => menu;

    /// <summary>What it says in place of the list.</summary>
    internal string None => none.IsVisible ? none.Text ?? "" : "";

    /// <summary>The rows drawn; for tests.</summary>
    internal IEnumerable<TextureRow> Rows => list.GetRealizedContainers().OrderBy(list.IndexFromContainer).OfType<ContentPresenter>()
        .Select(place => place.Child).OfType<TextureRow>();

    /// <summary>Whether the model has textures here, or can be given some.</summary>
    public bool Available => textures.HasDocument && (textures.TextureCount > 0 || !textures.ReadOnly);

    public int Count => textures.TextureCount;

    /// <summary>The names of those picked.</summary>
    public IReadOnlyList<string> Picked => told;

    /// <summary>What on the model uses a texture, by its name.</summary>
    public Func<string, IReadOnlyList<TextureUse>>? UsesOf { get; set; }

    /// <summary>The one picked is shown large: its picture here gives its room to the list.</summary>
    public bool Large
    {
        get;
        set
        {
            field = value;
            Properties.PictureShown = !value;
            split.Less = value ? TextureProperties.PictureRoom : 0;
        }
    }

    /// <summary>What uses the one picked is said again: the model is drawn with others now.</summary>
    public void ShowUses() => Properties.ShowUses(told.Length == 1 && UsesOf is { } uses ? uses(told[0]) : []);

    private void OnTexturesChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(TextureViewerViewModel.VisibleTextures):
                ShowList();
                break;
            case nameof(TextureViewerViewModel.SelectedCount) or nameof(TextureViewerViewModel.SelectedIndex):
                ShowPicked();
                break;
            case nameof(TextureViewerViewModel.CanRemove) or nameof(TextureViewerViewModel.HasDocument):
                ShowState();
                break;
        }
    }

    private void ShowList()
    {
        if (!ReferenceEquals(list.ItemsSource, textures.VisibleTextures))
            list.ItemsSource = textures.VisibleTextures;
        ShowState();
    }

    private void ShowPicked()
    {
        string[] now = [.. textures.SelectedRows.Where(row => row < textures.TextureCount).Select(row => textures.TexturesModel[row].Name)];
        if (now.SequenceEqual(told))
            return;
        told = now;
        if (textures.CurrentResult is >= 0 and var at)
            list.ScrollIntoView(at);
        ShowUses();
        PickChanged?.Invoke();
    }

    private void ShowState()
    {
        AddButton.IsVisible = !textures.ReadOnly;
        AddButton.IsEnabled = textures.CanImportImages;
        drop.DropEnabled = textures.CanImportImages && !dialogs.Any;
        split.PropertiesShown = textures.TextureCount > 0;
        none.IsVisible = textures.VisibleTextures.Count == 0;
        none.Text = textures.TextureCount > 0 ? "No textures match"
            : "This model has no textures of its own. Drop images here, or press +, to add some.";
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != IsVisibleProperty)
            return;
        textures.ThumbnailsWanted = IsVisible;
        if (IsVisible)
            split.Fit();
    }

    /// <summary>A click on a row, its second, or with the other button.</summary>
    internal void Click(TextureItem item, KeyModifiers keys, bool twice)
    {
        list.Focus();
        if (!twice)
            textures.SelectTexture(textures.TexturesModel.IndexOf(item), keys);
        else if (textures.HasSelection)
            LargeRequested?.Invoke();
    }

    /// <summary>The menu of the picked ones: of a row's own, when it isn't one of them.</summary>
    internal void OpenMenu(TextureItem item, Point at)
    {
        list.Focus();
        textures.SelectContextTexture(textures.TexturesModel.IndexOf(item));
        // Once what the new pick sets off has run, so a window it shows can't take the keyboard from it.
        Dispatcher.UIThread.Post(() => OpenMenu(at), DispatcherPriority.Background);
    }

    internal void OpenMenu(Point at)
    {
        menu?.Close();
        var items = new StackPanel { Margin = Ui.Theme.MenuInset, MinWidth = 220 };
        void Item(string icon, string text, string shortcut, Action action, bool enabled)
        {
            var row = new PartsPanel.MenuRowItem(icon, text, shortcut) { IsEnabled = enabled };
            row.Triggered += () =>
            {
                menu?.Close();
                action();
            };
            items.Children.Add(row);
        }
        Item("maximize-2", "Open large", "Enter", () => LargeRequested?.Invoke(), textures.HasSelection);
        items.Children.Add(new RetroMenuSeparator());
        Item("copy", "Copy image", "Ctrl+C", () => textures.CopySelectedImage(), textures.CanCopyImage);
        if (!textures.ReadOnly)
        {
            Item("clipboard", "Paste…", "Ctrl+V", () => _ = textures.RequestPasteImage(), textures.CanPasteImage);
            Item("image-plus", "Replace from image…", "", () => _ = textures.ReplaceSelectedFromImage(), textures.CanEditSingle);
            items.Children.Add(new RetroMenuSeparator());
            Item("scaling", "Resize…", "", () => dialogs.Open(TextureTool.Resize), textures.CanEditSelection);
            Item("scaling", "Resize to power of 2…", "", () => dialogs.Open(TextureTool.PowerOfTwo), textures.CanResizeToPowerOfTwo);
            Item("layers", "Recalculate mipmaps…", "", () => dialogs.Open(TextureTool.Mipmaps), textures.CanEditSelection);
            Item("file-cog", "Change format…", "", () => dialogs.Open(TextureTool.Format), textures.CanEditSelection);
            Item("zap", "Optimize compression", "", () => textures.OptimizeSelectedCompression(), textures.CanOptimizeSelection);
            items.Children.Add(new RetroMenuSeparator());
        }
        Item("download", "Extract DDS…", "Ctrl+E", () => _ = textures.ExtractSelected(), textures.CanExtractSelection);
        if (!textures.ReadOnly)
        {
            Item("pencil", "Rename…", "F2", () => dialogs.Open(TextureTool.Rename), textures.CanEditSingle);
            Item("trash-2", "Remove", "Del", () => dialogs.Open(TextureTool.Remove), textures.CanRemove);
        }
        DropdownWindow? opened = menu = DropdownWindow.OpenAt(this, at, items);
        if (opened is not null)
            opened.Closed += (_, _) =>
            {
                if (menu == opened)
                    menu = null;
            };
    }

    private void CopyName()
    {
        if (told.Length > 0)
            _ = Infrastructure.AppServices.Clipboard.SetTextAsync(string.Join(Environment.NewLine, told));
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        // The filter's keys are its own.
        if (!e.Handled && e.Source is not TextBox)
            e.Handled = HandleKey(e.Key, e.KeyModifiers);
    }

    /// <summary>A key pressed in the panel, or over the texture shown large: true when it is the textures'.</summary>
    internal bool HandleKey(Key key, KeyModifiers keys)
    {
        const KeyModifiers none = KeyModifiers.None, ctrl = KeyModifiers.Control;
        int count = textures.VisibleTextures.Count, at = textures.CurrentResult;
        KeyModifiers extend = keys & KeyModifiers.Shift;
        switch (key, keys & ~KeyModifiers.Shift)
        {
            case (Key.Up, none) when count > 0:
                textures.SelectResult(Math.Max(0, at - 1), extend);
                return true;
            case (Key.Down, none) when count > 0:
                textures.SelectResult(Math.Min(count - 1, at + 1), extend);
                return true;
            case (Key.Home, none) when count > 0:
                textures.SelectResult(0, extend);
                return true;
            case (Key.End, none) when count > 0:
                textures.SelectResult(count - 1, extend);
                return true;
            case (Key.A, ctrl):
                textures.SelectAllTextures();
                return true;
            case (Key.Enter, none) when textures.HasSelection:
                LargeRequested?.Invoke();
                return true;
            case (Key.F, ctrl):
                Filter.Focus();
                Filter.SelectAll();
                return true;
            case (Key.I, ctrl) when textures.CanImportImages:
                _ = textures.ImportImagesFromFiles();
                return true;
            case (Key.C, ctrl) when textures.CanCopyImage:
                textures.CopySelectedImage();
                return true;
            case (Key.V, ctrl) when textures.CanPasteImage:
                _ = textures.RequestPasteImage();
                return true;
            case (Key.E, ctrl) when textures.CanExtractSelection:
                _ = textures.ExtractSelected();
                return true;
            case (Key.F2, none) when textures.CanEditSingle:
                dialogs.Open(TextureTool.Rename);
                return true;
            case (Key.Delete, none) when textures.CanRemove:
                dialogs.Open(TextureTool.Remove);
                return true;
        }
        return false;
    }
}

/// <summary>A row of a model's textures: its picture, its name, its size and format, and a mark while it isn't saved.</summary>
internal sealed class TextureRow : Border
{
    private readonly Image picture = new() { Stretch = Stretch.Uniform };
    private readonly LucideIcon waiting = new() { IconName = "image", Width = 14, Height = 14, Weight = 1.5, Stroke = Ui.Theme.InkAsset };
    private readonly TextBlock name = new() { FontFamily = Ui.Theme.UiFont, FontSize = Ui.Theme.FontSize, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock size = Small(Ui.Theme.TextDim), format = Small(Ui.Theme.TextFaint);
    private readonly Border modified = new() { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = Ui.Theme.Brass, Margin = new Thickness(6, 0, 1, 0), VerticalAlignment = VerticalAlignment.Center };
    private TextureItem? shown;

    public TextureRow()
    {
        Height = TexturesPanel.RowHeight;
        Padding = new Thickness(4, 0, 7, 0);
        BorderThickness = new Thickness(1);
        CornerRadius = Ui.Theme.ItemCorner;
        ThemedToolTip.Set(modified, "Unsaved changes");
        format.HorizontalAlignment = HorizontalAlignment.Right;
        var well = new Border
        {
            Width = 33, Height = 33, CornerRadius = Ui.Theme.InnerCorner, ClipToBounds = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
            Child = new Panel { Children = { new TextureCheckerboard { CellSize = 6 }, picture, waiting } },
        };
        DockPanel.SetDock(well, Dock.Left);
        DockPanel.SetDock(modified, Dock.Right);
        Child = new DockPanel
        {
            Children =
            {
                well,
                new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center, Spacing = 3,
                    Children = { new DockPanel { Children = { modified, name } }, new Panel { Children = { size, format } } },
                },
            },
        };
        PointerPressed += (_, e) =>
        {
            PointerPointProperties pressed = e.GetCurrentPoint(this).Properties;
            if (shown is not { } item || this.FindAncestorOfType<TexturesPanel>() is not { } panel || !pressed.IsLeftButtonPressed && !pressed.IsRightButtonPressed)
                return;
            if (pressed.IsLeftButtonPressed)
                panel.Click(item, e.KeyModifiers, e.ClickCount == 2);
            else
                panel.OpenMenu(item, e.GetPosition(panel));
            e.Handled = true;
        };
    }

    private static TextBlock Small(IBrush ink) => new() { FontFamily = Ui.Theme.MonoFont, FontSize = Ui.Theme.SmallFontSize, Foreground = ink };

    /// <summary>What it says; for tests.</summary>
    internal (string Name, string Size, string Format, bool Modified) Said => (name.Text ?? "", size.Text ?? "", format.Text ?? "", modified.IsVisible);

    /// <summary>Whether it's marked as picked.</summary>
    internal bool Marked => shown?.TextureSelected == true;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (shown is not null)
            shown.PropertyChanged -= OnItemChanged;
        shown = DataContext as TextureItem;
        if (shown is not null)
            shown.PropertyChanged += OnItemChanged;
        Refresh();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsPointerOverProperty)
            Refresh();
    }

    private void OnItemChanged(object? sender, PropertyChangedEventArgs e) => Refresh();

    private void Refresh()
    {
        if (shown is not { } item)
            return;
        (name.Text, size.Text, format.Text) = (item.Name, item.Dimensions, item.FormatName);
        picture.Source = item.Thumbnail;
        waiting.IsVisible = item.Thumbnail is null;
        modified.IsVisible = item.Modified;
        name.Foreground = Marked ? Ui.Theme.Text : Ui.Theme.TextRow;
        Background = Marked ? Ui.Theme.SelectionWash : IsPointerOver ? Ui.Theme.HoverBg : Brushes.Transparent;
        BorderBrush = Marked ? Ui.Theme.SelectionRing : Brushes.Transparent;
        AutomationProperties.SetName(this, item.Name);
    }
}
