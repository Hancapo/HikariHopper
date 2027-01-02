using Avalonia.Controls;
using Avalonia.Layout;
using HikariHopper.Core;
using HikariHopper.ViewModels;

namespace HikariHopper.Views;

// The viewer as a part of a model's own tab (ModelPage): its parts beside the page's view, its footer along the window's
// base, and its commands in the window's File and Edit menus.
public partial class ModelViewer
{
    private const string PartsKey = "models/parts";
    private const string DetailsKey = "models/details";

    private readonly ExplorerViewModel? fileTab;

    // Whether the details show beside a model, on every tab.
    private static bool PartsWanted
    {
        get => AppSettings.GetInt(PartsKey, 1) != 0;
        set => AppSettings.SetInt(PartsKey, value ? 1 : 0);
    }

    // What they show of a model that has it, in place of its parts.
    private static DetailsTab DetailsWanted
    {
        get => AppSettings.GetInt(DetailsKey, 0) is var tab && Enum.IsDefined((DetailsTab)tab) ? (DetailsTab)tab : DetailsTab.Parts;
        set => AppSettings.SetInt(DetailsKey, (int)value);
    }

    // The tab's keys, in the footer.
    private void ShowHints()
    {
        foreach ((string key, string action) in new[] { ("Esc", "Folder"), ("PgUp PgDn", side is null ? "Other models" : "Other files") })
        {
            var hint = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
            hint.Children.Add(new TextBlock { Text = key, FontFamily = Hikari.Theme.MonoFont, FontSize = Hikari.Theme.NoteFontSize, Foreground = Hikari.Theme.TextRow });
            var says = new TextBlock { Text = action, FontFamily = Hikari.Theme.MonoFont, FontSize = Hikari.Theme.NoteFontSize, Foreground = Hikari.Theme.TextFaint };
            hint.Children.Add(says);
            if (key == "Esc")
                TextureLargeChanged += () => says.Text = TextureLarge ? "Model" : action;
            Hints.Children.Add(hint);
        }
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
        StatusText.Foreground = Hikari.Theme.TextFaint;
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
        Textures.CloseDocument();
        Textures.Shutdown();
        Viewport.PropertyChanged -= OnViewportChanged;
        partsTab.Close();
        toolStrip.Close();
        gizmo.Close();
        Playback.Close();
        playback.Close();
        shaderCard.Close();
    }
}
