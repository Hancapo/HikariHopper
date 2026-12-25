using System.ComponentModel;
using Avalonia.Automation;
using Avalonia.Controls;
using HikariHopper.ViewModels;
using HikariHopper.Views.Controls;
using PathSegment = HikariHopper.ViewModels.PathSegment;

namespace HikariHopper.Views;

/// <summary>
/// The toolbar of a tab that shows a file: back to its folder, the file's path, and, for a texture dictionary, the
/// preview's tools (<see cref="ToolsHost"/>). Its DataContext is the tab.
/// </summary>
public partial class FileTabBar : UserControl
{
    private ExplorerViewModel? tab;

    public FileTabBar()
    {
        InitializeComponent();
        BackButton.Click += (_, _) => tab?.GoBack();
        UpButton.Click += (_, _) => tab?.GoUp();
        ThemedToolTip.Set(BackButton, "Back to the folder · Esc");
        ThemedToolTip.Set(UpButton, "Open the folder · Backspace");
        PointerClick.Attach(RootSegment, _ => tab?.ShowFolder(tab.FolderAddress(0)));
    }

    /// <summary>Whether what is typed goes into the file, Backspace with it: a text's.</summary>
    internal bool TypesText
    {
        set => ThemedToolTip.Set(UpButton, value ? "Open the folder" : "Open the folder · Backspace");
    }

    /// <summary>Where the preview's tools go.</summary>
    internal ContentControl ToolsHost => Tools;

    /// <summary>The path's segments as shown, the file last.</summary>
    internal IReadOnlyList<NavigationSegment> PathSegments =>
        [.. Segments.Children.Skip(1).OfType<DockPanel>().Select(row => row.Children.OfType<NavigationSegment>().Single())];

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (tab is not null)
            tab.PropertyChanged -= OnTabChanged;
        tab = DataContext as ExplorerViewModel;
        if (tab is not null)
            tab.PropertyChanged += OnTabChanged;
        Refresh();
    }

    private void OnTabChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ExplorerViewModel.FilePath) or nameof(ExplorerViewModel.NavigationPathSegments)
            or nameof(ExplorerViewModel.RootTitle))
            Refresh();
    }

    private void Refresh()
    {
        Segments.Children.Clear();
        if (tab is null)
            return;
        RootSegment.SetHome(Ui.Theme.TextDim, tab.RootTitle, named: false);
        // Saved as another file somewhere else, it is in no folder the tab can show: its path is said whole.
        bool elsewhere = tab.FilePath.Length > 0 && !tab.FileInFolder;
        RootSegment.IsVisible = !elsewhere;
        IReadOnlyList<PathSegment> folders = elsewhere ? [] : tab.NavigationPathSegments;
        var overflow = new NavigationSegment();
        overflow.Set("…", false, Ui.Theme.TextDim);
        AutomationProperties.SetName(overflow, "Earlier folders");
        PointerClick.Attach(overflow, _ => OpenOverflow(overflow));
        Segments.Children.Add(NavigationBar.Row(overflow));
        for (int index = 0; index < folders.Count; index++)
        {
            int depth = index + 1;
            var segment = new NavigationSegment();
            segment.Set(folders[index].Label, folders[index].Archive, folders[index].Archive ? Ui.Theme.Accent : Ui.Theme.TextDim);
            PointerClick.Attach(segment, _ => tab?.ShowFolder(tab.FolderAddress(depth)));
            Segments.Children.Add(NavigationBar.Row(segment));
        }
        var file = new NavigationSegment();
        file.Set(elsewhere ? tab.FilePath : tab.TabTitle, false, Ui.Theme.Text);
        ThemedToolTip.Set(file, tab.FilePath);
        Segments.Children.Add(NavigationBar.Row(file));
    }

    private void OpenOverflow(Control anchor)
    {
        if (tab is not { } model || Segments.HiddenCount == 0)
            return;
        var menu = new RetroMenu();
        foreach ((PathSegment part, int index) in model.NavigationPathSegments.Take(Segments.HiddenCount).Select((part, index) => (part, index)))
        {
            var item = new RetroMenuItem { Text = part.Label, IconName = part.Archive ? "package" : "folder" };
            item.Triggered += (_, _) => model.ShowFolder(model.FolderAddress(index + 1));
            menu.Items.Add(item);
        }
        menu.OpenUnder(anchor, 4);
    }
}
