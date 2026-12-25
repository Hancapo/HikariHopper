using Avalonia.Controls;
using Avalonia.Layout;
using HikariHopper.Core;
using HikariHopper.ViewModels;

namespace HikariHopper.Views;

// The viewer as a part of a model's own tab (ModelPage): its parts beside the page's view, its footer along the window's
// base, and the window's File and Edit menus instead of its own.
public partial class ModelViewer
{
    private const string PartsKey = "models/parts";

    private readonly ExplorerViewModel? fileTab;

    /// <summary>Whether it is a part of the model's own tab, rather than a modal.</summary>
    public bool InTab => fileTab is not null;

    // Whether the parts show beside a model, on every tab.
    private static bool PartsWanted
    {
        get => AppSettings.GetInt(PartsKey, 1) != 0;
        set => AppSettings.SetInt(PartsKey, value ? 1 : 0);
    }

    private void ShowInTab()
    {
        Sheet.CornerRadius = default;
        Sheet.BoxShadow = default;
        SheetClip.Radius = 0;
        Header.IsVisible = SheetOutline.IsVisible = FooterEdge.IsVisible = false;
        Footer.Height = Ui.Theme.ExplorerStatusHeight;
        Footer.Background = null;
        FooterRow.Margin = new Avalonia.Thickness(8, 0);
        foreach ((string key, string action) in new[] { ("Esc", "Folder"), ("PgUp PgDn", "Other models") })
        {
            var hint = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
            hint.Children.Add(new TextBlock { Text = key, FontFamily = Ui.Theme.MonoFont, FontSize = 11, Foreground = Ui.Theme.TextRow });
            hint.Children.Add(new TextBlock { Text = action, FontFamily = Ui.Theme.MonoFont, FontSize = 11, Foreground = Ui.Theme.TextFaint });
            Hints.Children.Add(hint);
        }
        Hints.IsVisible = true;
    }

    /// <summary>The footer, for the page to have along the window's base.</summary>
    internal Control DetachFooter()
    {
        (Footer.Parent as Panel)?.Children.Remove(Footer);
        return Footer;
    }

    /// <summary>Says something of the tab's in the status line.</summary>
    internal void Say(string message)
    {
        StatusText.Foreground = Ui.Theme.TextFaint;
        StatusText.Text = message;
    }

    /// <summary>Lets the model go: another has the view, or its tab closes. Changes not saved were asked about by now.</summary>
    internal void Discard()
    {
        if (closed)
            return;
        closed = true;
        timeDropdown?.Close();
        levelsDropdown?.Close();
        paintDropdown?.Close();
        Viewport.PropertyChanged -= OnViewportChanged;
        partsTab.Close();
        toolStrip.Close();
        gizmo.Close();
        shaderCard.Close();
        Closed?.Invoke(this, EventArgs.Empty);
    }
}
