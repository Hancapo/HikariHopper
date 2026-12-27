using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using HikariHopper.Rendering;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

/// <summary>What the details can show of a model.</summary>
internal enum DetailsTab { Parts, Skeleton, Collision }

/// <summary>
/// The 3D viewer's panel of what a model is made of: a switch at its top between its parts, its skeleton and what it
/// collides with, each with how many it has. One a model doesn't have is off.
/// </summary>
internal sealed class DetailsPanel : UserControl
{
    private const double Inset = 8;

    private static readonly DetailsTab[] Tabs = Enum.GetValues<DetailsTab>();

    private readonly SwitchSide[] sides = [.. Tabs.Select(tab => new SwitchSide { Text = tab.ToString(), Label = tab.ToString() })];
    private DetailsTab wanted;

    public DetailsPanel()
    {
        Background = Ui.Theme.AppBg;
        AutomationProperties.SetName(this, "Details");
        Switch.Margin = new Thickness(Inset, Inset, Inset, 0);
        foreach (SwitchSide side in sides)
            Switch.Sides.Add(side);
        Switch.SideRequested += (_, side) => Show(Tabs[side]);
        DockPanel.SetDock(Switch, Dock.Top);
        Content = new DockPanel { Children = { Switch, new Panel { Children = { Parts, Skeleton, Collision } } } };
        Parts.CountsChanged += Refresh;
        // A shape's bone is shown in the skeleton.
        Collision.BoneRequested += tag =>
        {
            if (Skeleton.PickTag(tag))
                Show(DetailsTab.Skeleton);
        };
        Refresh();
    }

    /// <summary>The switch between what it can show.</summary>
    internal SegmentedSwitch Switch { get; } = new();

    internal PartsPanel Parts { get; } = new();

    internal SkeletonPanel Skeleton { get; } = new();

    internal CollisionPanel Collision { get; } = new();

    /// <summary>What shows: what was asked for, or the parts of a model that doesn't have it.</summary>
    public DetailsTab Tab => Has(wanted) ? wanted : DetailsTab.Parts;

    /// <summary>The user picked another tab.</summary>
    public event Action? TabPicked;

    private int CountOf(DetailsTab tab) => tab switch
    {
        DetailsTab.Skeleton => Skeleton.Skeletons.Sum(each => each.Count),
        DetailsTab.Collision => Collision.Count,
        _ => 0,
    };

    private bool Has(DetailsTab tab) => tab == DetailsTab.Parts || CountOf(tab) > 0;

    /// <summary>Shows a tab, as a click on the switch does.</summary>
    internal void Show(DetailsTab tab)
    {
        if (tab == Tab || !Has(tab))
            return;
        wanted = tab;
        Refresh();
        TabPicked?.Invoke();
    }

    /// <summary>What the model to show has, and which tab to show of it.</summary>
    internal void Use(DrawableOverlays overlays, DetailsTab show)
    {
        wanted = show;
        Skeleton.Skeletons = overlays.Skeletons;
        Collision.Collisions = overlays.Collisions;
        Refresh();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WidthProperty)
            Refresh();
    }

    private void Refresh()
    {
        DetailsTab tab = Tab;
        Parts.IsVisible = tab == DetailsTab.Parts;
        Skeleton.IsVisible = tab == DetailsTab.Skeleton;
        Collision.IsVisible = tab == DetailsTab.Collision;
        double width = double.IsNaN(Width) ? 0 : Math.Max(0, Math.Floor((Width - 2 * Inset - 4) / sides.Length));
        bool changed = false;
        for (int i = 0; i < sides.Length; i++)
        {
            int count = CountOf(Tabs[i]);
            string note = Tabs[i] == DetailsTab.Parts ? Parts.CountNote : count > 0 ? count.ToString(System.Globalization.CultureInfo.InvariantCulture) : "";
            bool has = Has(Tabs[i]);
            if (sides[i].Note == note && sides[i].IsEnabled == has && sides[i].Width == width)
                continue;
            (sides[i].Note, sides[i].IsEnabled, sides[i].Width) = (note, has, width);
            sides[i].ToolTip = has ? "" : $"No {sides[i].Text.ToLowerInvariant()}";
            changed = true;
        }
        if (changed)
            Switch.RefreshSides();
        Switch.SelectedIndex = Array.IndexOf(Tabs, tab);
    }
}
