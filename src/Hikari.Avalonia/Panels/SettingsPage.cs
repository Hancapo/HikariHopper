using Avalonia;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Metadata;

namespace Hikari;

/// <summary>
/// A page of settings: its <see cref="SettingsSection"/>s one under another. The page has no title, as what it was
/// chosen from says which it is.
/// </summary>
public sealed class SettingsPage : StackPanel
{
    public SettingsPage() => Children.CollectionChanged += (_, _) =>
    {
        for (int index = 0; index < Children.Count; index++)
            (Children[index] as SettingsSection)?.IsFirst = index == 0;
    };
}

/// <summary>Settings that go together, on a card, under what they're about; with one section on the page, it says nothing.</summary>
public sealed class SettingsSection : StackPanel
{
    private readonly SectionHeading heading = new() { IsVisible = false };

    public SettingsSection()
    {
        Children.Add(heading);
        Children.Add(Card);
        IsFirst = true;
    }

    /// <summary>What they're about, in capitals; "" for nothing.</summary>
    public string Heading
    {
        get => heading.Text ?? "";
        set => (heading.Text, heading.IsVisible) = (value, value.Length > 0);
    }

    /// <summary>Its rows: <see cref="SettingsRow"/>s, mostly.</summary>
    [Content]
    public AvaloniaList<Control> Rows => Card.Rows;

    /// <summary>The card they're on.</summary>
    public SettingsCard Card { get; } = new();

    internal bool IsFirst
    {
        set => heading.Margin = new Thickness(0, value ? 2 : 22, 0, 8);
    }
}
