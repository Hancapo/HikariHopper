using Avalonia.Controls;
using Hikari;
using HikariHopper.Core;
using HikariHopper.ViewModels;

namespace HikariHopper.Views;

/// <summary>
/// Asks what to do with a drop whose names are already in the folder: replace them (a folder merges), skip them,
/// keep both (the dropped ones as "name (2)"), or cancel the drop. It closes itself once answered.
/// </summary>
public sealed class ImportConflictDialog : QuestionSheet
{
    private readonly ExplorerViewModel bridge;
    private readonly ImportConflicts pending;

    public ImportConflictDialog(ExplorerViewModel bridge, ImportConflicts pending)
    {
        (this.bridge, this.pending) = (bridge, pending);
        Heading = "ALREADY HERE";
        Words.Icon = "copy";
        Words.Ink = Hikari.Theme.InkAsset;
        Words.Question = pending.Names.Count == 1
            ? $"“{pending.Names[0]}” is already here."
            : $"{pending.Names.Count} of the {pending.Sources.Count} items are already here.";
        // One is in the question.
        if (pending.Names.Count > 1)
        {
            HashSet<string> folders = [.. pending.Sources.Where(Directory.Exists).Select(source => Path.GetFileName(Path.TrimEndingDirectorySeparator(source)))];
            var rows = new StackPanel();
            rows.Children.AddRange(pending.Names.Select((name, at) => FileRows.Row(name, "", seam: at > 0, folders.Contains(name))));
            Words.About = QuestionBody.Well(rows, FileRows.Most * FileRows.Height);
        }
        Add(new ChromeToolButton { Text = "Cancel", Raised = true }, Close);
        Add(new ChromeToolButton { Text = "Keep both", Raised = true }, () => Answer(ImportConflict.KeepBoth));
        Add(new ChromeToolButton { Text = "Skip", Raised = true }, () => Answer(ImportConflict.Skip));
        ReplaceButton = Add(new ChromeToolButton { Text = "Replace", Primary = true }, () => Answer(ImportConflict.Replace));
    }

    /// <summary>The names already here.</summary>
    internal IReadOnlyList<string> Names => pending.Names;

    internal ChromeToolButton ReplaceButton { get; }

    /// <summary>Carries on with the drop as answered, and closes.</summary>
    public void Answer(ImportConflict choice)
    {
        bridge.ResolveImport(pending, choice);
        Close();
    }
}
