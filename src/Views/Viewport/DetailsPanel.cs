using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using HikariHopper.Rendering;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

/// <summary>
/// The 3D viewer's panel of what a model is made of: a switch at its top between its parts and its skeleton, each with
/// how many it has. A model without a skeleton has only its parts.
/// </summary>
internal sealed class DetailsPanel : UserControl
{
    private const double Inset = 8;

    private readonly SwitchSide parts = new() { Text = "Parts", Label = "Parts" };
    private readonly SwitchSide bones = new() { Text = "Skeleton", Label = "Skeleton" };
    private bool wantsSkeleton;

    public DetailsPanel()
    {
        Background = Ui.Theme.AppBg;
        AutomationProperties.SetName(this, "Details");
        Switch.Margin = new Thickness(Inset, Inset, Inset, 0);
        Switch.Sides.Add(parts);
        Switch.Sides.Add(bones);
        Switch.SideRequested += (_, side) => ShowSkeleton(side == 1);
        DockPanel.SetDock(Switch, Dock.Top);
        Content = new DockPanel { Children = { Switch, new Panel { Children = { Parts, Skeleton } } } };
        Parts.CountsChanged += Refresh;
        Refresh();
    }

    /// <summary>The switch between the parts and the skeleton.</summary>
    internal SegmentedSwitch Switch { get; } = new();

    internal PartsPanel Parts { get; } = new();

    internal SkeletonPanel Skeleton { get; } = new();

    /// <summary>Whether the skeleton is what shows: asked for, and the model has one.</summary>
    public bool SkeletonShown => wantsSkeleton && Skeleton.Skeletons.Count > 0;

    /// <summary>The user picked the other tab.</summary>
    public event Action? TabPicked;

    /// <summary>Shows the skeleton, or the parts, as a click on the switch does.</summary>
    internal void ShowSkeleton(bool skeleton)
    {
        if (skeleton == SkeletonShown || skeleton && Skeleton.Skeletons.Count == 0)
            return;
        wantsSkeleton = skeleton;
        Refresh();
        TabPicked?.Invoke();
    }

    /// <summary>The skeletons of the model to show, and whether to show them in place of its parts.</summary>
    internal void Use(IReadOnlyList<SceneSkeleton> skeletons, bool show)
    {
        wantsSkeleton = show;
        Skeleton.Skeletons = skeletons;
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
        bool skeleton = SkeletonShown;
        Parts.IsVisible = !skeleton;
        Skeleton.IsVisible = skeleton;
        int all = Skeleton.Skeletons.Sum(each => each.Bones.Count);
        double width = double.IsNaN(Width) ? 0 : Math.Floor((Width - 2 * Inset - 4) / 2);
        string note = Parts.CountNote, count = all > 0 ? all.ToString(System.Globalization.CultureInfo.InvariantCulture) : "";
        if (parts.Note != note || bones.Note != count || bones.IsEnabled != all > 0 || parts.Width != width)
        {
            (parts.Note, bones.Note, bones.IsEnabled) = (note, count, all > 0);
            bones.ToolTip = all > 0 ? "" : "No skeleton";
            parts.Width = bones.Width = Math.Max(0, width);
            Switch.RefreshSides();
        }
        Switch.SelectedIndex = skeleton ? 1 : 0;
    }
}
