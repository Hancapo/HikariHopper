using System.Globalization;
using Avalonia.Media;
using HikariHopper.Rendering;

namespace HikariHopper.Views;

/// <summary>A model's skeleton: its bones as a tree, and the properties of the one picked.</summary>
internal sealed class SkeletonPanel : TreePanel
{
    public SkeletonPanel() : this(new BoneProperties())
    {
    }

    private SkeletonPanel(BoneProperties properties) : base("bones", properties)
    {
        Properties = properties;
        properties.CopyRequested += CopyName;
        properties.ParentRequested += () =>
        {
            if (Picked is { } pick && Skeletons[pick.Tree].Above(pick.Item) is >= 0 and var above)
                Pick(pick with { Item = above });
        };
    }

    /// <summary>The picked bone's properties.</summary>
    internal BoneProperties Properties { get; }

    /// <summary>The skeletons listed.</summary>
    public IReadOnlyList<SceneSkeleton> Skeletons
    {
        get;
        set
        {
            field = value;
            Use(value);
        }
    } = [];

    /// <summary>The bone picked.</summary>
    internal SceneBone? PickedBone => Picked is { } pick ? Skeletons[pick.Tree].Bones[pick.Item] : null;

    /// <summary>Picks the bone with a tag, if one has it.</summary>
    internal bool PickTag(int tag)
    {
        for (int s = 0; s < Skeletons.Count; s++)
            for (int i = 0; i < Skeletons[s].Count; i++)
                if (Skeletons[s].Bones[i].Tag == tag)
                {
                    Pick(new ScenePick(s, i));
                    return true;
                }
        return false;
    }

    protected override bool Matches(SceneTree tree, int item, string filter) => tree.NameOf(item).Contains(filter, StringComparison.OrdinalIgnoreCase)
        || ((SceneSkeleton)tree).Bones[item].Tag.ToString(CultureInfo.InvariantCulture) == filter;

    protected override void ShowProperties(SceneTree? tree, int item) => Properties.Show((SceneSkeleton?)tree, item);

    internal override (string Icon, IBrush Ink) IconOf(TreeLine line) => ("bone", BoneProperties.Ink);
}
