using Avalonia.Controls;
using Hikari;

namespace HikariHopper.Views;

/// <summary>What the prompt before closing was answered with.</summary>
public enum UnsavedChoice
{
    Cancel,
    Discard,
    Save,
}

/// <summary>
/// Asks, before the app or a tab closes, whether to save every file it has unsaved: the files are listed with where
/// each is open. Save all keeps it up, its buttons off, while they are written, and whoever asked closes it then;
/// Don't save and Cancel (the close mark, Escape) close it at once.
/// </summary>
public sealed class UnsavedFilesDialog : QuestionSheet
{
    private readonly TaskCompletionSource<UnsavedChoice> answer = new();
    private bool saving;

    /// <param name="files">The files with unsaved changes.</param>
    /// <param name="closing">What closes, as the question says it: "HikariHopper closes".</param>
    public UnsavedFilesDialog(IReadOnlyList<UnsavedFile> files, string closing)
    {
        Files = files;
        Heading = "UNSAVED CHANGES";
        Words.Icon = files.Count == 1 ? "file" : "file-stack";
        Words.Ink = files.Count == 1 ? FileRows.InkFor(files[0].Name) : Hikari.Theme.InkAsset;
        Words.Question = $"Save {(files.Count == 1 ? "1 file" : $"{files.Count} files")} before {closing}?";
        Rows.Children.AddRange(files.Select((file, at) => FileRows.Row(file.Name, file.Where, seam: at > 0)));
        Words.About = QuestionBody.Well(Rows, FileRows.Most * FileRows.Height);
        CancelButton = Add(new ChromeToolButton { Text = "Cancel", Raised = true }, Cancel);
        DiscardButton = Add(new ChromeToolButton { Text = "Don't save", Raised = true }, () => Answer(UnsavedChoice.Discard));
        SaveButton = Add(new ChromeToolButton { Text = files.Count == 1 ? "Save" : "Save all", Primary = true }, () => Answer(UnsavedChoice.Save));
        // Closed by anything but its buttons (its window going, say), nothing is to be done.
        Closed += (_, _) => answer.TrySetResult(UnsavedChoice.Cancel);
    }

    /// <summary>The files asked about.</summary>
    public IReadOnlyList<UnsavedFile> Files { get; }

    /// <summary>Whether the files are being saved: the buttons are off meanwhile, and Escape does nothing.</summary>
    public bool Saving => saving;

    internal ChromeToolButton CancelButton { get; }

    internal ChromeToolButton DiscardButton { get; }

    internal ChromeToolButton SaveButton { get; }

    /// <summary>The files' rows; for tests.</summary>
    internal StackPanel Rows { get; } = new();

    /// <summary>Shows the prompt over the window <paramref name="anchor"/> is in; done once it is answered.</summary>
    public Task<UnsavedChoice> Ask(Control anchor)
    {
        Present(anchor);
        if (!IsOpen)
            answer.TrySetResult(UnsavedChoice.Cancel);
        return answer.Task;
    }

    protected override void Cancel() => Answer(UnsavedChoice.Cancel);

    private void Answer(UnsavedChoice choice)
    {
        if (saving || answer.Task.IsCompleted)
            return;
        if (choice == UnsavedChoice.Save)
        {
            saving = true;
            CancelButton.IsEnabled = false;
            CloseMark?.IsEnabled = false;
            DiscardButton.IsEnabled = false;
            SaveButton.IsEnabled = false;
        }
        answer.TrySetResult(choice);
        if (choice != UnsavedChoice.Save)
            Close();
    }
}
