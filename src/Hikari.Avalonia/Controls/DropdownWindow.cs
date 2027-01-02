using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace Hikari;

/// <summary>
/// A dropdown in a menu's frame that opens under a control as a window of its own, borderless and owned by the main
/// window. The app's popups are drawn inside their window, under any native child window there (the 3D viewport); this
/// one is drawn over it. It closes when another window takes the keyboard, a click lands outside it, or Escape.
/// </summary>
internal sealed class DropdownWindow : Window
{
    private readonly Control body;

    /// <param name="frame">Whether it draws a menu's frame round <paramref name="body"/>, unless that has a list's (<see cref="ChoiceFrame"/>); a menu draws its own.</param>
    private DropdownWindow(Control body, bool frame = true)
    {
        this.body = body;
        WindowDecorations = WindowDecorations.None;
        ShowInTaskbar = false;
        ShowActivated = true;
        CanResize = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        // The frame and its shadow, with room for the shadow around it, as a menu's.
        Content = frame && body is ChoiceFrame
            ? new Panel { Margin = Hikari.Theme.MenuShadowMargin, Children = { body } }
            : frame
            ? new Panel { Margin = Hikari.Theme.MenuShadowMargin, Children = { new RetroMenuFrame { ConnectionWidth = 0 }, body } }
            : new Panel { Children = { body } };
        // Not for a click in the menu beside it; which going takes this with it, unless this has the keyboard again.
        Deactivated += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (!IsVisible || Beside is { IsActive: true })
                return;
            if (Owner is DropdownWindow { IsVisible: true, IsActive: false } under && under.Beside == this)
                under.Close();
            else
                Close();
        });
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                (Beside ?? this).Close();
                e.Handled = true;
            }
            // A submenu doesn't take the keyboard: its keys come here, once the pointer or the keyboard is in it.
            else if (Beside is { Rows: { Current: not null } beside } && beside.HandleKey(e.Key) || Rows?.HandleKey(e.Key) == true)
                e.Handled = true;
        };
        Closed += (_, _) => ((Panel)Content!).Children.Remove(body);
    }

    /// <summary>
    /// The window something asked for in <paramref name="active"/> belongs to: not a dropdown, which closes as soon as what
    /// was picked in it takes the keyboard, but the one it's over. A system dialog fails when its window closes under it.
    /// </summary>
    public static Window? Lasting(Window? active)
    {
        while (active is DropdownWindow { Owner: Window under })
            active = under;
        return active;
    }

    /// <summary>
    /// Shows it over <paramref name="owner"/>, which gets the keyboard back once it closes: its window takes the
    /// keyboard while open, and the owner, active again, had nothing focused, so the viewer's keys (M, H, Delete) did
    /// nothing until something in it was clicked. What had the keyboard gets it again, unless what was picked in it gave
    /// it to something else (a field, a dialog), or another window is active by then: a menu opened in its place, which
    /// taking the keyboard back from would close.
    /// </summary>
    private void ShowOver(Window owner)
    {
        IInputElement? focused = owner.FocusManager?.GetFocusedElement();
        Closed += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (owner.IsActive && focused is Visual visual && TopLevel.GetTopLevel(visual) == owner
                && owner.FocusManager?.GetFocusedElement() is null)
                focused.Focus();
        }, Avalonia.Threading.DispatcherPriority.Input);
        Show(owner);
    }

    /// <summary>
    /// Opens a menu hanging from a menu bar's title, as the texture editor's do: its frame's open top edge one pixel up
    /// into the title, which draws the rest of the outline; none when the title isn't in a window. A window of its own,
    /// so it is drawn over the 3D viewport.
    /// </summary>
    public static DropdownWindow? OpenMenu(Control title, RetroMenu menu)
    {
        if (TopLevel.GetTopLevel(title) is not Window owner)
            return null;
        // A menu last opened in its window, as a popup there, is still that popup's child once closed, which would leave
        // it empty here: it's let go first, and its popup takes it back when it opens there again.
        if (menu.Parent is Avalonia.Controls.Primitives.Popup { IsOpen: false } popup)
            popup.Child = null;
        menu.ConnectionWidth = title.Bounds.Width;
        var dropdown = new DropdownWindow(menu, frame: false);
        Thickness margin = menu.Margin;
        double scale = owner.RenderScaling;
        PixelPoint corner = title.PointToScreen(new Point(0, title.Bounds.Height - 1));
        dropdown.Position = new PixelPoint((int)Math.Round(corner.X - margin.Left * scale), (int)Math.Round(corner.Y - margin.Top * scale));
        dropdown.ShowOver(owner);
        return dropdown;
    }

    /// <summary>
    /// Opens <paramref name="body"/> as a context menu: its corner at <paramref name="at"/> in <paramref name="anchor"/>,
    /// to its right and under it, or on the other side where it would run off the screen; none when the anchor isn't in a window.
    /// </summary>
    public static DropdownWindow? OpenAt(Control anchor, Point at, Control body)
    {
        if (TopLevel.GetTopLevel(anchor) is not Window owner)
            return null;
        PixelPoint corner = anchor.PointToScreen(at);
        var dropdown = new DropdownWindow(body);
        Thickness margin = Hikari.Theme.MenuShadowMargin;
        body.Measure(Size.Infinity);
        double scale = owner.RenderScaling;
        var size = new PixelSize((int)Math.Ceiling(body.DesiredSize.Width * scale), (int)Math.Ceiling(body.DesiredSize.Height * scale));
        var position = new PixelPoint(corner.X, corner.Y);
        if (owner.Screens.ScreenFromPoint(corner)?.WorkingArea is { } screen)
            position = new PixelPoint(Within(corner.X, size.Width, screen.X, screen.Right), Within(corner.Y, size.Height, screen.Y, screen.Bottom));
        dropdown.Position = new PixelPoint((int)Math.Round(position.X - margin.Left * scale), (int)Math.Round(position.Y - margin.Top * scale));
        dropdown.ShowOver(owner);
        return dropdown;
    }

    // Where a menu this long starts along the screen: at a place, or ending there when it doesn't fit after it, or as far
    // along as it fits when it does neither.
    internal static int Within(int at, int length, int start, int end) => at + length <= end ? at : at - length >= start ? at - length : Math.Max(start, end - length);

    // How long the pointer rests on a row before its submenu opens, and how long off it before it closes: long enough to
    // reach it across the rows between.
    private static readonly TimeSpan OpenAfter = TimeSpan.FromMilliseconds(225), CloseAfter = TimeSpan.FromMilliseconds(400);

    /// <summary>The rows it has, when it's a menu of them.</summary>
    internal MenuRows? Rows => body as MenuRows;

    /// <summary>The menu this is a submenu of, or itself: closing it closes both.</summary>
    internal DropdownWindow Whole => Owner is DropdownWindow { Rows: not null } under ? under.Whole : this;

    /// <summary>The submenu open beside this menu.</summary>
    internal DropdownWindow? Beside { get; private set; }

    /// <summary>
    /// Has a row of a menu's open a submenu beside it, as the app's menus do: at once with a click, or as the pointer rests
    /// on it; it closes as the pointer rests on another of the <paramref name="rows"/>, which can have one too.
    /// </summary>
    public static void Cascade(Control rows, MenuRowItem row, Func<Control> body)
    {
        bool open = false;
        var rest = new Avalonia.Threading.DispatcherTimer();
        rest.Tick += (_, _) => Turn(open);
        row.Triggered += () => Turn(true);
        rows.PointerMoved += (_, e) =>
        {
            bool over = new Rect(row.Bounds.Size).Contains(e.GetPosition(row));
            if (TopLevel.GetTopLevel(row) is not DropdownWindow || !row.IsEnabled || over == row.Open)
                rest.Stop();
            else if (!rest.IsEnabled || open != over)
            {
                open = over;
                rest.Stop();
                rest.Interval = over ? OpenAfter : CloseAfter;
                rest.Start();
            }
        };
        rows.PointerExited += (_, _) => rest.Stop();

        void Turn(bool on)
        {
            rest.Stop();
            if (TopLevel.GetTopLevel(row) is not DropdownWindow { IsVisible: true } menu || on == row.Open)
                return;
            menu.Beside?.Close();
            if (on)
                menu.OpenBeside(row, body());
        }
    }

    private void OpenBeside(MenuRowItem row, Control submenu)
    {
        const double Gap = RetroMenuItem.SubmenuGap;
        // The keyboard stays with this one, which would close without it.
        var dropdown = new DropdownWindow(submenu) { ShowActivated = false };
        Thickness shadow = Hikari.Theme.MenuShadowMargin, inset = Hikari.Theme.MenuInset;
        submenu.Measure(Size.Infinity);
        double scale = RenderScaling, width = submenu.DesiredSize.Width + Gap;
        PixelPoint corner = row.PointToScreen(new Point(row.Bounds.Width + inset.Right, -inset.Top));
        bool right = Screens.ScreenFromPoint(corner)?.WorkingArea is not { } screen || corner.X + width * scale <= screen.Right;
        // No shadow on the side facing this menu: there it would take the pointer from its rows.
        ((Panel)dropdown.Content!).Margin = right ? new Thickness(Gap, shadow.Top, shadow.Right, shadow.Bottom) : new Thickness(shadow.Left, shadow.Top, Gap, shadow.Bottom);
        double x = right ? corner.X : row.PointToScreen(new Point(-inset.Left, 0)).X - (width + shadow.Left) * scale;
        dropdown.Position = new PixelPoint((int)Math.Round(x), (int)Math.Round(corner.Y - shadow.Top * scale));
        Beside = dropdown;
        row.Open = true;
        dropdown.Closed += (_, _) =>
        {
            if (Beside == dropdown)
                Beside = null;
            row.Open = false;
        };
        dropdown.Show(this);
    }

    /// <summary>
    /// Opens <paramref name="body"/> above <paramref name="anchor"/>, <paramref name="gap"/> over it, its left edge on the
    /// anchor's, or its right edge with <paramref name="right"/>; none when the anchor isn't in a window. For a footer.
    /// </summary>
    public static DropdownWindow? OpenAbove(Control anchor, Control body, double gap, bool right = false)
    {
        if (TopLevel.GetTopLevel(anchor) is not Window owner)
            return null;
        PixelPoint corner = anchor.PointToScreen(new Point(right ? anchor.Bounds.Width : 0, 0));
        var dropdown = new DropdownWindow(body);
        Thickness margin = Hikari.Theme.MenuShadowMargin;
        body.Measure(Size.Infinity);
        double scale = owner.RenderScaling;
        double x = right ? corner.X - (body.DesiredSize.Width + margin.Left) * scale : corner.X - margin.Left * scale;
        double y = corner.Y - (gap + body.DesiredSize.Height + margin.Top) * scale;
        dropdown.Position = new PixelPoint((int)Math.Round(x), (int)Math.Round(y));
        dropdown.ShowOver(owner);
        return dropdown;
    }

    /// <summary>
    /// Opens <paramref name="body"/> under <paramref name="anchor"/>, its right edge on the anchor's, or its left edge with
    /// <paramref name="left"/>, <paramref name="gap"/> below it, or above it where the screen ends sooner; none when the anchor isn't in a window.
    /// It stays against the anchor as <paramref name="body"/> grows, on the side with room for it at its <paramref name="tallest"/>.
    /// </summary>
    public static DropdownWindow? OpenUnder(Control anchor, Control body, double gap, bool left = false, double tallest = 0)
    {
        if (TopLevel.GetTopLevel(anchor) is not Window owner)
            return null;
        PixelPoint corner = anchor.PointToScreen(new Point(anchor.Bounds.Width, anchor.Bounds.Height));
        var dropdown = new DropdownWindow(body);
        // Placed before it shows, from the size its content asks for, so it never appears elsewhere first.
        Thickness margin = Hikari.Theme.MenuShadowMargin;
        body.Measure(Size.Infinity);
        double scale = owner.RenderScaling;
        double width = body.DesiredSize.Width + margin.Left + margin.Right, tall = body.DesiredSize.Height;
        double most = Math.Max(tall, tallest);
        double top = corner.Y + gap * scale;
        double Above(double height) => corner.Y - (anchor.Bounds.Height + gap + height) * scale;
        if (owner.Screens.ScreenFromPoint(corner)?.WorkingArea is { } screen && top + most * scale > screen.Bottom && Above(most) >= screen.Y)
        {
            top = Above(tall);
            body.SizeChanged += (_, e) => dropdown.Position = dropdown.Position.WithY((int)Math.Round(Above(e.NewSize.Height + body.Margin.Top + body.Margin.Bottom) - margin.Top * scale));
        }
        double x = left ? corner.X - (anchor.Bounds.Width + margin.Left) * scale : corner.X - (width - margin.Right) * scale;
        dropdown.Position = new PixelPoint((int)Math.Round(x), (int)Math.Round(top - margin.Top * scale));
        dropdown.ShowOver(owner);
        return dropdown;
    }
}
