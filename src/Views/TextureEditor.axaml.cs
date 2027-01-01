using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Hikari;
using HikariHopper.ViewModels;

namespace HikariHopper.Views;

/// <summary>The tool dialogs <see cref="TextureEditor.OpenToolDialog"/> can show.</summary>
public enum TextureTool
{
    Resize,
    PowerOfTwo,
    Mipmaps,
    Format,
    Rename,
    Remove,
    Filters,
}

/// <summary>
/// The page of a texture dictionary's own tab: the tab's toolbar on top, with the preview's tools; the folder's other
/// dictionaries on the left, when asked for; the textures and the one picked; and the status bar. Its File and Edit
/// menus are the window's.
/// </summary>
/// <remarks>
/// Ctrl+F focuses texture search. The field keeps its own editing keys and printable characters. The page's keys work
/// wherever the focus is, as a folder's do, but not while a dialog or a menu is open.
/// </remarks>
public partial class TextureEditor : UserControl
{
    private readonly TextureViewerViewModel viewModel;
    private readonly ExplorerViewModel tab;
    private readonly FolderListSide folderSide;
    private TopLevel? window;
    private readonly TextureDialogs dialogs;
    private TextureUnsavedChangesDialog? unsavedDialog;

    /// <summary>For the XAML designer only: an editor over an empty view model.</summary>
    public TextureEditor() : this(new ExplorerViewModel())
    {
    }

    /// <param name="tab">The tab it is the page of.</param>
    /// <param name="textures">What it edits, unless it's the tab's own.</param>
    public TextureEditor(ExplorerViewModel tab, TextureViewerViewModel? textures = null)
    {
        this.tab = tab;
        viewModel = textures ?? tab.TextureViewer;
        InitializeComponent();
        // Its shortcuts tunnel down to the focused element, so focus lives inside the editor.
        Focusable = true;
        DataContext = viewModel;
        SplitGrid.ColumnDefinitions[0].Width = new GridLength(Hikari.Theme.TextureRailWidth);

        viewModel.PropertyChanged += ViewModelChanged;
        dialogs = new TextureDialogs(viewModel, dialog => dialog.Open(DialogLayer));
        dialogs.Changed += RefreshDropEnabled;
        _ = new TextureWork(WorkOverlay, viewModel);
        viewModel.UnsavedChangesRequested += (_, _) => OpenUnsavedDialog();
        Rail.ResizeRequested += (_, _) => OpenToolDialog(TextureTool.Resize);
        Rail.PowerOfTwoRequested += (_, _) => OpenToolDialog(TextureTool.PowerOfTwo);
        Rail.MipmapsRequested += (_, _) => OpenToolDialog(TextureTool.Mipmaps);
        Rail.FormatRequested += (_, _) => OpenToolDialog(TextureTool.Format);
        Rail.RenameRequested += (_, _) => OpenToolDialog(TextureTool.Rename);
        Rail.RemoveRequested += (_, _) => OpenToolDialog(TextureTool.Remove);
        Rail.FiltersRequested += (_, _) => OpenToolDialog(TextureTool.Filters);
        TabBar.DataContext = tab;
        TexturePreviewToolbar tools = Preview.DetachToolbar();
        tools.DataContext = viewModel;
        TabBar.ToolsHost.Content = tools;
        StatusBar.Tab = tab;
        Sides.Margin = WorkspaceView.PanelMargin;
        folderSide = new FolderListSide(tab, Sides, FolderFrame, FolderFiles, FolderHandle, Rail.FolderButton);
        RefreshDropEnabled();
    }

    public TextureViewerViewModel ViewModel => viewModel;

    /// <summary>The list of the folder's dictionaries, while it is shown.</summary>
    internal FolderFileList? FolderList => folderSide.List;

    internal FileTabBar Toolbar => TabBar;

    /// <summary>The open tool dialog (QML <c>toolDialogLoader.item</c>), if any.</summary>
    public TextureToolDialog? ToolDialog => dialogs.Tool;

    public TextureUnsavedChangesDialog? UnsavedDialog => unsavedDialog;

    public TextureImportDialog? ImportDialog => dialogs.Import;

    public TexturePasteDialog? PasteDialog => dialogs.Paste;

    /// <summary>Whether a modal dialog or a menu is showing; the shortcuts are blocked meanwhile.</summary>
    public bool PopupOpen => DialogLayer.HasDialogs || Rail.ContextMenuPopup.IsOpen || Rail.SortMenu is not null;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        folderSide.Enter();
        window = TopLevel.GetTopLevel(this);
        window?.AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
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
        window = null;
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || window is null || ModalOverlay.IsOpen(window))
            return;
        if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None)
        {
            // A dialog takes its own.
            if (DialogLayer.HasDialogs)
                return;
            if (!Hikari.RetroMenu.CloseLastOpen(window))
                Escape();
            e.Handled = true;
            return;
        }
        if (!PopupOpen && RunShortcut(e.Key, e.KeyModifiers))
            e.Handled = true;
    }

    // Peels back one layer at a time: an open menu closes first, an active search clears, and then it goes back to the
    // folder and leaves the file open.
    private void Escape()
    {
        if (Rail.ContextMenuPopup.IsOpen)
            Rail.ContextMenuPopup.Close();
        else if (Rail.SortMenu is { } sort)
            sort.Close();
        else if (!Rail.ClearSearch())
            tab.ShowFolder();
    }

    /// <summary>QML <c>openToolDialog(component)</c>: replaces any open tool dialog with a new one.</summary>
    public TextureToolDialog OpenToolDialog(TextureTool tool) => dialogs.Open(tool);

    /// <summary>QML <c>openUnsavedDialog()</c>.</summary>
    public void OpenUnsavedDialog()
    {
        if (unsavedDialog is { } existing)
        {
            if (!existing.IsOpen)
                existing.Open(DialogLayer);
            return;
        }
        var dialog = new TextureUnsavedChangesDialog { DataContext = viewModel };
        dialog.SaveRequested += (_, _) => _ = viewModel.ResolvePendingChanges("save");
        dialog.DiscardRequested += (_, _) => _ = viewModel.ResolvePendingChanges("discard");
        dialog.Rejected += (_, _) => _ = viewModel.ResolvePendingChanges("cancel");
        dialog.Closed += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (unsavedDialog == dialog && !dialog.IsOpen)
                unsavedDialog = null;
            RefreshDropEnabled();
        });
        unsavedDialog = dialog;
        RefreshDropEnabled();
        dialog.Open(DialogLayer);
    }

    private void ViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TextureViewerViewModel.CanImportImages))
            RefreshDropEnabled();
    }

    private void RefreshDropEnabled() =>
        DropArea.DropEnabled = viewModel.CanImportImages && dialogs.Tool is null && unsavedDialog is null;

    /// <summary>Runs the window shortcut for a key, if one matches and is enabled; true when it ran.</summary>
    internal bool RunShortcut(Key key, KeyModifiers modifiers)
    {
        bool anyDialog = dialogs.Any || unsavedDialog is not null;
        const KeyModifiers none = KeyModifiers.None, ctrl = KeyModifiers.Control;
        if (key == Key.F && modifiers == ctrl && !anyDialog)
        {
            Rail.FocusSearch();
            return true;
        }
        // Text input owns editing shortcuts and printable keys, including the viewport's F and 1.
        if (Rail.SearchField.IsKeyboardFocusWithin)
        {
            if (modifiers == none)
                return Rail.SearchKey(key);
            if (modifiers == ctrl && key is Key.C or Key.Z or Key.V)
                return false;
        }
        switch (key, modifiers)
        {
            case (Key.F2, none) when viewModel.CanEditSingle && dialogs.Paste is null:
                OpenToolDialog(TextureTool.Rename);
                return true;
            case (Key.Delete, none) when viewModel.CanRemove && dialogs.Paste is null:
                OpenToolDialog(TextureTool.Remove);
                return true;
            case (Key.C, ctrl) when viewModel.CanCopyImage && !anyDialog:
                viewModel.CopySelectedImage();
                return true;
            case (Key.Z, ctrl) when viewModel.CanUndo && dialogs.Paste is null:
                viewModel.Undo();
                return true;
            case (Key.V, ctrl) when viewModel.CanPasteImage && !anyDialog:
                _ = viewModel.RequestPasteImage();
                return true;
            case (Key.I, ctrl) when viewModel.CanImportImages && !anyDialog:
                _ = viewModel.ImportImagesFromFiles();
                return true;
            case (Key.S, ctrl) when viewModel.HasDocument && !viewModel.OperationBusy && viewModel.CanSaveSource:
                viewModel.SaveYtd();
                return true;
            case (Key.S, ctrl | KeyModifiers.Shift) when viewModel.HasDocument && !viewModel.OperationBusy:
                _ = viewModel.SaveYtdAs();
                return true;
            case (Key.E, ctrl) when viewModel.CanExtractSelection:
                _ = viewModel.ExtractSelected();
                return true;
            case (Key.PageDown, none) when !anyDialog:
                tab.StepFolderFile(1);
                return true;
            case (Key.PageUp, none) when !anyDialog:
                tab.StepFolderFile(-1);
                return true;
            case (Key.Left, KeyModifiers.Alt):
                tab.GoBack();
                return true;
            case (Key.Back, none):
                tab.GoUp();
                return true;
            case (Key.F, none):
                Preview.FitTexture();
                return true;
            case (Key.D1 or Key.NumPad1, none):
                Preview.ShowActualSize();
                return true;
            default:
                return false;
        }
    }
}
