using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using HikariHopper.ViewModels;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

/// <summary>
/// One of a model's textures shown large, in the place of its 3D view: the texture editor's preview, its channels, zoom
/// and mipmaps, and a switch back to the model.
/// </summary>
internal sealed class TextureStage : UserControl
{
    private readonly TexturePreview preview = new();

    public TextureStage(TextureViewerViewModel textures)
    {
        Focusable = true;
        FocusAdorner = null;
        Background = Ui.Theme.AppBg;
        DataContext = textures;
        Switch.Height = Ui.Theme.ToolbarControlHeight;
        Switch.Margin = new Thickness(8, 0, 12, 0);
        Switch.Sides.Add(new SwitchSide { Icon = "models", Text = "Model", Label = "Model", ToolTip = "Back to the model  (Esc)", Width = 78 });
        Switch.Sides.Add(new SwitchSide { Icon = "image", Text = "Texture", Label = "Texture", Width = 86 });
        Switch.SelectedIndex = 1;
        Switch.SideRequested += (_, side) =>
        {
            if (side == 0)
                ModelRequested?.Invoke();
        };
        TexturePreviewToolbar tools = preview.DetachToolbar();
        tools.Margin = new Thickness(0, 0, 8, 0);
        DockPanel.SetDock(Switch, Dock.Left);
        var bar = new Border
        {
            Height = Ui.Theme.TextureToolbarHeight, Background = Ui.Theme.ChromeBg, BorderBrush = Ui.Theme.BorderHard, BorderThickness = new Thickness(0, 0, 0, 1),
            Child = new DockPanel { Children = { Switch, tools } },
        };
        DockPanel.SetDock(bar, Dock.Top);
        Content = new DockPanel { Children = { bar, preview } };
    }

    /// <summary>Asks for the model again.</summary>
    public event Action? ModelRequested;

    internal SegmentedSwitch Switch { get; } = new() { VerticalAlignment = VerticalAlignment.Center };

    /// <summary>A key pressed while it shows: true when it is the picture's.</summary>
    internal bool HandleKey(Key key, KeyModifiers keys)
    {
        switch (key, keys)
        {
            case (Key.F, KeyModifiers.None):
                preview.FitTexture();
                return true;
            case (Key.D1 or Key.NumPad1, KeyModifiers.None):
                preview.ShowActualSize();
                return true;
        }
        return false;
    }
}
