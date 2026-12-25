using System.ComponentModel;
using Avalonia.Controls;
using HikariHopper.ViewModels;

namespace HikariHopper.Views;

/// <summary>
/// The list of a folder's files at the left of a file's own tab, slid shut and open. Whether it shows, and how wide it is,
/// is one choice for every tab.
/// </summary>
internal sealed class FolderListSide
{
    private static double width = FolderPanel.PreferredWidth;

    private readonly ExplorerViewModel tab;
    private readonly FolderFileList list;
    private readonly SidePanelSlide slide;

    /// <param name="moved">Told how much of the list shows, from 0 to 1: for the button that brings it back.</param>
    public FolderListSide(ExplorerViewModel tab, Grid split, Control frame, FolderFileList list, Control handle, Action<double> moved)
    {
        this.tab = tab;
        this.list = list;
        list.DataContext = tab;
        slide = new SidePanelSlide(split, frame, list, handle, FolderPanel.MinimumWidth) { Moved = moved };
        tab.PropertyChanged += OnTabChanged;
        Refresh(animate: false);
    }

    /// <summary>The list, while it is shown.</summary>
    public FolderFileList? List => slide.Shown ? list : null;

    /// <summary>The tab is shown: the list as another tab's left it meanwhile.</summary>
    public void Enter() => Refresh(animate: false);

    /// <summary>The tab is left: the others take the list's width from here.</summary>
    public void Leave() => KeepWidth();

    private void OnTabChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ExplorerViewModel.FoldersVisible))
            Refresh(animate: true);
    }

    private void Refresh(bool animate)
    {
        slide.Show(tab.FoldersVisible, animate, animate ? null : width);
        KeepWidth();
    }

    private void KeepWidth()
    {
        slide.KeepWidth();
        width = slide.Width;
    }
}
