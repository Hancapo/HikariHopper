using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Hikari;

namespace HikariHopper.Views;

/// <summary>
/// Any number of names, a field for each and one more to add another. An empty one, or its button, takes a name out.
/// </summary>
internal sealed class NamesField : StackPanel
{
    private readonly string label;
    private IReadOnlyList<uint> names = [];

    public NamesField(string label)
    {
        this.label = label;
        Spacing = 4;
    }

    /// <summary>The names are others.</summary>
    public event Action<IReadOnlyList<uint>>? Edited;

    /// <summary>What a name is known by in a file, and the name of what is.</summary>
    public required Func<string, uint> HashOf { get; init; }

    /// <inheritdoc cref="HashOf"/>
    public required Func<uint, string> NameOf { get; init; }

    /// <summary>The names' fields, the last to add one.</summary>
    internal IReadOnlyList<KeptTextField> Fields => [.. Children.Select(row => (KeptTextField)((Panel)row).Children[0])];

    public void Show(IReadOnlyList<uint> shown)
    {
        names = shown;
        while (Children.Count > names.Count + 1)
            Children.RemoveAt(Children.Count - 1);
        while (Children.Count < names.Count + 1)
            Children.Add(Field(Children.Count));
        for (int i = 0; i <= names.Count; i++)
        {
            var row = (Panel)Children[i];
            ((KeptTextField)row.Children[0]).Value = i < names.Count ? NameOf(names[i]) : "";
            row.Children[1].IsVisible = i < names.Count;
        }
    }

    private Panel Field(int at)
    {
        KeptTextField field = InspectorParts.Kept(label, MapParts.NameWrong);
        field.PlaceholderText = "Add…";
        field.TrailingSpace = 18;
        field.Edited += name =>
        {
            List<uint> now = [.. names];
            if (name.Length == 0)
                now.RemoveAt(at);
            else if (at < now.Count)
                now[at] = HashOf(name);
            else
                now.Add(HashOf(name));
            Edited?.Invoke([.. now.Distinct()]);
        };
        ChromeToolButton remove = InspectorParts.Button("Take it out", () => Edited?.Invoke([.. names.Where((_, i) => i != at)]));
        AutomationProperties.SetName(remove, "Take it out");
        (remove.Width, remove.Height) = (22, Hikari.Theme.SmallButtonHeight);
        Panel mark = InspectorParts.With(remove, "x");
        ((LucideIcon)mark.Children[1]).Width = ((LucideIcon)mark.Children[1]).Height = 12;
        (mark.HorizontalAlignment, mark.VerticalAlignment, mark.Margin) = (HorizontalAlignment.Right, VerticalAlignment.Center, new Thickness(0, 0, 2, 0));
        return new Panel { Children = { field, mark } };
    }
}
