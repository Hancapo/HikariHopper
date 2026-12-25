using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using HikariHopper.ViewModels;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

/// <summary>
/// The page of a model's own tab: the toolbar back to its folder, the folder's other files, the 3D view, the model's parts
/// and its footer. The view and the list are the tab's and stay as models go by; each model has a
/// <see cref="ModelViewer"/> of its own, which shows it in the view.
/// </summary>
public partial class ModelPage : UserControl
{
    private readonly ExplorerViewModel tab;
    private readonly FolderListSide folderSide;
    private readonly ViewportOverlay filesTab;
    private TopLevel? window;
    // Counts the view's hiding and showing: one covered again meanwhile isn't shown.
    private int shownRequest;

    /// <summary>For the XAML loader only.</summary>
    public ModelPage() : this(new ExplorerViewModel { IsFileTab = true })
    {
    }

    public ModelPage(ExplorerViewModel tab)
    {
        this.tab = tab;
        InitializeComponent();
        // Their tooltips are drawn over the view, which covers the app's in-window ones.
        WindowToolTip.SetIsEnabled(this, true);
        // Dialogs open over the view in a pane of their own, and it keeps drawing.
        ModalOverlay.SetKeepsDrawing(View, true);
        TabBar.DataContext = tab;
        ToolsHolder.Children.Clear();
        WindowToolTip.SetIsEnabled(FilesTab, true);
        filesTab = new ViewportOverlay(View, FilesTab, left: Ui.Theme.ToolStripInset, top: Ui.Theme.ToolStripInset) { IsWanted = true };
        // The debug overlay past it.
        View.PerformanceOverlayLeft = Ui.Theme.ToolStripInset * 2 + FilesButton.Width;
        folderSide = new FolderListSide(tab, Sides, FolderFrame, FolderFiles, FolderHandle, FilesButton);
        // The view's corners are the panel's: on the right too, unless the parts are there.
        ViewerHost.PropertyChanged += (_, e) =>
        {
            if (e.Property == BoundsProperty)
                RoundCorners();
        };
        RoundCorners();
        tab.PropertyChanged += OnTabChanged;
        ShowEdition();
    }

    /// <summary>The model shown; none before the first.</summary>
    internal ModelViewer? Viewer { get; private set; }

    /// <summary>The list of the folder's files, while it is shown.</summary>
    internal FolderFileList? FolderList => folderSide.List;

    internal FileTabBar Toolbar => TabBar;

    /// <summary>The window over the view of the button that shows and hides the folder's files.</summary>
    internal ViewportOverlay FilesTabOverlay => filesTab;

    private void RoundCorners() => View.RoundCorners(Ui.Theme.PanelRadius, left: true, right: ViewerHost.Bounds.Width < 1);

    /// <summary>Shows a model in place of the one before, which is let go; what the view draws stays until this one is read.</summary>
    internal void Show(ModelFile file)
    {
        ModelViewer? before = Viewer;
        View.Release();
        Viewer = new ModelViewer(file, tab, View, before);
        before?.Discard();
        // The window's shortcuts, while the view has the keyboard.
        View.KeyForwarded += key =>
        {
            KeyGesture gesture = KeyGesture.Parse(key);
            if (window is not null)
                WindowShortcuts.Raise(window, gesture.Key, gesture.KeyModifiers);
        };
        ViewerHost.Content = Viewer;
        FooterHost.Content = Viewer.DetachFooter();
    }

    /// <summary>Closes the model for good, with its tab or as the tab shows something else.</summary>
    internal void Destroy()
    {
        tab.PropertyChanged -= OnTabChanged;
        Viewer?.Discard();
        filesTab.Close();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        folderSide.Enter();
        window = TopLevel.GetTopLevel(this);
        // The page's keys work wherever the focus is, as a folder's do: those of the tab before what has the focus, those
        // of the model after it.
        window?.AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
        window?.AddHandler(KeyDownEvent, OnKeyLeft, RoutingStrategies.Bubble);
        ModalOverlay.StackChanged += OnCoversChanged;
        RetroMenu.OpenMenusChanged += OnMenusChanged;
        RefreshView();
        Dispatcher.UIThread.Post(() =>
        {
            if (window is not null)
                Focus();
        }, DispatcherPriority.Loaded);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        folderSide.Leave();
        window?.RemoveHandler(KeyDownEvent, OnWindowKeyDown);
        window?.RemoveHandler(KeyDownEvent, OnKeyLeft);
        ModalOverlay.StackChanged -= OnCoversChanged;
        RetroMenu.OpenMenusChanged -= OnMenusChanged;
        window = null;
    }

    /// <summary>Whether something the main window draws covers the view now: a dialog that fills it, a menu.</summary>
    internal bool Covered => window is not null && (ModalOverlay.IsDrawnIn(window) || RetroMenu.AnyOpenOver(window));

    private void OnCoversChanged(object? sender, TopLevel over)
    {
        if (over == window)
            RefreshView();
    }

    private void OnMenusChanged(object? sender, EventArgs e) => RefreshView();

    // The view is a native window, which covers what the main window draws: it hides under it, and is back once it's gone.
    private void RefreshView()
    {
        int request = ++shownRequest;
        if (Covered)
            View.IsVisible = false;
        else if (!View.IsVisible)
            DispatcherTimer.RunOnce(() =>
            {
                if (request == shownRequest)
                    View.IsVisible = true;
            }, ModelViewer.SettleTime);
    }

    private void OnTabChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ExplorerViewModel.GameEdition))
            ShowEdition();
        else if (e.PropertyName == nameof(ExplorerViewModel.Status) && StatusBar.StatusWorthShowing(tab.Status, tab.GameEdition))
            Viewer?.Say(tab.Status);
    }

    private void ShowEdition()
    {
        Edition.IsVisible = tab.GameEdition.Length > 0;
        EditionText.Text = tab.GameEdition;
        EditionMark.Edition = tab.GameEditionId;
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || window is null || ModalOverlay.IsOpen(window))
            return;
        bool typing = window.FocusManager?.GetFocusedElement() is TextBox;
        switch (e.Key, e.KeyModifiers)
        {
            case (Key.Escape, KeyModifiers.None):
                if (RetroMenu.CloseLastOpen(window))
                    break;
                // Out of the field first.
                if (typing)
                    Focus();
                else
                    Viewer?.Escape();
                break;
            case (Key.PageDown, KeyModifiers.None):
                tab.StepFolderFile(1);
                break;
            case (Key.PageUp, KeyModifiers.None):
                tab.StepFolderFile(-1);
                break;
            case (Key.Left, KeyModifiers.Alt):
                tab.GoBack();
                break;
            case (Key.Back, KeyModifiers.None) when !typing:
                tab.GoUp();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    // A key nothing under the focus took.
    private void OnKeyLeft(object? sender, KeyEventArgs e)
    {
        if (window is not null && !ModalOverlay.IsOpen(window))
            Viewer?.RunKey(e);
    }
}
