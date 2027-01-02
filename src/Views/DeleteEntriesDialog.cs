using System.ComponentModel;
using Hikari;
using HikariHopper.ViewModels;

namespace HikariHopper.Views;

/// <summary>
/// Confirms deleting the selection, and says whether it can be had back: loose files go to the Recycle Bin, those of an
/// archive don't. It closes itself once the deletion starts or is cancelled.
/// </summary>
public sealed class DeleteEntriesDialog : QuestionSheet
{
    private readonly ExplorerViewModel bridge;
    private readonly ChromeToolButton confirm;

    public DeleteEntriesDialog(ExplorerViewModel bridge)
    {
        this.bridge = bridge;
        Heading = "DELETE";
        Words.Icon = "trash-2";
        Words.Ink = Hikari.Theme.Error;
        Add(new ChromeToolButton { Text = "Cancel", Raised = true }, Close);
        confirm = Add(new ChromeToolButton { Text = "Delete", Destructive = true }, Submit);
        Closed += (_, _) => bridge.PropertyChanged -= OnBridgePropertyChanged;
        Refresh();
    }

    /// <summary>Starts the deletion.</summary>
    public void Submit()
    {
        if (bridge.DeleteSelectedFiles())
            Close();
    }

    protected override void OnPresented() => bridge.PropertyChanged += OnBridgePropertyChanged;

    private void OnBridgePropertyChanged(object? sender, PropertyChangedEventArgs e) => Refresh();

    private void Refresh()
    {
        bool one = bridge.SelectionCount == 1;
        Words.Question = one ? $"Delete “{bridge.SelectedName}”?" : $"Delete {bridge.SelectionCount} items?";
        Words.Detail = bridge.SelectionInArchives switch
        {
            true => $"{(one ? "It is" : "They are")} removed from the archive, not moved to the Recycle Bin.",
            false => $"{(one ? "It is" : "They are")} moved to the Recycle Bin.",
            null => "Those in archives are removed, the others moved to the Recycle Bin.",
        };
        confirm.IsEnabled = !bridge.EntryOperationBusy;
    }
}
