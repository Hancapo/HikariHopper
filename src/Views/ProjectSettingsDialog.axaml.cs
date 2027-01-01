using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Hikari;
using HikariHopper.Core;
using HikariHopper.Infrastructure;
using HikariHopper.ViewModels;

namespace HikariHopper.Views;

/// <summary>
/// What a project's own file keeps, to change: its name, the game and the DLC level it's for, and its files from outside
/// its folder. Nothing is written until Save, and then by who asked.
/// </summary>
public partial class ProjectSettingsDialog : UserControl, IModalContent
{
    private const double RowHeight = 28;
    private const int VisibleRows = 6;

    private readonly Project? project;
    private readonly GameEditionInfo edition;
    private readonly ProjectSettings settings;
    private readonly List<string> outside;
    private readonly TaskCompletionSource<ProjectSettings?> done = new();
    private ModalOverlay? overlay;

    /// <summary>An empty one, for the XAML loader and previews.</summary>
    public ProjectSettingsDialog() : this(null, new(), GameCatalog.Editions[0], [])
    {
    }

    internal ProjectSettingsDialog(Project? project, ProjectSettings settings, GameEditionInfo edition, IReadOnlyList<WorldLevel> levels)
    {
        (this.project, this.settings, this.edition) = (project, settings, edition);
        outside = [.. settings.Outside];
        InitializeComponent();
        NameField.Text = settings.Name ?? "";
        NameField.PlaceholderText = project?.FolderName ?? "";
        KeptText.Text = $"Kept in {Path.GetFileName(project?.SettingsFile)}";
        ThemedToolTip.Set(KeptText, project?.SettingsFile ?? "");

        // The editions whose maps are made here; a game this version doesn't know stays as it is.
        List<FlatComboOption> games = [new("Any"), .. GameCatalog.Editions.Where(each => each.Game.Module.MapFormat(each) is not null).Select(each => new FlatComboOption(each.ShortName, ProjectSettings.KeyOf(each)))];
        Choose(GameCombo, games, settings.Game);
        List<FlatComboOption> named = [new("Whichever is shown"), .. levels.Select(level => new FlatComboOption(level.Name, WorldLevel.Key(level.Level)))];
        Choose(LevelCombo, named, settings.Level);
        GameCombo.Activated += (_, _) => Refresh();
        ListScroller.MaxHeight = VisibleRows * RowHeight;
        var add = new MenuRowItem("plus", "Add files…", "");
        add.Triggered += () => _ = Add();
        AddSlot.Children.Add(add);
        CancelButton.Click += (_, _) => Close();
        CloseMark.Click += (_, _) => Close();
        SaveButton.Click += (_, _) =>
        {
            done.TrySetResult(Edited);
            Close();
        };
        Fill();
        Refresh();
    }

    private static void Choose(FlatComboBox box, List<FlatComboOption> options, string? value)
    {
        int at = options.FindIndex(option => string.Equals(option.Value as string, value, StringComparison.OrdinalIgnoreCase));
        if (at < 0)
        {
            at = options.Count;
            options.Add(new FlatComboOption(value!, value));
        }
        box.ItemsSource = options;
        box.SelectedIndex = at;
    }

    public bool IsOpen => overlay?.IsShown == true;

    /// <summary>The settings as they'd be saved.</summary>
    internal ProjectSettings Edited => settings with
    {
        Name = NameField.Text?.Trim() is { Length: > 0 } name && name != project?.FolderName ? name : null,
        Game = GameCombo.CurrentValue as string,
        Level = LevelCombo.CurrentValue as string,
        Outside = [.. outside],
    };

    /// <summary>The files from elsewhere listed; for tests.</summary>
    internal IReadOnlyList<string> Outside => outside;

    /// <summary>Shows them over the window <paramref name="anchor"/> is in; as they're to be saved, or null.</summary>
    internal static Task<ProjectSettings?> Edit(Control anchor, Project project, ProjectSettings settings, GameEditionInfo edition, IReadOnlyList<WorldLevel> levels)
    {
        if (TopLevel.GetTopLevel(anchor) is not { } top || ModalOverlay.IsOpen(top))
            return Task.FromResult<ProjectSettings?>(null);
        var dialog = new ProjectSettingsDialog(project, settings, edition, levels);
        dialog.overlay = ModalOverlay.Show(anchor, dialog);
        if (dialog.overlay is null)
            return Task.FromResult<ProjectSettings?>(null);
        dialog.overlay.Closed += (_, _) =>
        {
            dialog.overlay = null;
            dialog.done.TrySetResult(null);
        };
        return dialog.done.Task;
    }

    void IModalContent.RequestClose() => Close();

    private void Close() => overlay?.Close();

    private void Refresh()
    {
        GameNote.IsVisible = !ProjectSettings.IsFor(GameCombo.CurrentValue as string, edition);
        GameNote.Text = $"It closes here once saved: open it from {GameCombo.DisplayText}.";
    }

    internal async Task Add()
    {
        if (project is null)
            return;
        foreach (string file in await AppServices.Dialogs.PickOpenFilesAsync("Add files from elsewhere", [], allowMultiple: true))
            if (!project.IsInside(file) && project.Relative(file) is var path && !outside.Contains(path, StringComparer.OrdinalIgnoreCase))
                outside.Add(path);
        Fill();
    }

    /// <summary>Takes a file from elsewhere out of the list.</summary>
    internal void Remove(string path)
    {
        outside.Remove(path);
        Fill();
    }

    private void Fill()
    {
        FileRows.Children.Clear();
        foreach (string path in outside)
        {
            var name = new TextBlock { Text = Path.GetFileName(path), FontFamily = Hikari.Theme.MonoFont, FontSize = Hikari.Theme.SmallFontSize, Foreground = Hikari.Theme.TextRow, VerticalAlignment = VerticalAlignment.Center };
            var place = new TextBlock
            {
                Text = Path.GetDirectoryName(path) is { Length: > 0 } folder ? MapSaving.Shorten(folder, 30) : "",
                FontFamily = Hikari.Theme.MonoFont, FontSize = Hikari.Theme.SmallFontSize, Foreground = Hikari.Theme.TextFaint, Margin = new Thickness(12, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center,
            };
            var icon = new LucideIcon { IconName = "link", Width = 13, Height = 13, Weight = 1.6, Stroke = Hikari.Theme.TextDim, Margin = new Thickness(9, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center };
            var gone = new ChromeToolButton { Width = 24, Height = 24, Bordered = false, IconKind = "close", IconSize = 10, IconThickness = 1.4, CornerRadius = Hikari.Theme.InnerCorner, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(gone, $"Take {Path.GetFileName(path)} out");
            gone.Click += (_, _) => Remove(path);
            DockPanel.SetDock(icon, Dock.Left);
            DockPanel.SetDock(gone, Dock.Right);
            DockPanel.SetDock(place, Dock.Right);
            var row = new DockPanel { Height = RowHeight, Children = { icon, gone, place, name } };
            ThemedToolTip.Set(row, path);
            FileRows.Children.Add(row);
        }
    }
}
