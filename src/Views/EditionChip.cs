using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using HikariHopper.ViewModels;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

/// <summary>The game a file's tab is of, at the left of the window's base, as the explorer's status bar shows it.</summary>
internal sealed class EditionChip : Border
{
    private readonly EditionMark mark = new() { Width = 12, Height = 12, VerticalAlignment = VerticalAlignment.Center };

    private readonly TextBlock name = new()
    {
        FontFamily = Ui.Theme.MonoFont, FontSize = 11, Foreground = Ui.Theme.TextRow, VerticalAlignment = VerticalAlignment.Center,
    };

    private ExplorerViewModel? tab;

    public EditionChip()
    {
        Height = 22;
        Margin = new Thickness(8, 0, 0, 0);
        Padding = new Thickness(8, 0);
        VerticalAlignment = VerticalAlignment.Center;
        Background = Ui.Theme.InsetBg;
        CornerRadius = Ui.Theme.ControlCorner;
        Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Children = { mark, name } };
    }

    /// <summary>The tab whose game it shows; none lets go of it.</summary>
    public ExplorerViewModel? Tab
    {
        get => tab;
        set
        {
            if (tab is not null)
                tab.PropertyChanged -= OnTabChanged;
            tab = value;
            if (tab is not null)
                tab.PropertyChanged += OnTabChanged;
            Refresh();
        }
    }

    private void OnTabChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ExplorerViewModel.GameEdition) or nameof(ExplorerViewModel.GameEditionId))
            Refresh();
    }

    private void Refresh()
    {
        IsVisible = tab?.GameEdition.Length > 0;
        name.Text = tab?.GameEdition ?? "";
        mark.Edition = tab?.GameEditionId ?? "";
    }
}
