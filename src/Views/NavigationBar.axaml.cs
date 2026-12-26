using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using HikariHopper.ViewModels;
using HikariHopper.Views.Controls;
using PathSegment = HikariHopper.ViewModels.PathSegment;

namespace HikariHopper.Views;

/// <summary>
/// Back/forward/up, the clickable address bar, the search field and the list/grid switch
/// (port of <c>NavigationBar.qml</c>). Its DataContext is the active tab's view model.
/// </summary>
public partial class NavigationBar : UserControl
{
    private ExplorerViewModel? bridge;

    public NavigationBar()
    {
        InitializeComponent();
        BookmarkButton.Click += (_, _) => ToggleBookmark();
        SaveMapsButton.Click += (_, _) => _ = SaveMapsDialog.Save(this, Bridge?.Maps, direct: false);
        ThemedToolTip.Set(BackButton, "Back  Alt+Left");
        ThemedToolTip.Set(ForwardButton, "Forward  Alt+Right");
        ThemedToolTip.Set(UpButton, "Up one level  Backspace");
        ThemedToolTip.Set(SaveMapsButton, "Save maps  Ctrl+S");
        PointerClick.Attach(RootSegment, _ => OnRootClicked(), () => Bridge?.HasWorkspace == true);
        ViewModeSwitch.SideRequested += (_, side) => Bridge?.SetViewMode(side == 1 ? "grid" : "list");
        // Its room set before it is shown, so the first width isn't animated to.
        ViewModeSlot.Width = ViewModeSwitchRoom;
        // The folder's box is the way into the search: as it takes the keyboard, the search row has it, Folder chosen.
        SearchField.GotFocus += (_, _) =>
        {
            if (Bridge is { HasWorkspace: true, IsSearching: false })
                Avalonia.Threading.Dispatcher.UIThread.Post(() => BeginSearch(ViewModels.SearchScope.Folder));
        };
        SearchField.KeyDown += OnSearchKeyDown;

        // Search mode: the query, where to look, and how the text is read.
        QueryField.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty && Bridge is { IsSearching: true } model)
                model.SetSearchText(QueryField.Text ?? "");
        };
        QueryField.KeyDown += OnQueryKeyDown;
        // The toggles read as the text they change: the query's mono face, larger and bold.
        foreach (ChromeToolButton toggle in new[] { CaseToggle, WildcardToggle, RegexToggle })
            toggle.TemplateApplied += (_, e) =>
            {
                if (e.NameScope.Find<TextBlock>("PART_Text") is { } text)
                {
                    text.FontFamily = Ui.Theme.MonoFont;
                    text.FontSize = 13;
                    text.FontWeight = FontWeight.Bold;
                }
            };
        ThemedToolTip.Set(CaseToggle, "Match case");
        ThemedToolTip.Set(WildcardToggle, "Wildcards: * for any run of characters, ? for one; on by itself with either");
        ThemedToolTip.Set(RegexToggle, "Regular expression");
        ThemedToolTip.Set(SubfoldersToggle, "Include subfolders: everything under this folder, inside RPFs too");
        ThemedToolTip.Set(EndSearchButton, "Leave search · Esc");
        ThemedToolTip.Set(SearchFiltersButton, "Filter search results by file type and size");
        // The query and the folder's box keep clear of what sits at their ends, however wide the scope's name.
        SearchTools.SizeChanged += (_, _) => FitTrailingSpace();
        ScopeWell.SizeChanged += (_, _) => FitTrailingSpace();

        // The address as text: a click on the bar's empty part edits it, a right-click offers copying and pasting.
        AddressBar.AddHandler(PointerPressedEvent, OnAddressBarPressed, RoutingStrategies.Bubble, handledEventsToo: true);
        AddressField.KeyDown += OnAddressKeyDown;
        AddressField.LostFocus += (_, _) => EndAddressEdit();

        WindowShortcuts.Register(this,
            new WindowShortcut("Ctrl+F", () => FilesShown, FocusSearch),
            new WindowShortcut("F3", () => FilesShown, FocusSearch),
            new WindowShortcut("Ctrl+Shift+F", () => FilesShown, () => BeginSearch(ViewModels.SearchScope.Everywhere)),
            new WindowShortcut("Ctrl+L", () => FilesShown, BeginAddressEdit),
            new WindowShortcut("Ctrl+D", () => !EditingAddress && Bridge?.CanBookmark == true, ToggleBookmark),
            new WindowShortcut("Alt+D", () => FilesShown, BeginAddressEdit),
            new WindowShortcut("Ctrl+S", () => Bridge is { InWorld: true, MapsUnsaved: > 0 }, () => _ = SaveMapsDialog.Save(this, Bridge!.Maps, direct: true)),
            new WindowShortcut("Alt+Left", () => Bridge?.GoBack()),
            new WindowShortcut("Alt+Right", () => Bridge?.GoForward()),
            new WindowShortcut("Back", () => Bridge?.InWorld != true, () => Bridge?.GoUp()));


        // Esc ends a search wherever the focus is, once nothing on the way (a menu, a field being edited) took it.
        TopLevel? host = null;
        AttachedToVisualTree += (_, _) =>
        {
            host = TopLevel.GetTopLevel(this);
            host?.AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
            host?.AddHandler(KeyDownEvent, OnWindowEscape, RoutingStrategies.Bubble);
        };
        DetachedFromVisualTree += (_, _) =>
        {
            host?.RemoveHandler(KeyDownEvent, OnWindowKeyDown);
            host?.RemoveHandler(KeyDownEvent, OnWindowEscape);
            host = null;
        };
    }

    // Esc with a menu open closes the menu, and only that.
    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (!e.Handled && e.Key == Key.Escape && sender is TopLevel window && Controls.RetroMenu.CloseLastOpen(window))
            e.Handled = true;
    }

    private void OnWindowEscape(object? sender, KeyEventArgs e)
    {
        if (e.Handled || !IsEffectivelyVisible || e.Key != Key.Escape || e.KeyModifiers != KeyModifiers.None || Bridge is not { IsSearching: true } model
            || sender is TopLevel top && ModalOverlay.IsOpen(top))
            return;
        model.EndSearch();
        e.Handled = true;
    }

    private ExplorerViewModel? Bridge => DataContext as ExplorerViewModel;

    // A workspace on its Files side: what the files' shortcuts need.
    private bool FilesShown => Bridge is { HasWorkspace: true, InWorld: false };

    /// <summary>
    /// On the World side, the world's address: Back and Forward (nothing is above a place in the world), and where the
    /// camera is, in the path's and the search's places; on the Files side, those.
    /// </summary>
    private void RefreshFace()
    {
        bool world = Bridge?.InWorld == true;
        UpButton.IsVisible = !world;
        RefreshMaps();
        CoordinatesBar.IsVisible = world;
        ViewModeSlot.IsVisible = !world;
        if (world)
        {
            EndAddressEdit();
            AddressBar.IsVisible = AddressField.IsVisible = SearchRow.IsVisible = SearchBox.IsVisible = false;
        }
        else
        {
            RefreshSearchRow();
        }
    }

    private void RefreshMaps()
    {
        int unsaved = Bridge?.MapsUnsaved ?? 0;
        string note = Bridge?.MapsNote ?? "";
        MapsBox.IsVisible = Bridge?.InWorld == true && (unsaved > 0 || note.Length > 0);
        SaveMapsButton.IsVisible = unsaved > 0;
        MapsText.Text = note.Length > 0 ? note : unsaved == 1 ? "1 map changed" : $"{unsaved} maps changed";
        MapsText.Foreground = Bridge?.MapsFailed == true ? Ui.Theme.Error : Ui.Theme.TextDim;
        ThemedToolTip.Set(MapsText, Bridge?.MapsFailed == true ? note : "");
    }

    /// <summary>The "…" mark the leading segments fold into when the path doesn't fit.</summary>
    internal NavigationSegment? OverflowSegment { get; private set; }

    /// <summary>The menu of folded segments, while it is open.</summary>
    internal RetroMenu? OverflowMenu { get; private set; }

    /// <summary>QML <c>focusSearch()</c>: focus the search field and select its text.</summary>
    public void FocusSearch() => BeginSearch(ViewModels.SearchScope.Folder);

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (bridge is not null)
        {
            bridge.PropertyChanged -= OnBridgePropertyChanged;
            bridge.SearchFocusRequested -= OnSearchFocusRequested;
        }
        bridge = Bridge;
        if (bridge is not null)
        {
            bridge.PropertyChanged += OnBridgePropertyChanged;
            bridge.SearchFocusRequested += OnSearchFocusRequested;
        }
        RefreshSegments();
        RefreshViewMode();
        RefreshSearchRow();
        RefreshFace();
    }

    private void OnSearchFocusRequested(object? sender, EventArgs e) => FocusSearch();

    private void OnBridgePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ExplorerViewModel.Bookmarks):
            case nameof(ExplorerViewModel.EntryOperationBusy):
                RefreshBookmark();
                break;
            case nameof(ExplorerViewModel.NavigationPathSegments):
            case nameof(ExplorerViewModel.HasWorkspace):
            case nameof(ExplorerViewModel.HasGame):
            case nameof(ExplorerViewModel.InArchive):
            case nameof(ExplorerViewModel.GameName):
            case nameof(ExplorerViewModel.ArchiveRootName):
            case nameof(ExplorerViewModel.RootTitle):
                RefreshSegments();
                RefreshSearchRow();
                break;
            case nameof(ExplorerViewModel.ShownViewMode):
            case nameof(ExplorerViewModel.CanChooseViewMode):
                RefreshViewMode();
                break;
            case nameof(ExplorerViewModel.MapsUnsaved):
            case nameof(ExplorerViewModel.MapsNote):
                RefreshMaps();
                break;
            case nameof(ExplorerViewModel.InWorld):
                RefreshBookmark();
                RefreshFace();
                break;
            case nameof(ExplorerViewModel.IsSearching):
                RefreshBookmark();
                RefreshSearchRow();
                break;
            case nameof(ExplorerViewModel.SearchScopeValue):
            case nameof(ExplorerViewModel.SearchText):
            case nameof(ExplorerViewModel.SearchError):
            case nameof(ExplorerViewModel.SearchMatchCase):
            case nameof(ExplorerViewModel.SearchWildcards):
            case nameof(ExplorerViewModel.SearchRegex):
            case nameof(ExplorerViewModel.SearchSubfolders):
                RefreshSearchRow();
                break;
        }
    }

    private void ToggleBookmark()
    {
        if (Bridge is { CanBookmark: true } model)
            model.ToggleBookmark(model.AddressText);
    }

    private void RefreshBookmark()
    {
        bool saved = Bridge is { } model && model.IsBookmarked(model.AddressText);
        BookmarkButton.IsEnabled = Bridge?.CanBookmark == true;
        string icon = saved ? "bookmark-filled" : "bookmark";
        if (BookmarkButton.IconKind == icon && ToolTip.GetTip(BookmarkButton) is not null)
            return;
        BookmarkButton.IconKind = icon;
        BookmarkButton.Foreground = saved ? Ui.Theme.Brass : Ui.Theme.TextDim;
        string action = saved ? "Remove bookmark" : "Bookmark this location";
        AutomationProperties.SetName(BookmarkButton, action);
        ThemedToolTip.Set(BookmarkButton, action + "  (Ctrl+D)");
    }

    private void RefreshSegments()
    {
        RefreshBookmark();
        ExplorerViewModel? model = Bridge;
        bool hasWorkspace = model?.HasWorkspace == true;
        IReadOnlyList<PathSegment> parts = model?.NavigationPathSegments ?? [];
        // At the root the bar names it beside the home mark, as the tab does. Below it, the path starts with the
        // home mark alone, which goes back to the root, and the location you are in reads brightest.
        RootSegment.IsVisible = true;
        if (hasWorkspace)
            RootSegment.SetHome(parts.Count == 0 ? Ui.Theme.Text : Ui.Theme.TextDim,
                model!.RootTitle, named: parts.Count == 0);
        else
            RootSegment.Set("Select a game folder", false, Ui.Theme.TextDim);

        Segments.Children.Clear();
        // The overflow mark: the leading segments that don't fit, as a menu.
        var overflow = OverflowSegment = new NavigationSegment();
        overflow.Set("…", false, Ui.Theme.TextDim);
        AutomationProperties.SetName(overflow, "Earlier folders");
        PointerClick.Attach(overflow, _ => OpenOverflow(overflow));
        Segments.Children.Add(Row(overflow));
        for (int index = 0; index < parts.Count; index++)
        {
            PathSegment part = parts[index];
            bool last = index == parts.Count - 1;
            var segment = new NavigationSegment();
            segment.Set(part.Label, part.Archive,
                part.Archive ? Ui.Theme.Accent : last ? Ui.Theme.Text : Ui.Theme.TextDim);
            PointerClick.Attach(segment, _ => Bridge?.NavigateTree(part.Target));
            // The current folder is the one segment that can be cut short: its whole name is a hover away.
            if (last)
                ThemedToolTip.Set(segment, part.Label);
            Segments.Children.Add(Row(segment));
        }
    }

    /// <summary>A segment after its chevron. The row clips, so a segment folded away shows nothing.</summary>
    internal static DockPanel Row(NavigationSegment segment)
    {
        var row = new DockPanel { ClipToBounds = true };
        row.Children.Add(new ChromeIcon
        {
            Kind = "chevron",
            Stroke = Ui.Theme.TextFaint,
            Thickness = 2,
            Width = 12,
            Height = 12,
            Margin = new Thickness(0, 0, 2, 0),
            VerticalAlignment = VerticalAlignment.Center,
            [DockPanel.DockProperty] = Dock.Left,
        });
        row.Children.Add(segment);
        return row;
    }

    /// <summary>The folded segments, outermost first, to go to one of them.</summary>
    private void OpenOverflow(Control anchor)
    {
        if (Bridge is not { } model || Segments.HiddenCount == 0)
            return;
        var menu = new RetroMenu();
        foreach (PathSegment part in model.NavigationPathSegments.Take(Segments.HiddenCount))
        {
            var item = new RetroMenuItem { Text = part.Label, IconName = part.Archive ? "package" : "folder" };
            item.Triggered += (_, _) => Bridge?.NavigateTree(part.Target);
            menu.Items.Add(item);
        }
        OverflowMenu = menu;
        menu.Closed += (_, _) => OverflowMenu = null;
        menu.OpenUnder(anchor, 4);
    }

    /// <summary>What the view switch takes in the bar: itself and the gap before it.</summary>
    private double ViewModeSwitchRoom
    {
        get
        {
            ViewModeSwitch.Measure(Size.Infinity);
            return ViewModeSwitch.DesiredSize.Width + ViewModeSwitch.Margin.Left;
        }
    }

    /// <summary>Whether the view switch is in the bar (not slid away for a search), for tests.</summary>
    internal bool ShowsViewModeSwitch => ViewModeSwitch.IsHitTestVisible;

    private void RefreshViewMode()
    {
        ViewModeSwitch.SelectedIndex = Bridge?.ShownViewMode == "grid" ? 1 : 0;
        // Results are a list only, so there is no switch while searching: it slides away and the search row's box
        // grows into its room. Gone for the whole search, not only once there are results, so the box doesn't grow
        // under the first letter typed.
        bool searching = Bridge?.IsSearching == true;
        ViewModeSlot.Width = searching ? 0 : ViewModeSwitchRoom;
        ViewModeSwitch.Opacity = searching ? 0 : 1;
        ViewModeSwitch.IsHitTestVisible = !searching;
        ViewModeSwitch.Focusable = !searching;
    }

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        // Keys.onEscapePressed: { clear(); focus = false }
        if (e.Key != Key.Escape)
            return;
        SearchField.Clear();
        TopLevel.GetTopLevel(this)?.FocusManager?.Focus(null);
        e.Handled = true;
    }

    private void OnRootClicked()
    {
        if (Bridge is not { } model)
            return;
        // Back to the tab's root: an RPF opened on its own, or else the game.
        if (model.ArchiveIsRoot)
            model.NavigateTree("archive://.");
        else if (model.HasGame && model.InArchive)
            model.ShowGame();
        else
            model.Navigate(".");
    }

    /// <summary>Whether the address is shown as text being edited.</summary>
    internal bool EditingAddress => AddressField.IsVisible;

    /// <summary>The address bar's menu, while it is open.</summary>
    internal RetroMenu? AddressMenu { get; private set; }

    /// <summary>Shows the address as text, all of it selected, to copy, or to type or paste another over.</summary>
    public void BeginAddressEdit()
    {
        if (Bridge is not { HasWorkspace: true } model)
            return;
        AddressField.Text = model.AddressText;
        AddressField.Invalid = false;
        AddressBar.IsVisible = false;
        AddressField.IsVisible = true;
        AddressField.Focus(NavigationMethod.Pointer);
        AddressField.SelectAll();
    }

    private void EndAddressEdit()
    {
        if (!AddressField.IsVisible)
            return;
        AddressField.IsVisible = false;
        AddressBar.IsVisible = true;
    }

    private void OnAddressKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            EndAddressEdit();
            e.Handled = true;
        }
        else if (e.Key is Key.Enter or Key.Return)
        {
            e.Handled = true;
            // A path that can't be gone to stays, marked, for fixing; the status bar says why.
            if (Bridge?.GoToAddress(AddressField.Text ?? "") == true)
                EndAddressEdit();
            else
                AddressField.Invalid = true;
        }
        else
        {
            AddressField.Invalid = false;
        }
    }

    private void OnAddressBarPressed(object? sender, PointerPressedEventArgs e)
    {
        // Segments and buttons keep their own clicks; the rest of the bar is for the address.
        if (e.Source is Visual source && source.GetSelfAndVisualAncestors()
                .Any(visual => visual is NavigationSegment or ChromeToolButton))
            return;
        PointerPointProperties point = e.GetCurrentPoint(AddressBar).Properties;
        if (point.IsLeftButtonPressed)
        {
            e.Handled = true;
            Avalonia.Threading.Dispatcher.UIThread.Post(BeginAddressEdit);
        }
        else if (point.IsRightButtonPressed)
        {
            e.Handled = true;
            OpenAddressMenu(e.GetPosition(AddressBar));
        }
    }

    /// <summary>Copy address, Edit address, and Paste and go.</summary>
    private void OpenAddressMenu(Point at)
    {
        if (Bridge is not { HasWorkspace: true })
            return;
        var menu = new RetroMenu();
        var copy = new RetroMenuItem { Text = "Copy address", IconName = "copy" };
        copy.Triggered += (_, _) => Bridge?.CopyAddress();
        var change = new RetroMenuItem { Text = "Edit address", IconName = "pencil", ShortcutText = "Ctrl+L" };
        change.Triggered += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(BeginAddressEdit);
        var paste = new RetroMenuItem { Text = "Paste and go", IconName = "clipboard" };
        paste.Triggered += async (_, _) =>
        {
            if (await Infrastructure.AppServices.Clipboard.GetTextAsync() is { } text && text.Trim().Length > 0)
                Bridge?.GoToAddress(text.Split('\n')[0]);
        };
        menu.Items.Add(copy);
        menu.Items.Add(change);
        menu.Items.Add(paste);
        AddressMenu = menu;
        menu.Closed += (_, _) => AddressMenu = null;
        menu.Open(AddressBar, at.X, at.Y);
    }

    /// <summary>Raised when Enter or Down in the query should move to the results.</summary>
    public event EventHandler? ResultsFocusRequested;

    /// <summary>Starts searching <paramref name="scope"/>, the query focused with its text selected.</summary>
    public void BeginSearch(ViewModels.SearchScope scope)
    {
        if (Bridge is not { HasWorkspace: true } model)
            return;
        EndAddressEdit();
        // Anything typed into the folder's box before the row took over comes along.
        if (!model.IsSearching && SearchField.Text is { Length: > 0 } typed)
        {
            model.SetSearch(typed);
            SearchField.Text = "";
        }
        model.BeginSearch(scope);
        RefreshSearchRow();
        QueryField.Focus(NavigationMethod.Pointer);
        QueryField.SelectAll();
    }

    /// <summary>Each scope's icon, one word, and what it covers, which its menu item says as a tooltip.</summary>
    private static readonly (ViewModels.SearchScope Scope, string Icon, string Name, string Covers)[] Scopes =
    [
        (ViewModels.SearchScope.Folder, "folder", "Folder", "This folder; its subfolders too with the toggle in the box · Ctrl+F"),
        (ViewModels.SearchScope.Archive, "package", "This RPF", "The RPF you're in, nested ones included"),
        (ViewModels.SearchScope.Everywhere, "house", "Whole game", "Everything in the game · Ctrl+Shift+F"),
    ];

    private ViewModels.SearchScope ShownScope => Bridge is { IsSearching: true } model ? model.SearchScopeValue : ViewModels.SearchScope.Folder;

    /// <summary>The search row in the address bar's place while searching, showing what the tab searches.</summary>
    private void RefreshSearchRow()
    {
        bool searching = Bridge?.IsSearching == true;
        RefreshViewMode();
        // However the search started (Ctrl+Shift+F, the Go menu), its query takes the keyboard.
        if (searching && !SearchRow.IsVisible)
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (Bridge?.IsSearching != true || QueryField.IsKeyboardFocusWithin)
                    return;
                QueryField.Focus(NavigationMethod.Pointer);
                QueryField.SelectAll();
            });
        SearchRow.IsVisible = searching;
        if (searching)
        {
            AddressField.IsVisible = false;
            AddressBar.IsVisible = false;
        }
        else if (!AddressField.IsVisible)
        {
            AddressBar.IsVisible = true;
        }
        SearchField.IsVisible = !searching;
        SearchBox.IsVisible = !searching;
        // On the World side the files' address and search stay hidden, whatever the files do meanwhile.
        if (Bridge?.InWorld == true)
            AddressBar.IsVisible = SearchRow.IsVisible = SearchBox.IsVisible = false;
        // The selector goes where the query is: before the folder's box, or at the start of the search row.
        Panel slot = searching ? SearchScopeSlot : ScopeSlot;
        if (ScopeWell.Parent != slot)
        {
            (ScopeWell.Parent as Panel)?.Children.Remove(ScopeWell);
            slot.Children.Add(ScopeWell);
        }
        var (_, icon, name, covers) = Scopes.Single(item => item.Scope == ShownScope);
        ScopeIcon.IconName = icon;
        ScopeButton.Text = name;
        // The button keeps a fixed size of its own (as the status bar's DLC level does): as wide as the name, between
        // the icon and the chevron.
        var label = new TextBlock { Text = name, FontFamily = Ui.Theme.UiFont, FontSize = Ui.Theme.FontSize };
        label.Measure(Size.Infinity);
        ScopeButton.Width = Math.Ceiling(label.DesiredSize.Width) + ScopeButton.Padding.Left + ScopeButton.Padding.Right;
        ThemedToolTip.Set(ScopeButton, $"{name}: {covers}");
        AutomationProperties.SetName(ScopeButton, $"Where to search: {name}");
        ScopeWell.IsVisible = Bridge?.HasWorkspace == true;
        if (Bridge is not { } model || !searching)
            return;
        if (QueryField.Text != model.SearchText)
            QueryField.Text = model.SearchText;
        QueryField.Invalid = model.SearchError.Length > 0;
        QueryError.Text = model.SearchError;
        CaseToggle.Raised = model.SearchMatchCase;
        WildcardToggle.Raised = model.SearchWildcards;
        RegexToggle.Raised = model.SearchRegex;
        // Subfolders only widen a search of the folder: an RPF or the game have everything inside already, so the
        // toggle shows only with Folder, and the query keeps the room it would take.
        bool folder = model.SearchScopeValue == ViewModels.SearchScope.Folder;
        SubfoldersToggle.IsVisible = folder;
        SubfoldersToggle.Raised = model.SearchSubfolders && folder;
        SearchFiltersButton.Raised = model.Filters.Active;
        SearchFiltersButton.Foreground = model.Filters.Active ? Ui.Theme.Brass : Ui.Theme.TextDim;
        FitTrailingSpace();
    }

    // The room the query leaves at its end for its toggles, the scope and the way out, and the folder's box for its
    // scope: what they take, and a gap.
    private void FitTrailingSpace()
    {
        double tools = SearchTools.Bounds.Width + 9;
        QueryField.TrailingSpace = tools;
        QueryError.Margin = new Thickness(0, 0, tools + 13, 0);
        if (ScopeWell.Parent == ScopeSlot)
            SearchField.TrailingSpace = ScopeWell.Bounds.Width + 9;
    }

    private void OnEndSearch(object? sender, RoutedEventArgs e) => Bridge?.EndSearch();

    private void OnQueryKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Bridge?.EndSearch();
            e.Handled = true;
        }
        else if (e.Key is Key.Enter or Key.Return or Key.Down && Bridge is { EntriesModel.Count: > 0 } model)
        {
            if (model.SelectedIndex < 0)
                model.SelectEntry(0);
            ResultsFocusRequested?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        }
    }

    private void OnScopeClick(object? sender, RoutedEventArgs e) => OpenScopeMenu();

    /// <summary>The scopes: the folder (its own search), the folder and below, the RPF shown, the whole game.</summary>
    private void OpenScopeMenu()
    {
        if (Bridge is not { HasWorkspace: true } model)
            return;
        // The names only; what each covers is its tooltip.
        var menu = new RetroMenu { Width = 150 + 2 * Ui.Theme.MenuPadding };
        ViewModels.SearchScope shown = ShownScope;
        foreach (var (scope, icon, name, covers) in Scopes)
        {
            var item = new RetroMenuItem
            {
                Text = name, IconName = icon, MinWidth = 0,
                IsEnabled = scope != ViewModels.SearchScope.Archive || model.CanSearchArchive,
            };
            _ = shown;
            ThemedToolTip.Set(item, covers);
            item.Triggered += (_, _) => BeginSearch(scope);
            menu.Items.Add(item);
        }
        ScopeMenu = menu;
        menu.Closed += (_, _) => ScopeMenu = null;
        menu.OpenUnder(ScopeButton, 4);
    }

    /// <summary>The scope menu, while it is open.</summary>
    internal RetroMenu? ScopeMenu { get; private set; }

    private void OnCaseToggle(object? sender, RoutedEventArgs e) => Bridge?.ToggleSearchMatchCase();

    private void OnWildcardToggle(object? sender, RoutedEventArgs e) => Bridge?.ToggleSearchWildcards();

    private void OnRegexToggle(object? sender, RoutedEventArgs e) => Bridge?.ToggleSearchRegex();

    private void OnSubfoldersToggle(object? sender, RoutedEventArgs e) => Bridge?.ToggleSearchSubfolders();

    private void OnSearchFilters(object? sender, RoutedEventArgs e)
    {
        if (Bridge is { IsSearching: true } model)
            new SearchFiltersDialog { DataContext = model }.Present(SearchFiltersButton);
    }

    private void OnBack(object? sender, RoutedEventArgs e) => Bridge?.GoBack();

    private void OnForward(object? sender, RoutedEventArgs e) => Bridge?.GoForward();

    private void OnUp(object? sender, RoutedEventArgs e) => Bridge?.GoUp();

    private void OnRefresh(object? sender, RoutedEventArgs e) => Bridge?.Refresh();


}

/// <summary>
/// One address-bar segment: 24px tall, its content plus 7px each side, a rounded hoverChrome
/// highlight while hovered, an optional 13px blue package mark and the mono label, centred.
/// </summary>
public sealed class NavigationSegment : Border
{
    private readonly ChromeIcon package = new()
    {
        Kind = "package",
        Stroke = Ui.Theme.Accent,
        Width = 13,
        Height = 13,
        VerticalAlignment = VerticalAlignment.Center,
    };
    private readonly ChromeIcon home = new()
    {
        Kind = "home",
        Width = 14,
        Height = 14,
        Thickness = 1.6,
        IsVisible = false,
        VerticalAlignment = VerticalAlignment.Center,
    };
    private readonly TextBlock label = new()
    {
        FontFamily = Ui.Theme.MonoFont,
        FontSize = Ui.Theme.FontSize,
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    public NavigationSegment()
    {
        Height = 24;
        CornerRadius = Ui.Theme.InnerCorner;
        VerticalAlignment = VerticalAlignment.Center;
        Background = Brushes.Transparent;
        Padding = new Thickness(7, 0);
        // A dock, not a stack, so a narrower width reaches the label and trims it.
        var row = new DockPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(home, Dock.Left);
        DockPanel.SetDock(package, Dock.Left);
        package.Margin = new Thickness(0, 0, 6, 0);
        row.Children.Add(home);
        row.Children.Add(package);
        row.Children.Add(label);
        Child = row;
    }

    public string Label => label.Text ?? "";

    public void Set(string text, bool archive, IBrush ink)
    {
        label.Text = text;
        label.Foreground = ink;
        label.IsVisible = true;
        package.IsVisible = archive;
        home.IsVisible = false;
        Padding = new Thickness(7, 0);
        AutomationProperties.SetName(this, text);
    }

    /// <summary>
    /// Shows the home mark, which goes back to the root called <paramref name="root"/>: alone in a path, or
    /// <paramref name="named"/> when the root is the folder shown.
    /// </summary>
    public void SetHome(IBrush ink, string root, bool named = false)
    {
        label.Text = named ? root : "";
        label.Foreground = ink;
        label.IsVisible = named;
        package.IsVisible = false;
        home.IsVisible = true;
        home.Stroke = ink;
        home.Margin = new Thickness(0, 0, named ? 6 : 0, 0);
        Padding = new Thickness(named ? 7 : 6, 0);
        AutomationProperties.SetName(this, root);
        // Its name is a hover away when the mark is alone.
        if (named)
            ToolTip.SetTip(this, null);
        else
            ThemedToolTip.Set(this, root);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsPointerOverProperty)
            Background = IsPointerOver ? Ui.Theme.HoverChrome : Brushes.Transparent;
    }
}
