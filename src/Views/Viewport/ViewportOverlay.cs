using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace HikariHopper.Views;

/// <summary>
/// Controls drawn over the 3D viewport, as Blender draws its toolbar over its view: at a place on its left edge, at a
/// height or centred on it, or a distance up from its foot. The viewport is a native window that covers anything drawn in the main window, so they are
/// a window of their own: borderless, transparent, owned by the main window and kept over the viewport as it moves,
/// resizes and hides. It never takes activation, so the keyboard stays with the viewer, and the pointer goes through
/// its empty parts to the viewport.
/// </summary>
internal sealed class ViewportOverlay
{
    private const int WmNcHitTest = 0x0084;
    private const nint HtTransparent = -1;
    private const int WmSetFocus = 0x0007;
    private const int WmLeftDown = 0x0201;
    private const int WmLeftUp = 0x0202;
    private const uint WsExNoActivate = 0x08000000;
    private const uint WsExToolWindow = 0x00000080;

    private readonly Control viewport;
    private readonly Control content;
    // Where it goes: this far in from the viewport's left edge, or from its right, or centred across it; and this far
    // down from its top, or centred on its height.
    private double? left;
    private readonly double? right;
    private double? top;
    private double? bottom;
    private Window? window;
    private Window? owner;
    private bool wanted;

    public ViewportOverlay(Control viewport, Control content, double? left = 0, double? top = null, double? right = null, double? bottom = null)
    {
        this.viewport = viewport;
        this.content = content;
        // Windows keeps a window at least about 39 px tall, more than the overlay row is: the content keeps its own
        // size at the window's top left, and the rest of the window stays transparent, so nothing stretches into it.
        content.HorizontalAlignment = HorizontalAlignment.Left;
        content.VerticalAlignment = VerticalAlignment.Top;
        this.left = right is null ? left : null;
        this.right = right;
        this.top = bottom is null ? top : null;
        this.bottom = bottom;
        viewport.PropertyChanged += OnViewportChanged;
        viewport.AttachedToVisualTree += OnViewportMoved;
        viewport.DetachedFromVisualTree += OnViewportMoved;
        viewport.LayoutUpdated += OnLayoutUpdated;
        // Its own size, as what's in it shows and hides, keeps it centred.
        content.PropertyChanged += (_, e) =>
        {
            if (e.Property == Visual.BoundsProperty)
                Place();
        };
    }

    private void OnViewportChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Visual.BoundsProperty || e.Property == Visual.IsVisibleProperty)
            Place();
    }

    // Where the viewport's corner was as it was last placed. Laid out for the first time, the viewport says its size before
    // what it is in has its place; and what it is in can move without it changing.
    private PixelPoint corner;

    private void OnLayoutUpdated(object? sender, EventArgs e)
    {
        if (wanted && viewport.IsAttachedToVisualTree() && (window?.IsVisible != true || viewport.PointToScreen(default) != corner))
            Place();
    }

    private void OnViewportMoved(object? sender, VisualTreeAttachmentEventArgs e) => Place();

    /// <summary>
    /// Takes the place of <paramref name="before"/>, the same controls of the viewer whose viewport this one has now, in
    /// its window: nothing closes and opens again where the pointer is. The other is closed.
    /// </summary>
    public void Replace(ViewportOverlay before)
    {
        if (before.window is { } shared)
        {
            before.window = null;
            before.LeaveOwner();
            shared.Tag = this;
            shared.Content = content;
            window = shared;
            if (shared.IsVisible && shared.Owner is Window main)
            {
                owner = main;
                main.PositionChanged += OwnerMoved;
            }
        }
        wanted = before.wanted;
        before.Close();
        Place();
    }

    private void LeaveOwner()
    {
        if (owner is not null)
            owner.PositionChanged -= OwnerMoved;
        owner = null;
    }

    /// <summary>Moves it to this far in from the viewport's left and down from its top, as a row it points at moves.</summary>
    public void MoveTo(double fromLeft, double fromTop)
    {
        if (left == fromLeft && top == fromTop)
            return;
        left = fromLeft;
        top = fromTop;
        Place();
    }

    /// <summary>Moves it to this far up from the viewport's foot, for one set from there, as what's under it shows and hides.</summary>
    public void MoveFromFoot(double fromBottom)
    {
        if (bottom == fromBottom)
            return;
        bottom = fromBottom;
        Place();
    }

    /// <summary>How far in from the viewport's left it is put; none when it's centred or set from the right.</summary>
    public double? Left => left;

    /// <summary>How far down from the viewport's top it is put; none when it's centred on its height or set from its foot.</summary>
    public double? Top => top;

    /// <summary>Its window, once it has been shown.</summary>
    public Window? Window => window;

    /// <summary>Whether it's shown now: wanted, over a viewport that is.</summary>
    public bool IsShown => window?.IsVisible == true;

    /// <summary>A tab at the foot of the view to clear when this strip won't fit beside it.</summary>
    public ViewportOverlay? BottomLeftTab { get; init; }

    /// <summary>
    /// Whether nothing in it is typed in: a click on it gives its window the keyboard, activated or not, and it goes
    /// straight back to the 3D view, whose keys would do nothing until it was clicked.
    /// </summary>
    public bool LeavesKeyboard { get; set; }

    /// <summary>Whether it should show, while the viewport does.</summary>
    public bool IsWanted
    {
        get => wanted;
        set
        {
            wanted = value;
            Place();
        }
    }

    /// <summary>Shows it over the viewport's left edge, where it goes, or hides it with the viewport.</summary>
    public void Place()
    {
        // Not while its page is being put in the window, before the viewport itself is in it: it is placed as that is.
        Window? main = viewport.IsAttachedToVisualTree() && viewport.IsEffectivelyVisible ? TopLevel.GetTopLevel(viewport) as Window : null;
        if (!wanted || main is not { IsVisible: true } || viewport.Bounds.Height <= 0)
        {
            Hide();
            return;
        }
        if (owner is not null && owner != main)
            Hide();
        owner = main;
        window ??= Create();
        content.Measure(Size.Infinity);
        double height = Math.Max(content.DesiredSize.Height, content.Bounds.Height);
        double width = Math.Max(content.DesiredSize.Width, content.Bounds.Width);
        double x = right is { } fromRight ? viewport.Bounds.Width - width - fromRight : left ?? Math.Round((viewport.Bounds.Width - width) / 2);
        double y = bottom is { } fromBottom ? viewport.Bounds.Height - height - fromBottom : top ?? Math.Round((viewport.Bounds.Height - height) / 2);
        if (BottomLeftTab is { IsWanted: true } tab && x < tab.content.DesiredSize.Width + Hikari.Theme.ToolStripInset)
            y -= tab.content.DesiredSize.Height;
        corner = viewport.PointToScreen(default);
        window.Position = viewport.PointToScreen(new Point(x, y));
        if (!window.IsVisible)
        {
            window.Show(main);
            main.PositionChanged += OwnerMoved;
        }
    }

    /// <summary>Hides it; it shows again, where the viewport then is, on the next <see cref="Place"/>.</summary>
    public void Hide()
    {
        LeaveOwner();
        if (window?.IsVisible == true)
            window.Hide();
    }

    /// <summary>Closes it for good, with the viewer.</summary>
    public void Close()
    {
        wanted = false;
        viewport.PropertyChanged -= OnViewportChanged;
        viewport.AttachedToVisualTree -= OnViewportMoved;
        viewport.DetachedFromVisualTree -= OnViewportMoved;
        viewport.LayoutUpdated -= OnLayoutUpdated;
        Hide();
        window?.Close();
        window = null;
    }

    /// <summary>
    /// Takes the keyboard into its window, for a field in it opened for typing: it isn't activated by a click, so it is
    /// asked to be.
    /// </summary>
    public void TakeKeyboard() => window?.Activate();

    /// <summary>Gives the keyboard back to the main window, once typing in it ends.</summary>
    public void ReturnKeyboard()
    {
        if (window?.IsActive == true)
            owner?.Activate();
    }

    private void OwnerMoved(object? sender, PixelPointEventArgs e) => Place();

    private Window Create()
    {
        var created = new Window
        {
            WindowDecorations = WindowDecorations.None,
            ShowInTaskbar = false,
            ShowActivated = false,
            CanResize = false,
            SizeToContent = SizeToContent.WidthAndHeight,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Background = Brushes.Transparent,
            TransparencyLevelHint = [WindowTransparencyLevel.Transparent],
            Content = content,
            // Whose it is: another viewer's takes it over (Replace).
            Tag = this,
        };
        if (OperatingSystem.IsWindows())
        {
            // Never activated, even when clicked, and not in Alt+Tab.
            Win32Properties.AddWindowStylesCallback(created, (style, exStyle) => (style, exStyle | WsExNoActivate | WsExToolWindow));
            // Where nothing of it is, the pointer goes through to the viewport, which is the window under it on this
            // thread.
            bool pressed = false;
            Win32Properties.AddWndProcHookCallback(created, (nint hwnd, uint message, nint wParam, nint lParam, ref bool handled) =>
            {
                if (message is WmLeftDown or WmLeftUp)
                    pressed = message == WmLeftDown;
                // Once the click is done, as a button let go of without the keyboard isn't clicked; and only if this still
                // has it, not something the click opened.
                if (message is WmSetFocus or WmLeftUp && ((ViewportOverlay)created.Tag!) is { LeavesKeyboard: true, viewport: ViewportHost view })
                    Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    {
                        if (!pressed)
                            view.TakeKeyboardFrom(hwnd);
                    }, Avalonia.Threading.DispatcherPriority.Input);
                if (message != WmNcHitTest)
                    return 0;
                var screen = new PixelPoint((short)(lParam.ToInt64() & 0xFFFF), (short)((lParam.ToInt64() >> 16) & 0xFFFF));
                if (((ViewportOverlay)created.Tag!).Covers(created.PointToClient(screen)))
                    return 0;
                handled = true;
                return HtTransparent;
            });
        }
        return created;
    }

    /// <summary>Whether a point in its window is on something of it the pointer can use, not its empty parts.</summary>
    internal bool Covers(Point point) =>
        window?.InputHitTest(point) is Visual hit && (hit == content || content.IsVisualAncestorOf(hit));
}
