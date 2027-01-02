using Avalonia;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Metadata;

namespace Hikari;

/// <summary>
/// The pages of a sheet or a window, down its left side, sunken from its header to its foot: a <see cref="SettingsGroupRow"/>
/// each, the one shown raised.
/// </summary>
public sealed class SideRail : Border
{
    private readonly StackPanel stack = new() { Spacing = 2 };
    private Control? top;

    public SideRail()
    {
        Width = 192;
        Padding = new Thickness(12, 16);
        Background = Hikari.Theme.InsetBg;
        BorderBrush = Hikari.Theme.BorderHard;
        BorderThickness = new Thickness(0, 0, 1, 0);
        Child = stack;
        Rows.CollectionChanged += (_, e) =>
        {
            foreach (SettingsGroupRow row in e.NewItems?.OfType<SettingsGroupRow>() ?? [])
                row.Chosen += (_, _) => Chosen?.Invoke(row);
            Fill();
        };
    }

    /// <summary>A page was chosen: whoever shows it says so with <see cref="Selected"/>.</summary>
    public event Action<SettingsGroupRow>? Chosen;

    /// <summary>Its pages, first to last. They're only added.</summary>
    [Content]
    public AvaloniaList<SettingsGroupRow> Rows { get; } = [];

    /// <summary>What's over them: a field that searches them, say.</summary>
    public Control? Top
    {
        get => top;
        set
        {
            top = value;
            Fill();
        }
    }

    /// <summary>The page shown; null for none of them.</summary>
    public SettingsGroupRow? Selected
    {
        get => Rows.FirstOrDefault(row => row.Selected);
        set
        {
            foreach (SettingsGroupRow row in Rows)
                row.Selected = row == value;
        }
    }

    private void Fill()
    {
        stack.Children.Clear();
        if (top is not null)
            stack.Children.Add(top);
        stack.Children.AddRange(Rows);
    }
}
