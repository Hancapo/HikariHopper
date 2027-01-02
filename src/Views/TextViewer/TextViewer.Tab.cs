using Avalonia;
using Hikari;
using Avalonia.Controls;
using HikariHopper.ViewModels;

namespace HikariHopper.Views;

// The viewer as a part of a text file's own tab (TextPage): its toolbar and the text, its status along the window's base,
// and the window's File and Edit menus instead of its own.
public partial class TextViewer
{
    private readonly ExplorerViewModel? fileTab;

    /// <summary>Whether it is a part of the file's own tab, rather than a modal.</summary>
    public bool InTab => fileTab is not null;

    /// <param name="before">The text the tab showed before: this one wraps its lines and is as large as it was.</param>
    internal TextViewer(TextFile file, ExplorerViewModel fileTab, TextViewer? before = null) : this(file)
    {
        this.fileTab = fileTab;
        Card.CornerRadius = Hikari.Theme.PanelCorner;
        Card.BoxShadow = default;
        CardClip.Radius = Hikari.Theme.PanelRadius;
        Header.IsVisible = MenuHolder.IsVisible = CardOutline.IsVisible = false;
        FooterEdge.IsVisible = FooterSeam.IsVisible = false;
        FilesWell.IsVisible = true;
        Footer.Height = Hikari.Theme.ExplorerStatusHeight;
        Footer.Background = null;
        FooterRow.Margin = default;
        if (before is null)
            return;
        SetWrap(before.Lines.Wrap);
        SetZoom(before.zoomStep);
    }

    /// <summary>Where the tab's button that shows the folder's files goes.</summary>
    internal ToolWell FilesHost => FilesWell;

    /// <summary>The status bar, for the page to have along the window's base.</summary>
    internal Control DetachFooter()
    {
        (Footer.Parent as Panel)?.Children.Remove(Footer);
        return Footer;
    }

    /// <summary>Says something of the tab's in the status line.</summary>
    internal void Say(string message) => ShowStatus(message);

    /// <summary>Lets the text go: another has the tab, or it closes. Changes not saved were asked about by now.</summary>
    internal void Discard()
    {
        if (closed)
            return;
        closed = true;
        findAgain.Stop();
        Closed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>A key pressed anywhere on the tab, as if the text had the focus.</summary>
    internal void RunKey(Avalonia.Input.KeyEventArgs e) => OnShortcut(this, e);

    // Escape clears the find first; then it closes the viewer, or from its own tab goes back to the folder and leaves the
    // file open.
    internal void Escape()
    {
        if (UnsavedDialog is not null)
            return;
        if (!string.IsNullOrEmpty(FindField.Text) || FindField.IsKeyboardFocusWithin)
        {
            FindField.Text = "";
            FocusBody();
        }
        else if (fileTab is not null)
            fileTab.ShowFolder();
        else
            Close();
    }
}
