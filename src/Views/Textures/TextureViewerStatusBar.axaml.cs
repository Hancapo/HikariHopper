using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using HikariHopper.ViewModels;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

/// <summary>
/// The texture window's status bar (port of <c>TextureViewerStatusBar.qml</c>). The middle cell
/// shows the view model's status only while an operation runs or after an error, in the error
/// colour when there is one.
/// </summary>
public partial class TextureViewerStatusBar : UserControl
{
    private TextureViewerViewModel? viewModel;
    private ExplorerViewModel? tab;

    public TextureViewerStatusBar()
    {
        InitializeComponent();
        ResetSort.Click += (_, _) => viewModel?.SortTextures(TextureSort.Dictionary);
        ThemedToolTip.Set(ResetSort, "Restore dictionary order");
        // statusHintInset, then the row's 14px spacing before the trailing statusHintInset spacer.
        Hints.Margin = new Thickness(Ui.Theme.StatusHintInset, 0, 14 + Ui.Theme.StatusHintInset, 0);
    }

    /// <summary>As the explorer's status bar, for a dictionary's own tab: the game, the count, and the tab's messages and keys.</summary>
    internal void ShowInTab(ExplorerViewModel fileTab)
    {
        tab = fileTab;
        Height = Ui.Theme.ExplorerStatusHeight;
        Background = null;
        Edge.IsVisible = CountSeam.IsVisible = HintSeam.IsVisible = false;
        ResultCount.MinWidth = 0;
        ResultCount.FontSize = EditionText.FontSize = StatusText.FontSize = 11;
        Hints.Children.Clear();
        foreach ((string key, string action) in new[] { ("Esc", "Folder"), ("PgUp PgDn", "Other files") })
        {
            var hint = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 5 };
            hint.Children.Add(new TextBlock { Text = key, Classes = { "key" }, FontSize = 11 });
            hint.Children.Add(new TextBlock { Text = action, Classes = { "label" }, FontSize = 11 });
            Hints.Children.Add(hint);
        }
        tab.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ExplorerViewModel.Status) or nameof(ExplorerViewModel.GameEdition))
                Refresh();
        };
        Refresh();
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
        string edition = tab?.GameEdition ?? "";
        Edition.IsVisible = edition.Length > 0;
        EditionText.Text = edition;
        EditionMark.Edition = tab?.GameEditionId ?? "";
        StatusText.Text = showStatus ? viewModel.Status
            : tab is not null && StatusBar.StatusWorthShowing(tab.Status, edition) ? tab.Status : "";
        StatusText.Foreground = viewModel.Error.Length == 0 ? Ui.Theme.TextFaint : Ui.Theme.Error;
    }
}
