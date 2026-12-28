using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using HikariHopper.Rendering;
using HikariHopper.ViewModels;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

/// <summary>What the details can show of a model.</summary>
internal enum DetailsTab { Parts, Skeleton, Collision, Textures }

/// <summary>
/// The 3D viewer's panel of what a model is made of: a switch at its top between its parts, its skeleton, what it
/// collides with and its textures, each an icon with how many it has, the one shown named too. One a model doesn't have
/// is off.
/// </summary>
internal sealed class DetailsPanel : UserControl
{
    private const double Inset = 8;

    private static readonly DetailsTab[] Tabs = Enum.GetValues<DetailsTab>();
    private static readonly string[] Icons = ["model-parts", "skeleton", "collision", "image"];

    private readonly SwitchSide[] sides = [.. Tabs.Select((tab, i) => new SwitchSide { Icon = Icons[i], Label = tab.ToString() })];
    private DetailsTab wanted;

    public DetailsPanel()
    {
        Background = Ui.Theme.AppBg;
        AutomationProperties.SetName(this, "Details");
        Textures = new TexturesPanel(TextureModel);
        Switch.Margin = new Thickness(Inset, Inset, Inset, 0);
        foreach (SwitchSide side in sides)
            Switch.Sides.Add(side);
        Switch.SideRequested += (_, side) => Show(Tabs[side]);
        DockPanel.SetDock(Switch, Dock.Top);
        Content = new DockPanel { Children = { Switch, new Panel { Children = { Parts, Skeleton, Collision, Textures } } } };
        Parts.CountsChanged += Refresh;
        Textures.CountChanged += Refresh;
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

    internal TexturesPanel Textures { get; }

    /// <summary>The textures it lists.</summary>
    internal TextureViewerViewModel TextureModel { get; } = new();

    /// <summary>What shows: what was asked for, or the parts of a model that doesn't have it.</summary>
    public DetailsTab Tab => Has(wanted) ? wanted : DetailsTab.Parts;

    /// <summary>The user picked another tab.</summary>
    public event Action? TabPicked;

    private int CountOf(DetailsTab tab) => tab switch
    {
        DetailsTab.Skeleton => Skeleton.Skeletons.Sum(each => each.Count),
        DetailsTab.Collision => Collision.Count,
        DetailsTab.Textures => Textures.Count,
        _ => 0,
    };

    /// <summary>Whether the model has what a tab shows, or for its textures can be given some.</summary>
    internal bool Has(DetailsTab tab) => tab switch
    {
        DetailsTab.Parts => true,
        DetailsTab.Textures => Textures.Available,
        _ => CountOf(tab) > 0,
    };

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
        Textures.IsVisible = tab == DetailsTab.Textures;
        bool changed = false;
        (string Text, string Note, double Width)[] shown = Fit(double.IsNaN(Width) ? 0 : Math.Max(0, Width - 2 * Inset - 4), Array.IndexOf(Tabs, tab));
        for (int i = 0; i < sides.Length; i++)
        {
            bool has = Has(Tabs[i]);
            if (sides[i].Text == shown[i].Text && sides[i].Note == shown[i].Note && sides[i].IsEnabled == has && sides[i].Width == shown[i].Width)
                continue;
            (sides[i].Text, sides[i].Note, sides[i].Width) = shown[i];
            sides[i].IsEnabled = has;
            sides[i].ToolTip = has ? "" : $"No {sides[i].Label.ToLowerInvariant()}";
            changed = true;
        }
        if (changed)
            Switch.RefreshSides();
        Switch.SelectedIndex = Array.IndexOf(Tabs, tab);
    }

    private string NoteOf(DetailsTab tab) => tab == DetailsTab.Parts ? Parts.CountNote
        : CountOf(tab) is > 0 and var count ? count.ToString(System.Globalization.CultureInfo.InvariantCulture) : "";

    // What each side says in this much room: the one shown its name and how many, the rest how many. Where that's too
    // much, first the rest say less, then the one shown.
    private (string Text, string Note, double Width)[] Fit(double room, int at)
    {
        const double Letter = 6.7, Digit = 6.7, Icon = 14;
        string[] notes = [.. Tabs.Select(NoteOf)];
        var said = new (string Text, string Note, double Width)[Tabs.Length];
        foreach ((bool named, bool noted, bool others) in ((bool, bool, bool)[])[(true, true, true), (true, true, false), (true, false, false), (false, false, false)])
        {
            for (int i = 0; i < said.Length; i++)
            {
                string text = named && i == at ? Tabs[i].ToString() : "", note = i == at ? noted ? notes[i] : "" : others ? notes[i] : "";
                said[i] = (text, note, Icon + (text.Length > 0 ? 6 + text.Length * Letter : 0) + (note.Length > 0 ? 7 + note.Length * Digit : 0));
            }
            double left = room - said.Sum(side => side.Width);
            // Room round what each says, as much for one as for another.
            if (left < 10 * said.Length && named)
                continue;
            double round = Math.Max(0, Math.Floor(left / said.Length));
            for (int i = 0; i < said.Length; i++)
                said[i].Width = Math.Floor(said[i].Width) + round;
            break;
        }
        return said;
    }
}
