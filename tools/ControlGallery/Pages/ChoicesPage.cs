using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Hikari;
using HikariHopper.Views;
using static HikariHopper.Gallery.Specimen;
using T = Hikari.Theme;

namespace HikariHopper.Gallery.Pages;

internal static class ChoicesPage
{
    private static readonly string[] Weathers = ["sunny", "clouds", "overcast", "rain", "thunder", "snow"];

    public static IReadOnlyList<Specimen> Build() =>
    [
        new([typeof(SquareCheckBox)], "One of several things that can be on at once.",
            Row("On, off and partial", "Partial is for a group only some of which are on", Box("Shadows", true), Box("Grass", false), Box("Interiors", null)),
            Row("Disabled", "", Box("Shadows", true, false), Box("Grass", false, false))),
        new([typeof(OnOffSwitch)], "A setting that is on or off.",
            Row("IsOn", "", OnOff(true), OnOff(false))),
        new([typeof(SegmentedSwitch), typeof(SwitchSide)], "One of a few, all in sight: the raised segment slides to the one chosen. The arrow keys move it.",
            Row("Names", "", Sides(new() { Text = "Low", Width = 56 }, new() { Text = "Medium", Width = 64 }, new() { Text = "High", Width = 56 })),
            Row("Icons", "Each with its tooltip", Sides(new() { Icon = "list", ToolTip = "List view" }, new() { Icon = "grid", ToolTip = "Grid view" }, new() { Icon = "table", ToolTip = "Table" })),
            Row("Icons, names and notes", "With one that can't be chosen now", Sides(new() { Icon = "folder", Text = "Files", Note = "24", Width = 92 }, new() { Icon = "globe", Text = "World", Width = 78 }, new() { Icon = "lock", Text = "Saves", Width = 78, IsEnabled = false }))),
        new([typeof(FlatComboBox), typeof(FlatComboOption), typeof(FlatComboBoxItem)], "One of many, behind a field.",
            Row("Names", "", Combo("", new("Nearest"), new("Bilinear"), new("Trilinear"), new("Anisotropic"))),
            Row("IconName and notes", "With one that isn't supported here", Combo("image", new("BC1", Note: "4 bpp"), new("BC3", Note: "8 bpp"), new("BC7", Note: "8 bpp"), new("ASTC", Supported: false, Note: "no"))),
            Row("Pictures", "A picture before each name", Combo("", [.. Weathers.Select(name => new FlatComboOption(Capital(name)) { Picture = () => new WeatherIcon { IconName = name, Width = 18, Height = 18 } })]))),
        new([typeof(ChoiceWell)], "A few things to choose one of in a dialog, all in sight. Arrows go through them; Enter or a double click says it's that one.",
            Wide(Games())),
        new([typeof(PickerField), typeof(PickerOption), typeof(PickerList)], "As a combo box, with its list in a window of its own, so it can be over a 3D view. More than a dozen to choose from are searched.",
            Row("A few, with icons", "", Picker("Box", "", new("Box", "box"), new("Sphere", "globe"), new("Mesh", "triangle-dashed"))),
            Row("Many", "", Picker("Material 07", "40", [.. Enumerable.Range(1, 40).Select(number => new PickerOption($"Material {number:00}"))])),
            Row("Nothing to choose", "Only says what it is", Picker("Box", ""))),
        new([typeof(ChoiceRow), typeof(ChoiceFrame)], "The list those open: rows edge to edge, a dark seam between each two, the accent on the one chosen.",
            Wide(Choices())),
    ];

    private static string Capital(string name) => char.ToUpperInvariant(name[0]) + name[1..];

    private static SquareCheckBox Box(string text, bool? on, bool enabled = true)
    {
        var box = new SquareCheckBox { Text = text, IsChecked = on, IsEnabled = enabled };
        box.IsCheckedChanged += (_, _) => Events.Say($"SquareCheckBox.IsCheckedChanged  {text} = {box.IsChecked?.ToString() ?? "null"}");
        return box;
    }

    private static OnOffSwitch OnOff(bool on)
    {
        var choice = new OnOffSwitch { IsOn = on };
        AutomationProperties.SetName(choice, "Example");
        choice.Toggled += (_, _) => Events.Say($"OnOffSwitch.Toggled  {choice.IsOn}");
        return choice;
    }

    private static SegmentedSwitch Sides(params SwitchSide[] sides)
    {
        var choice = new SegmentedSwitch { Height = 26, SelectedIndex = 0 };
        foreach (SwitchSide side in sides)
        {
            side.Label = side.Text.Length > 0 ? side.Text : side.ToolTip;
            choice.Sides.Add(side);
        }
        choice.SideRequested += (_, side) =>
        {
            choice.SelectedIndex = side;
            Events.Say($"SegmentedSwitch.SideRequested  {side}");
        };
        return choice;
    }

    private static FlatComboBox Combo(string icon, params FlatComboOption[] options)
    {
        var combo = new FlatComboBox { Width = 190, Height = 28, IconName = icon, ItemsSource = options, SelectedIndex = 0 };
        AutomationProperties.SetName(combo, "Example");
        combo.Activated += (_, at) => Events.Say($"FlatComboBox.Activated  {at}");
        return combo;
    }

    private static PickerField Picker(string text, string note, params PickerOption[] options)
    {
        var picker = new PickerField { Width = 190, Options = options, Text = text, Note = note };
        picker.Picked += at =>
        {
            picker.Text = options[at].Text;
            Events.Say($"PickerField.Picked  {at}");
        };
        return picker;
    }

    private static ChoiceFrame Choices()
    {
        var rows = new StackPanel();
        void Fill(string chosen)
        {
            rows.Children.Clear();
            foreach (var (text, note, icon) in ((string, string, string)[])[("Every texture", "82", "image"), ("Only the changed", "3", "copy"), ("None", "", "x")])
            {
                var row = new ChoiceRow(text, text == chosen, note, icon);
                row.Triggered += () =>
                {
                    Events.Say($"ChoiceRow.Triggered  {text}");
                    Fill(text);
                };
                rows.Children.Add(row);
            }
        }
        Fill("Every texture");
        return new ChoiceFrame(rows) { Width = 260, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
    }

    private static ChoiceWell Games()
    {
        (string Name, string Icon)[] choices = [("Everything", "layers"), ("Only what's selected", "box"), ("Only what's in sight", "eye")];
        var well = new ChoiceWell([.. choices.Select(each => (each.Name, (Control?)InspectorParts.Icon(each.Icon, 15)))]) { Width = 408, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
        well.Picked += index => Events.Say($"ChoiceWell.Picked  {index}");
        well.Accepted += () => Events.Say("ChoiceWell.Accepted");
        return well;
    }
}
