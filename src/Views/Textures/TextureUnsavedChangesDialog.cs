using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Hikari;

namespace HikariHopper.Views;

/// <summary>
/// Asks whether to save a document's changes before it closes or another takes its place, over the editor it's in. Save
/// and Don't save close the dialog and raise <see cref="SaveRequested"/> and <see cref="DiscardRequested"/>; Cancel, the
/// close mark and Escape reject it.
/// </summary>
public sealed class TextureUnsavedChangesDialog : TextureModalDialog
{
    private string? documentName;

    public TextureUnsavedChangesDialog()
    {
        Width = Hikari.Theme.DialogWidth;
        Words.Icon = "file";
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right, Children = { CancelButton, DiscardButton, SaveButton } };
        var frame = new SheetFrame { Heading = "UNSAVED CHANGES", CloseLabel = "Cancel", Footer = buttons, Content = new Border { Padding = new Thickness(16), Child = Words } };
        frame.CloseRequested += Reject;
        Content = frame;
        CancelButton.Click += (_, _) => Reject();
        DiscardButton.Click += (_, _) =>
        {
            Close();
            DiscardRequested?.Invoke(this, EventArgs.Empty);
        };
        SaveButton.Click += (_, _) =>
        {
            Close();
            SaveRequested?.Invoke(this, EventArgs.Empty);
        };
        OnViewModelChanged(null);
    }

    /// <summary>The document asked about, when it isn't the texture viewer's: a 3D viewer's file, say.</summary>
    public string? DocumentName
    {
        get => documentName;
        set
        {
            documentName = value;
            OnViewModelChanged(null);
        }
    }

    public event EventHandler? SaveRequested;

    public event EventHandler? DiscardRequested;

    internal QuestionBody Words { get; } = new();

    internal ChromeToolButton CancelButton { get; } = new() { Text = "Cancel", Raised = true, Width = DialogSheet.ButtonWidth, Height = Hikari.Theme.DialogButtonHeight };

    internal ChromeToolButton DiscardButton { get; } = new() { Text = "Don't save", Raised = true, Width = DialogSheet.ButtonWidth, Height = Hikari.Theme.DialogButtonHeight };

    internal ChromeToolButton SaveButton { get; } = new() { Text = "Save", Primary = true, Width = DialogSheet.ButtonWidth, Height = Hikari.Theme.DialogButtonHeight };

    protected override void OnViewModelChanged(string? property)
    {
        base.OnViewModelChanged(property);
        string name = documentName ?? ViewModel?.SourceName ?? "";
        Words.Question = $"Save changes to “{name}”?";
        Words.Ink = FileRows.InkFor(name);
        SaveButton.IsEnabled = ViewModel is not { OperationBusy: true };
    }
}
