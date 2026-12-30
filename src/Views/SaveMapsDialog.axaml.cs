using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using HikariHopper.Core;
using HikariHopper.Infrastructure;
using HikariHopper.ViewModels;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

/// <summary>
/// Asks which of the maps changed to save, and to which folder: those used before are listed, and any other can be
/// picked. Maps that have files in different folders go back to them until another is chosen for all. One that would take
/// the place of a file that isn't its own says so.
/// </summary>
public partial class SaveMapsDialog : UserControl, IModalContent
{
    private const double RowHeight = 32;
    private const int VisibleRows = 8;
    private const double UntickedOpacity = 0.55;

    // The letters of a folder's path its box has room for.
    private const int LongestFolder = 50;

    private readonly MapEdits edits;
    private readonly List<(EditedMap Map, SquareCheckBox Box, TextBlock Replaces)> rows = [];
    private readonly List<string> folders;
    private readonly TaskCompletionSource<bool> done = new();
    private ModalOverlay? overlay;

    // The folder chosen for all of them; none while each has its own.
    private string? folder;

    // Save was pressed: what comes of it is known once the files are written, after this closed.
    private bool answered;

    // The folder's box is being filled.
    private bool filling;

    /// <summary>An empty one, for the XAML loader and previews.</summary>
    public SaveMapsDialog() : this(new MapEdits(GameCatalog.Editions[0]), [])
    {
    }

    internal SaveMapsDialog(MapEdits edits, IReadOnlyList<EditedMap> maps)
    {
        this.edits = edits;
        InitializeComponent();
        folders = [.. WorldToolSettings.MapsFolders(edits.Edition.Id)];
        // The project's first, open as it is.
        if (edits.Project?.MapsFolder is { } project && Directory.Exists(project))
        {
            folders.RemoveAll(other => string.Equals(other, project, StringComparison.OrdinalIgnoreCase));
            folders.Insert(0, project);
        }
        ListScroller.MaxHeight = VisibleRows * RowHeight;
        foreach (EditedMap map in maps)
            MapRows.Children.Add(Row(map));
        string?[] own = [.. maps.Select(map => MapSaving.FolderOf(map) ?? folders.FirstOrDefault()).Distinct(StringComparer.OrdinalIgnoreCase)];
        folder = own.Length == 1 ? own[0] : null;
        Fill();
        FolderCombo.Activated += (_, _) => _ = Choose(FolderCombo.CurrentValue as string);
        CancelButton.Click += (_, _) => Close();
        CloseMark.Click += (_, _) => Close();
        SaveButton.Click += (_, _) => _ = Save();
    }

    public bool IsOpen => overlay?.IsShown == true;

    /// <summary>The check boxes, by the maps' names; for tests.</summary>
    internal SquareCheckBox BoxOf(string map) => rows.Single(row => row.Map.Name == map).Box;

    /// <summary>Whether a map's row says it takes a file's place; for tests.</summary>
    internal bool Replaces(string map) => rows.Single(row => row.Map.Name == map).Replaces.IsVisible;

    /// <summary>
    /// Saves the maps changed: with <paramref name="direct"/>, at once if they all have files; else as it's answered
    /// here. True once what was asked for is saved.
    /// </summary>
    internal static Task<bool> Save(Control anchor, MapEdits? maps, bool direct)
    {
        EditedMap[] changed = [.. maps?.Maps.Where(map => map.Changed) ?? []];
        if (maps is null || changed.Length == 0)
            return Task.FromResult(true);
        string?[] places = [.. changed.Select(map => MapSaving.PlaceOf(maps, map))];
        if (direct && places.All(place => place is not null))
            return MapSaving.Save(maps, [.. changed.Zip(places, (map, place) => (map, place!))]);
        if (TopLevel.GetTopLevel(anchor) is not { } top || ModalOverlay.IsOpen(top))
            return Task.FromResult(false);
        var dialog = new SaveMapsDialog(maps, changed);
        dialog.overlay = ModalOverlay.Show(anchor, dialog);
        if (dialog.overlay is null)
            return Task.FromResult(false);
        dialog.overlay.Closed += (_, _) =>
        {
            dialog.overlay = null;
            if (!dialog.answered)
                dialog.done.TrySetResult(false);
        };
        return dialog.done.Task;
    }

    void IModalContent.RequestClose() => Close();

    private void Close() => overlay?.Close();

    // The folder each goes to: the one chosen, or its own, or the last used.
    private string? FolderOf(EditedMap map) => folder ?? MapSaving.FolderOf(map) ?? folders.FirstOrDefault();

    // The folders used before, the one chosen among them; first what stands for each map's own, while that's how they are.
    private void Fill()
    {
        filling = true;
        var options = new List<FlatComboOption>();
        if (folder is null && folders.Count > 0)
            options.Add(new FlatComboOption("Each in its own folder"));
        options.AddRange(folders.Select(path => new FlatComboOption(MapSaving.Shorten(path, LongestFolder), path)));
        options.Add(new FlatComboOption("Choose a folder…", ""));
        FolderCombo.ItemsSource = options;
        FolderCombo.SelectedIndex = folder is null ? 0 : options.FindIndex(option => string.Equals(option.Value as string, folder, StringComparison.OrdinalIgnoreCase));
        ThemedToolTip.Set(FolderCombo, folder ?? "");
        filling = false;
        Refresh();
    }

    private async Task Choose(string? path)
    {
        if (filling)
            return;
        if (path is { Length: 0 })
        {
            path = await AppServices.Dialogs.PickFolderAsync("Save maps to", folder ?? folders.FirstOrDefault());
            if (path is { Length: > 0 } picked && !folders.Contains(picked, StringComparer.OrdinalIgnoreCase))
                folders.Insert(0, picked);
        }
        if (path is { Length: > 0 })
            folder = path;
        Fill();
    }

    private void Refresh()
    {
        foreach (var (map, box, replaces) in rows)
        {
            string? file = FolderOf(map) is { } to ? MapSaving.FileIn(edits, map, to) : null;
            replaces.IsVisible = box.IsChecked == true && file is not null && !string.Equals(file, map.File, StringComparison.OrdinalIgnoreCase) && File.Exists(file);
            ThemedToolTip.Set(box, file ?? "");
            box.Opacity = box.IsChecked == true ? 1 : UntickedOpacity;
        }
        SaveButton.IsEnabled = rows.Any(row => row.Box.IsChecked == true) && rows.All(row => row.Box.IsChecked != true || FolderOf(row.Map) is not null);
    }

    private async Task Save()
    {
        (EditedMap, string)[] chosen = [.. rows.Where(row => row.Box.IsChecked == true).Select(row => (row.Map, MapSaving.FileIn(edits, row.Map, FolderOf(row.Map)!)))];
        answered = true;
        Close();
        done.TrySetResult(await MapSaving.Save(edits, chosen));
    }

    private Control Row(EditedMap map)
    {
        var box = new SquareCheckBox { Text = map.Name, IsChecked = true, Height = RowHeight, Padding = new Thickness(8, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
        var replaces = new TextBlock
        {
            Text = "Replaces a file",
            FontFamily = Ui.Theme.UiFont,
            FontSize = Ui.Theme.FontSize,
            Foreground = Ui.Theme.Warning,
            Margin = new Thickness(0, 0, 8, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };
        box.IsCheckedChanged += (_, _) => Refresh();
        rows.Add((map, box, replaces));
        return new Border
        {
            BorderBrush = Ui.Theme.BorderHard,
            BorderThickness = new Thickness(0, rows.Count > 1 ? 1 : 0, 0, 0),
            Child = new Panel { Children = { box, replaces } },
        };
    }
}
