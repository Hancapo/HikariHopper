using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

/// <summary>The toggle at the bottom left of the world. Its foot meets the shelf when open, the window base when closed.</summary>
internal sealed class AssetBrowserTab : ToggleButton
{
    internal const string Label = "Asset Browser";
    private const double BodyWidth = 160;

    static AssetBrowserTab() => AffectsRender<AssetBrowserTab>(IsCheckedProperty, IsPointerOverProperty, IsPressedProperty);

    public AssetBrowserTab()
    {
        Width = BodyWidth + TabStripTab.FootRadius;
        Height = Ui.Theme.TabHeight;
        AutomationProperties.SetName(this, Label);
        ThemedToolTip.Set(this, Label + "  O");
    }

    public override void Render(DrawingContext context)
    {
        bool open = IsChecked == true;
        var fill = IsPressed ? Ui.Theme.HoverChrome : open ? Ui.Theme.SidebarBg : Ui.Theme.WindowBg;
        TabStripTab.DrawTab(context, BodyWidth, Height, fill, bevel: true, flushLeft: true);
        using (context.PushTransform(Matrix.CreateTranslation(11, (Height - 16) / 2)))
            LucideIcon.DrawIcon(context, "box", Ui.Theme.Selection, 1.4, 16);
        FormattedText title = TextViewerInk.Text(Label, Ui.Theme.FontSize, IsPointerOver ? Ui.Theme.Selection : Ui.Theme.Text);
        context.DrawText(title, new Point(36, Math.Round((Height - title.Height) / 2)));
        using (context.PushTransform(Matrix.CreateTranslation(BodyWidth - 25, (Height - 14) / 2)))
            LucideIcon.DrawIcon(context, open ? "chevron-down" : "chevron-up", IsPointerOver ? Ui.Theme.Selection : Ui.Theme.TextRow, 1.5, 14);
    }
}
