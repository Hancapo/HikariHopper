using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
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
/// The texture editor of one explorer tab. On a texture dictionary's own tab it is the tab's page
/// (<see cref="InTab"/>); over a folder's, for the textures of a model open in the 3D viewer, it is a modal
/// that fills the main window over its blurred explorer (see <see cref="ModalOverlay"/>).
/// </summary>
/// <remarks>
/// <para>It shows itself over <see cref="Anchor"/> when the view model raises
/// <see cref="TextureViewerViewModel.OpenRequested"/>. Closing it (the close mark, Esc, Ctrl+W,
/// File › Close) asks the view model via <see cref="TextureViewerViewModel.RequestClose"/>, which may
/// show the unsaved-changes dialog; <see cref="TextureViewerViewModel.CloseRequested"/> then hides
/// it. Its tab closing removes it for good (<see cref="Destroy"/>).</para>
/// <para>Ctrl+F focuses texture search. The field keeps its own editing keys and printable characters.
/// Editor shortcuts are blocked while a dialog or menu is open. The main
/// window's own shortcuts are blocked while it is up, as under any modal.</para>
/// </remarks>
public partial class TextureEditor : UserControl, IModalContent
{
    private readonly TextureViewerViewModel viewModel;
    private ModalOverlay? overlay;
    private bool closeApproved;
    private TextureToolDialog? toolDialog;
    private TextureUnsavedChangesDialog? unsavedDialog;
    private TextureImportDialog? importDialog;
    private TexturePasteDialog? pasteDialog;
    // A long task shows the loading overlay only once it has run this long, so a quick one doesn't flash it.
    internal static TimeSpan WorkOverlayDelay { get; set; } = TimeSpan.FromMilliseconds(400);
    private readonly DispatcherTimer workReveal;

    /// <summary>For the XAML designer only: an editor over an empty view model.</summary>
    public TextureEditor() : this(new TextureViewerViewModel())
    {
    }

    public TextureEditor(TextureViewerViewModel viewModel, ExplorerViewModel? fileTab = null)
    {
        this.viewModel = viewModel;
        this.fileTab = fileTab;
        InitializeComponent();
        // Its shortcuts tunnel down to the focused element, so focus lives inside the editor.
        Focusable = true;
        DataContext = viewModel;
        SplitGrid.ColumnDefinitions[0].Width = new GridLength(Ui.Theme.TextureRailWidth);

        viewModel.PropertyChanged += ViewModelChanged;
        workReveal = new DispatcherTimer { Interval = WorkOverlayDelay };
        workReveal.Tick += (_, _) =>
        {
            workReveal.Stop();
            RefreshWorkOverlay(reveal: true);
        };
        WorkOverlay.CancelRequested += (_, _) => viewModel.CancelWork();
        viewModel.OpenRequested += (_, _) =>
        {
            closeApproved = false;
            Present();
        };
        viewModel.UnsavedChangesRequested += (_, _) =>
        {
            Present();
            OpenUnsavedDialog();
        };
        viewModel.CloseRequested += (_, _) =>
        {
            closeApproved = true;
            Close();
        };
        viewModel.ImageImportConfirmationRequested += (_, _) => OpenImportDialog();
        viewModel.PasteImageRequested += (_, _) => OpenPasteDialog();

        MenuRow.CloseRequested += (_, _) => Close();
        CloseMark.Click += (_, _) => Close();
        Rail.ResizeRequested += (_, _) => OpenToolDialog(TextureTool.Resize);
        Rail.PowerOfTwoRequested += (_, _) => OpenToolDialog(TextureTool.PowerOfTwo);
        Rail.MipmapsRequested += (_, _) => OpenToolDialog(TextureTool.Mipmaps);
        Rail.FormatRequested += (_, _) => OpenToolDialog(TextureTool.Format);
        Rail.RenameRequested += (_, _) => OpenToolDialog(TextureTool.Rename);
        Rail.RemoveRequested += (_, _) => OpenToolDialog(TextureTool.Remove);
        Rail.FiltersRequested += (_, _) => OpenToolDialog(TextureTool.Filters);
        if (fileTab is not null)
            ShowInTab(fileTab);
        else
            AddHandler(KeyDownEvent, ShortcutKeyDown, RoutingStrategies.Tunnel);
        RefreshTitle();
        RefreshDropEnabled();
    }

    public TextureViewerViewModel ViewModel => viewModel;

    /// <summary>What the editor shows over: a control in the main window. The main window's content when null.</summary>
    public Control? Anchor { get; set; }

    /// <summary>The document it shows and whether it has unsaved changes: "name *". Its kind is the icon beside it.</summary>
    public string Title { get; private set; } = "";

    /// <summary>Whether the editor is showing.</summary>
    public bool IsOpen => InTab || overlay?.IsShown == true;

    private bool destroying;

    /// <summary>QML <c>closeApproved</c>: the next close hides the editor instead of asking the view model.</summary>
    public bool CloseApproved => closeApproved;

    /// <summary>The open tool dialog (QML <c>toolDialogLoader.item</c>), if any.</summary>
    public TextureToolDialog? ToolDialog => toolDialog;

    public TextureUnsavedChangesDialog? UnsavedDialog => unsavedDialog;

    public TextureImportDialog? ImportDialog => importDialog;

    public TexturePasteDialog? PasteDialog => pasteDialog;

    /// <summary>Whether a modal dialog or a menu is showing; window shortcuts are blocked meanwhile.</summary>
    public bool PopupOpen => DialogLayer.HasDialogs || MenuRow.MenuOpen || Rail.ContextMenuPopup.IsOpen || Rail.SortMenu is not null;

    /// <summary>QML <c>present()</c>: shows the editor over the main window, or leaves it up if it is.</summary>
    public void Present()
    {
        if (IsOpen)
            return;
        Control? anchor = Anchor
            ?? ((Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow as MainWindow)?.ExplorerScreenHost;
        if (anchor is null)
            return;
        overlay = ModalOverlay.Show(anchor, this);
        if (overlay is not null)
            overlay.Closed += (_, _) => overlay = null;
        Dispatcher.UIThread.Post(() => Focus(), DispatcherPriority.Loaded);
    }

    /// <summary>
    /// Asks to close: hides the editor once the view model has approved (no unsaved changes, or they
    /// were saved or discarded), and otherwise asks the view model, which may ask the user first.
    /// </summary>
    public void Close()
    {
        if (closeApproved || destroying)
            overlay?.Close();
        else if (IsOpen)
            Dispatcher.UIThread.Post(viewModel.RequestClose);
    }

    /// <summary>
    /// Escape peels back one layer at a time: an open menu or context menu closes first, a dialog
    /// handles its own Escape, and an active search clears before the editor itself closes.
    /// </summary>
    void IModalContent.RequestClose()
    {
        if (Rail.ContextMenuPopup.IsOpen)
            Rail.ContextMenuPopup.Close();
        else if (Rail.SortMenu is { } sort)
            sort.Close();
        else if (MenuRow.MenuOpen)
            MenuRow.CloseMenus();
        else if (!DialogLayer.HasDialogs && !Rail.ClearSearch())
        {
            // From its own tab, Escape goes back to the folder and leaves the file open.
            if (fileTab is not null)
                fileTab.ShowFolder();
            else
                Close();
        }
    }

    /// <summary>QML <c>openToolDialog(component)</c>: replaces any open tool dialog with a new one.</summary>
    public TextureToolDialog OpenToolDialog(TextureTool tool)
    {
        if (toolDialog is { } previous)
        {
            previous.Closed -= ToolDialogClosed;
            previous.Close();
            toolDialog = null;
        }
        TextureToolDialog dialog = tool switch
        {
            TextureTool.Resize => new TextureResizeDialog(),
            TextureTool.PowerOfTwo => new TextureResizeDialog { PowerOfTwo = true },
            TextureTool.Mipmaps => new TextureMipmapsDialog(),
            TextureTool.Format => new TextureFormatDialog(),
            TextureTool.Rename => new TextureRenameDialog(),
            TextureTool.Remove => new TextureRemoveDialog(),
            TextureTool.Filters => new TextureFiltersDialog(),
            _ => throw new ArgumentOutOfRangeException(nameof(tool)),
        };
        dialog.DataContext = viewModel;
        dialog.Closed += ToolDialogClosed;
        toolDialog = dialog;
        RefreshDropEnabled();
        dialog.Open(DialogLayer);
        return dialog;
    }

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

    /// <summary>Removes the editor for good when its tab is removed (QML's Instantiator destroying the delegate).</summary>
    public void Destroy()
    {
        destroying = true;
        overlay?.Close();
    }

    private void OpenImportDialog()
    {
        if (importDialog is not null)
            return;
        var dialog = new TextureImportDialog { DataContext = viewModel };
        dialog.Closed += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            importDialog = null;
            RefreshDropEnabled();
        });
        importDialog = dialog;
        dialog.Open(DialogLayer);
    }

    private void OpenPasteDialog()
    {
        if (pasteDialog is not null)
            return;
        var dialog = new TexturePasteDialog { DataContext = viewModel };
        dialog.Closed += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            pasteDialog = null;
            RefreshDropEnabled();
        });
        pasteDialog = dialog;
        dialog.Open(DialogLayer);
    }

    private void ToolDialogClosed(object? sender, EventArgs e)
    {
        // QML onClosed: Qt.callLater(() => toolDialogLoader.active = false).
        Dispatcher.UIThread.Post(() =>
        {
            if (toolDialog == sender)
                toolDialog = null;
            RefreshDropEnabled();
        });
    }

    private void ViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TextureViewerViewModel.SourceName) or nameof(TextureViewerViewModel.Modified)
            or nameof(TextureViewerViewModel.Saving) or nameof(TextureViewerViewModel.IsDrawable))
            RefreshTitle();
        if (e.PropertyName == nameof(TextureViewerViewModel.CanImportImages))
            RefreshDropEnabled();
        if (e.PropertyName == nameof(TextureViewerViewModel.Work))
            RefreshWorkOverlay(reveal: false);
    }

    /// <summary>
    /// Shows the running long task on the loading overlay: what it is, the item in hand, the share done and the count
    /// when it has them, and Cancel when it can stop. It appears <see cref="WorkOverlayDelay"/> into the task
    /// (<paramref name="reveal"/> is that moment) and goes when the task ends.
    /// </summary>
    private void RefreshWorkOverlay(bool reveal)
    {
        WorkProgress? work = viewModel.Work;
        if (work is null)
        {
            workReveal.Stop();
            WorkOverlay.IsVisible = false;
            WorkOverlay.IsRunning = false;
            WorkOverlay.CanCancel = false;
            return;
        }
        WorkOverlay.Title = work.Title;
        WorkOverlay.Detail = work.Current;
        WorkOverlay.Progress = work.Fraction;
        WorkOverlay.ProgressText = work.Count;
        if (WorkOverlay.IsVisible)
            return;
        if (reveal || WorkOverlayDelay <= TimeSpan.Zero)
        {
            WorkOverlay.CanCancel = work.Cancellable;
            WorkOverlay.IsVisible = true;
            WorkOverlay.IsRunning = true;
        }
        else if (!workReveal.IsEnabled)
        {
            workReveal.Interval = WorkOverlayDelay;
            workReveal.Start();
        }
    }

    private void RefreshTitle()
    {
        Title = viewModel.SourceName.Length == 0
            ? ""
            : $"{viewModel.SourceName}{(viewModel.Modified && !viewModel.Saving ? " *" : "")}";
        TitleText.Text = Title;
        // The icon the explorer gives the file: a texture dictionary, or the drawable whose textures these are.
        TitleGlyph.FileKind = viewModel.IsDrawable ? "Drawable" : "Texture Dictionary";
    }

    private void RefreshDropEnabled() =>
        DropArea.DropEnabled = viewModel.CanImportImages && toolDialog is null && unsavedDialog is null;

    private void ShortcutKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || PopupOpen)
            return;
        if (RunShortcut(e.Key, e.KeyModifiers))
            e.Handled = true;
    }

    /// <summary>Runs the window shortcut for a key, if one matches and is enabled; true when it ran.</summary>
    internal bool RunShortcut(Key key, KeyModifiers modifiers)
    {
        bool anyDialog = toolDialog is not null || unsavedDialog is not null || importDialog is not null || pasteDialog is not null;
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
            case (Key.F2, none) when viewModel.CanEditSingle && pasteDialog is null:
                OpenToolDialog(TextureTool.Rename);
                return true;
            case (Key.Delete, none) when viewModel.CanRemove && pasteDialog is null:
                OpenToolDialog(TextureTool.Remove);
                return true;
            case (Key.C, ctrl) when viewModel.CanEditSingle && !anyDialog:
                viewModel.CopySelectedImage();
                return true;
            case (Key.Z, ctrl) when viewModel.CanUndo && pasteDialog is null:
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
            case (Key.W, ctrl) when !InTab:
                Close();
                return true;
            case (Key.PageDown, none) when fileTab is not null && !anyDialog:
                fileTab.StepFolderDictionary(1);
                return true;
            case (Key.PageUp, none) when fileTab is not null && !anyDialog:
                fileTab.StepFolderDictionary(-1);
                return true;
            case (Key.Left, KeyModifiers.Alt) when fileTab is not null:
                fileTab.GoBack();
                return true;
            case (Key.Back, none) when fileTab is not null:
                fileTab.GoUp();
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
