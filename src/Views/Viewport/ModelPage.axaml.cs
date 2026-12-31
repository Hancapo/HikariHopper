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
/// The page of a model's own tab, or a dictionary of animation clips': the toolbar back to its folder, the folder's other files, the 3D view, the model's parts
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
        // Dialogs open over the view in a pane of their own, and it keeps drawing.
        ModalOverlay.SetKeepsDrawing(View, true);
        TabBar.DataContext = tab;
        filesTab = FilesTab.Over(View);
        filesTab.IsWanted = true;
        // The debug overlay past it.
        View.PerformanceOverlayLeft = FilesTab.Width + Ui.Theme.ToolStripInset;
        folderSide = new FolderListSide(tab, Sides, FolderFrame, FolderFiles, FolderHandle, FilesTab);
        // The view's corners are the panel's: on the right too, unless the parts are there.
        ViewerHost.PropertyChanged += (_, e) =>
        {
            if (e.Property == BoundsProperty)
                RoundCorners();
        };
        RoundCorners();
        tab.PropertyChanged += OnTabChanged;
        Edition.Tab = tab;
    }

    /// <summary>The model shown; none before the first.</summary>
    internal ModelViewer? Viewer { get; private set; }

    /// <summary>The list of the folder's files, while it is shown.</summary>
    internal FolderFileList? FolderList => folderSide.List;

    internal FileTabBar Toolbar => TabBar;

    /// <summary>The window over the view of the button that shows and hides the folder's files.</summary>
    internal ViewportOverlay FilesTabOverlay => filesTab;
    internal ViewportPanelTab FilesTab { get; } = new(Dock.Left, "Files", "folder");

    private void RoundCorners() => View.RoundCorners(Ui.Theme.PanelRadius, left: true, right: ViewerHost.Bounds.Width < 1);

    /// <summary>Shows a model in place of the one before, which is let go; what the view draws stays until this one is read.</summary>
    /// <param name="side">What's beside it in place of its details.</param>
    internal void Show(ModelFile file, Control? side = null)
    {
        ModelViewer? before = Viewer;
        View.Release();
        Viewer = new ModelViewer(file, tab, View, before, side);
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
        StageHost.Content = Viewer.Stage;
        Viewer.TextureLargeChanged += ShowStage;
        ShowStage();
    }

    // The texture shown large takes the view's place at once, and gives it back.
    private void ShowStage()
    {
        StageHost.IsVisible = Viewer?.TextureLarge == true;
        RefreshView(settled: true);
    }

    /// <summary>Closes the model for good, with its tab or as the tab shows something else.</summary>
    internal void Destroy()
    {
        destroyed = true;
        pictures?.Dispose();
        tab.PropertyChanged -= OnTabChanged;
        Edition.Tab = null;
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
    private void RefreshView(bool settled = false)
    {
        int request = ++shownRequest;
        if (Covered || StageHost.IsVisible || noted)
            View.IsVisible = false;
        else if (settled)
            View.IsVisible = true;
        else if (!View.IsVisible)
            DispatcherTimer.RunOnce(() =>
            {
                if (request == shownRequest)
                    View.IsVisible = true;
            }, ModelViewer.SettleTime);
    }

    private void OnTabChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ExplorerViewModel.Status) && StatusBar.StatusWorthShowing(tab.Status, tab.GameEdition))
            Viewer?.Say(tab.Status);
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
