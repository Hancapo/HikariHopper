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
/// The page of a text file's own tab: the toolbar back to its folder, the folder's other files, and the text. The list and
/// its button are the tab's and stay as files go by; each file has a <see cref="TextViewer"/> of its own.
/// </summary>
public partial class TextPage : UserControl
{
    private readonly ExplorerViewModel tab;
    private readonly FolderListSide folderSide;
    private readonly ChromeToolButton filesButton = new() { Classes = { "tool" }, Width = 28, IconKind = "parts" };
    private TopLevel? window;

    /// <summary>For the XAML loader only.</summary>
    public TextPage() : this(new ExplorerViewModel { IsFileTab = true })
    {
    }

    public TextPage(ExplorerViewModel tab)
    {
        this.tab = tab;
        InitializeComponent();
        TabBar.DataContext = tab;
        TabBar.TypesText = true;
        Edition.Tab = tab;
        folderSide = new FolderListSide(tab, Sides, FolderFrame, FolderFiles, FolderHandle, filesButton);
        tab.PropertyChanged += OnTabChanged;
    }

    /// <summary>The text shown; none before the first.</summary>
    internal TextViewer? Viewer { get; private set; }

    /// <summary>The list of the folder's files, while it is shown.</summary>
    internal FolderFileList? FolderList => folderSide.List;

    internal FileTabBar Toolbar => TabBar;

    /// <summary>Shows and hides the folder's files; first in the text's toolbar.</summary>
    internal ChromeToolButton FilesButton => filesButton;

    /// <summary>Shows a text in place of the one before, which is let go.</summary>
    internal void Show(TextFile file)
    {
        TextViewer? before = Viewer;
        Viewer = new TextViewer(file, tab, before);
        before?.Discard();
        before?.FilesHost.Children.Clear();
        Viewer.FilesHost.Children.Add(filesButton);
        ViewerHost.Content = Viewer;
        FooterHost.Content = Viewer.DetachFooter();
        FocusText();
    }

    /// <summary>Closes the text for good, with its tab or as the tab shows something else.</summary>
    internal void Destroy()
    {
        tab.PropertyChanged -= OnTabChanged;
        Edition.Tab = null;
        Viewer?.Discard();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        folderSide.Enter();
        // The page's keys work wherever the focus is, as a folder's do.
        window = TopLevel.GetTopLevel(this);
        window?.AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
        FocusText();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        folderSide.Leave();
        window?.RemoveHandler(KeyDownEvent, OnWindowKeyDown);
        window = null;
    }

    // The text has the keyboard once it is laid out, unless something opened over it meanwhile.
    private void FocusText() => Dispatcher.UIThread.Post(() =>
    {
        if (window is not null && !ModalOverlay.IsOpen(window))
            Viewer?.FocusBody();
    }, DispatcherPriority.Loaded);

    private void OnTabChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ExplorerViewModel.Status) && StatusBar.StatusWorthShowing(tab.Status, tab.GameEdition))
            Viewer?.Say(tab.Status);
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || window is null || ModalOverlay.IsOpen(window))
            return;
        switch (e.Key, e.KeyModifiers)
        {
            case (Key.Escape, KeyModifiers.None):
                if (!RetroMenu.CloseLastOpen(window))
                    Viewer?.Escape();
                break;
            // Page Down alone is the text's.
            case (Key.PageDown, KeyModifiers.Control):
                tab.StepFolderFile(1);
                break;
            case (Key.PageUp, KeyModifiers.Control):
                tab.StepFolderFile(-1);
                break;
            case (Key.Left, KeyModifiers.Alt):
                tab.GoBack();
                break;
            default:
                Viewer?.RunKey(e);
                return;
        }
        e.Handled = true;
    }
}
