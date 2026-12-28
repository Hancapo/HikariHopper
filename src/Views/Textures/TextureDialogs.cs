using HikariHopper.ViewModels;

namespace HikariHopper.Views;

/// <summary>
/// The dialogs the textures' tools ask in, one of each at a time: a tool's, and those the view model asks for to import
/// images over textures of their names and to paste one.
/// </summary>
/// <param name="show">Shows one: in the texture editor's own layer, or over the window.</param>
internal sealed class TextureDialogs
{
    private readonly TextureViewerViewModel viewModel;
    private readonly Action<TextureModalDialog> show;

    public TextureDialogs(TextureViewerViewModel viewModel, Action<TextureModalDialog> show)
    {
        this.viewModel = viewModel;
        this.show = show;
        viewModel.ImageImportConfirmationRequested += (_, _) =>
        {
            if (Import is null)
                Show(Import = new TextureImportDialog(), () => Import = null);
        };
        viewModel.PasteImageRequested += (_, _) =>
        {
            if (Paste is null)
                Show(Paste = new TexturePasteDialog(), () => Paste = null);
        };
    }

    /// <summary>One opened or closed.</summary>
    public event Action? Changed;

    public TextureToolDialog? Tool { get; private set; }

    public TextureImportDialog? Import { get; private set; }

    public TexturePasteDialog? Paste { get; private set; }

    public bool Any => Tool is not null || Import is not null || Paste is not null;

    /// <summary>Opens a tool's dialog, in place of the one open.</summary>
    public TextureToolDialog Open(TextureTool tool)
    {
        TextureToolDialog? previous = Tool;
        Tool = null;
        previous?.Close();
        TextureToolDialog dialog = Tool = tool switch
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
        Show(dialog, () =>
        {
            if (Tool == dialog)
                Tool = null;
        });
        return dialog;
    }

    private void Show(TextureModalDialog dialog, Action closed)
    {
        dialog.DataContext = viewModel;
        // QML onClosed: Qt.callLater(() => toolDialogLoader.active = false).
        dialog.Closed += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            closed();
            Changed?.Invoke();
        });
        Changed?.Invoke();
        show(dialog);
    }
}
