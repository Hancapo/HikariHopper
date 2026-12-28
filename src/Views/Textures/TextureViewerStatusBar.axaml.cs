using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using HikariHopper.ViewModels;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

/// <summary>
/// The status bar of a texture dictionary's tab: the game, the count, the tab's messages and keys. While an operation runs
/// or after an error its middle says so instead, in the error colour when there is one.
/// </summary>
public partial class TextureViewerStatusBar : UserControl
{
    private TextureViewerViewModel? viewModel;

    public TextureViewerStatusBar()
    {
        InitializeComponent();
        ResetSort.Click += (_, _) => viewModel?.SortTextures(TextureSort.Dictionary);
        ThemedToolTip.Set(ResetSort, "Restore dictionary order");
        // statusHintInset, then the row's 14px spacing before the trailing statusHintInset spacer.
        Hints.Margin = new Thickness(Ui.Theme.StatusHintInset, 0, 14 + Ui.Theme.StatusHintInset, 0);
    }

    /// <summary>The tab whose game and messages it shows.</summary>
    internal ExplorerViewModel? Tab
    {
        get;
        set
        {
            field = value;
            value?.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(ExplorerViewModel.Status) or nameof(ExplorerViewModel.GameEdition))
                    Refresh();
            };
            Refresh();
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (viewModel is not null)
            viewModel.PropertyChanged -= ViewModelChanged;
        viewModel = DataContext as TextureViewerViewModel;
        if (viewModel is not null)
            viewModel.PropertyChanged += ViewModelChanged;
        Refresh();
    }

    private void ViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TextureViewerViewModel.Status) or nameof(TextureViewerViewModel.Error)
            or nameof(TextureViewerViewModel.OperationBusy) or nameof(TextureViewerViewModel.TextureCount)
            or nameof(TextureViewerViewModel.VisibleTextures))
            Refresh();
    }

    private void Refresh()
    {
        if (viewModel is null)
        {
            ResultCount.Text = "";
            SortStatus.IsVisible = false;
            StatusText.Text = "";
            return;
        }
        int total = viewModel.TextureCount;
        ResultCount.Text = viewModel.ReadingAlpha ? "Checking alpha…"
            : viewModel.Filtering ? $"{viewModel.VisibleTextures.Count} of {total} textures"
            : total == 1 ? "1 texture" : $"{total} textures";
        bool showStatus = viewModel.OperationBusy || viewModel.Error.Length > 0;
        SortStatus.IsVisible = !showStatus && viewModel.SortBy != TextureSort.Dictionary;
        if (SortStatus.IsVisible)
        {
            string label = viewModel.SortBy == TextureSort.FileSize ? "File size" : viewModel.SortBy.ToString();
            SortLabel.Text = $"{label} {(viewModel.SortDescending ? "↓" : "↑")} · Reset";
        }
        string edition = Tab?.GameEdition ?? "";
        Edition.IsVisible = edition.Length > 0;
        EditionText.Text = edition;
        EditionMark.Edition = Tab?.GameEditionId ?? "";
        StatusText.Text = showStatus ? viewModel.Status
            : Tab is not null && StatusBar.StatusWorthShowing(Tab.Status, edition) ? Tab.Status : "";
        StatusText.Foreground = viewModel.Error.Length == 0 ? Ui.Theme.TextFaint : Ui.Theme.Error;
    }
}
