using System.ComponentModel;
using Avalonia.Controls;
using HikariHopper.ViewModels;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

/// <summary>
/// The list of a folder's files at the left of a file's own tab, slid shut and open by a button beside it, which is always
/// there. Whether it shows, and how wide it is, is one choice for every tab.
/// </summary>
internal sealed class FolderListSide
{
    private static double width = FolderPanel.PreferredWidth;

    private readonly ExplorerViewModel tab;
    private readonly FolderFileList list;
    private readonly SidePanelSlide slide;
    private readonly Button button;

    /// <param name="button">Shows and hides the list; raised while it shows.</param>
    public FolderListSide(ExplorerViewModel tab, Grid split, Control frame, FolderFileList list, Control handle, Button button)
    {
        this.button = button;
        button.Click += (_, _) => tab.SetFoldersVisible(!tab.FoldersVisible);
        this.tab = tab;
        this.list = list;
        list.DataContext = tab;
        slide = new SidePanelSlide(split, frame, list, handle, FolderPanel.MinimumWidth);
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
        bool shown = tab.FoldersVisible;
        string says = shown ? "Hide the folder’s files" : "Show the folder’s files";
        if (button is ViewportPanelTab panelTab)
            panelTab.IsChecked = shown;
        else if (button is ChromeToolButton chrome)
            chrome.Sunken = shown;
        ThemedToolTip.Set(button, says);
        Avalonia.Automation.AutomationProperties.SetName(button, says);
        slide.Show(shown, animate, animate ? null : width);
        KeepWidth();
    }

    private void KeepWidth()
    {
        slide.KeepWidth();
        width = slide.Width;
    }
}
