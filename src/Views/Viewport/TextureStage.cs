using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using HikariHopper.ViewModels;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

/// <summary>
/// One of a model's textures shown large, in the place of its 3D view: the texture editor's preview, its channels, zoom
/// and mipmaps, and a button that closes it.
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
        CloseButton.Click += (_, _) => CloseRequested?.Invoke();
        ThemedToolTip.Set(CloseButton, "Close  (Esc)");
        AutomationProperties.SetName(CloseButton, "Close");
        TexturePreviewToolbar tools = preview.DetachToolbar();
        tools.Margin = new Thickness(0, 0, 8, 0);
        DockPanel.SetDock(CloseButton, Dock.Left);
        var bar = new Border
        {
            Height = Ui.Theme.TextureToolbarHeight, Background = Ui.Theme.ChromeBg,
            Child = new DockPanel { Children = { CloseButton, tools } },
        };
        DockPanel.SetDock(bar, Dock.Top);
        Content = new DockPanel { Children = { bar, preview } };
    }

    /// <summary>Asks to be closed: for the model again.</summary>
    public event Action? CloseRequested;

    internal ChromeToolButton CloseButton { get; } = new()
    {
        Width = 28, Height = 28, Margin = new Thickness(8, 0, 0, 0), Bordered = false, CornerRadius = Ui.Theme.ControlCorner, Focusable = false,
        IconKind = "close", IconSize = 15, IconThickness = 1.7, VerticalAlignment = VerticalAlignment.Center,
    };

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
