using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

/// <summary>A panel toggle flush against its edge of the viewport. The chevron indicates the next move.</summary>
internal sealed class ViewportPanelTab : ToggleButton
{
    private const double Thickness = Ui.Theme.ViewportTabThickness;
    private const double PaddingAlongEdge = 7;
    private const double IconSize = 14;
    private const double ChevronSize = 12;
    private const double TitleStart = PaddingAlongEdge + IconSize + 6;
    private const double ChevronInset = ChevronSize + PaddingAlongEdge;
    private readonly Dock edge;
    private readonly string icon;
    private readonly string title;
    private readonly double length;

    static ViewportPanelTab() => AffectsRender<ViewportPanelTab>(IsCheckedProperty, IsPointerOverProperty, IsPressedProperty);

    public ViewportPanelTab(Dock edge, string title, string icon, string? shortcut = null)
    {
        this.edge = edge;
        this.title = title;
        this.icon = icon;
        length = TitleStart + Math.Ceiling(Caption().Width) + 4 + ChevronInset + TabStripTab.FootRadius;
        Width = edge == Dock.Bottom ? length : Thickness;
        Height = edge == Dock.Bottom ? Thickness : length;
        AutomationProperties.SetName(this, title);
        ThemedToolTip.Set(this, shortcut is null ? title : $"{title}  {shortcut}");
    }

    public ViewportOverlay Over(ViewportHost viewport) => edge switch
    {
        Dock.Left => new(viewport, this, top: 0),
        Dock.Right => new(viewport, this, right: 0, top: 0),
        Dock.Bottom => new(viewport, this, bottom: 0),
        _ => throw new ArgumentOutOfRangeException(nameof(edge)),
    };

    // Keep the icon and chevron when the drawer or shader card leaves too little room for the label.
    public void FitHeight(double room) => Height = room >= length ? length : TitleStart + ChevronInset + TabStripTab.FootRadius;

    internal string Chevron => edge switch
    {
        Dock.Bottom => IsChecked == true ? "chevron-down" : "chevron-up",
        Dock.Left => IsChecked == true ? "chevron-left" : "chevron-right",
        _ => IsChecked == true ? "chevron-right" : "chevron-left",
    };

    private FormattedText Caption() => TextViewerInk.Text(title, Ui.Theme.FontSize, IsPointerOver ? Ui.Theme.Selection : Ui.Theme.Text);

    public override void Render(DrawingContext context)
    {
        bool side = edge != Dock.Bottom;
        double body = (side ? Height : Width) - TabStripTab.FootRadius;
        var fill = IsPressed ? Ui.Theme.HoverChrome : IsChecked == true ? Ui.Theme.SidebarBg : Ui.Theme.WindowBg;
        // Both sides read from the top down. Mirror only the outline and keep the icons upright.
        Matrix down = new(0, 1, -1, 0, Thickness, 0);
        Matrix direction = side ? down : Matrix.Identity;
        using (context.PushTransform(edge == Dock.Right ? new Matrix(0, 1, 1, 0, 0, 0) : direction))
            TabStripTab.DrawTab(context, body, Thickness, fill, bevel: true, flushLeft: true);
        if (!side || Height == length)
        {
            FormattedText caption = Caption();
            using (context.PushTransform(direction))
                context.DrawText(caption, new Point(TitleStart, Math.Round((Thickness - caption.Height) / 2)));
        }
        DrawIcon(icon, PaddingAlongEdge, Ui.Theme.Selection, 1.4, IconSize);
        DrawIcon(Chevron, body - ChevronInset, IsPointerOver ? Ui.Theme.Selection : Ui.Theme.TextRow, 1.5, ChevronSize);

        void DrawIcon(string name, double offset, IBrush ink, double weight, double size)
        {
            double centre = (Thickness - size) / 2;
            using (context.PushTransform(side ? Matrix.CreateTranslation(centre, offset) : Matrix.CreateTranslation(offset, centre)))
                LucideIcon.DrawIcon(context, name, ink, weight, size);
        }
    }
}
