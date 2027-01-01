using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using HikariHopper.Views;
using HikariHopper.Views.Controls;
using static HikariHopper.Gallery.Specimen;
using T = HikariHopper.Ui.Theme;

namespace HikariHopper.Gallery.Pages;

internal static class FieldsPage
{
    public static IReadOnlyList<Specimen> Build() =>
    [
        new([typeof(FlatTextField)], "A line of text in a sunken well.",
            Row("PlaceholderText", "", Text(new() { PlaceholderText = "Name" })),
            Row("LeadingIcon and KeyCap", "The key that leads to it, until it has the keyboard", Text(new() { PlaceholderText = "Search", LeadingIcon = "search", KeyCap = "Ctrl F" })),
            Row("Invalid", "", Text(new() { Text = "no/such:name", Invalid = true })),
            Row("Bare", "Without its well, inside something that has one", Text(new() { Text = "mods/update.rpf", Bare = true }))),
        new([typeof(KeptTextField)], "Keeps what's typed with Enter or on leaving it, and only if nothing is wrong with it; Escape has it back as it was.",
            Row("Check", "Letters, digits and _ only", Kept())),
        new([typeof(WholeNumberField)], "A whole number, in decimal or after 0x.",
            Row("Value", "", Whole(4096)),
            Row("None", "More than one number, or one that isn't known", Whole(null))),
        new([typeof(ScrubField)], "A number dragged sideways, finely with Shift, or clicked and typed.",
            Row("Range", "A slider: the fill shows where the number is", Scrub([], "0.00", .01f, .6f, range: (0, 1))),
            Row("Unit", "", Scrub([], "0.0", .5f, 45, "°")),
            Row("Axes", "", Scrub([("X", ObjectProperties.AxisInks[0])], "0.00", .05f, 128.5f), Scrub([("Y", ObjectProperties.AxisInks[1])], "0.00", .05f, -42), Scrub([("Z", ObjectProperties.AxisInks[2])], "0.00", .05f, 7.25f)),
            Row("Mixed", "More than one number: one can only be typed", Mixed())),
        new([typeof(TimeDial)], "The time of day round a ring, noon at the top. It is dragged, or stepped with the wheel and the arrow keys.",
            Row("Whole and Compact", "The small one is for the button that opens the other", Dials())),
    ];

    private static FlatTextField Text(FlatTextField field)
    {
        (field.Width, field.Height) = (240, 30);
        AutomationProperties.SetName(field, "Example");
        field.EditingFinished += (_, _) => Events.Say($"FlatTextField.EditingFinished  {field.Text}");
        return field;
    }

    private static StackPanel Kept()
    {
        KeptTextField field = InspectorParts.Kept("Example", typed => typed.All(letter => char.IsAsciiLetterOrDigit(letter) || letter == '_') ? null : "Only letters, digits and _");
        (field.Width, field.Value) = (240, "prop_bench_01a");
        TextBlock problem = InspectorParts.Line(T.UiFont, T.SmallFontSize, T.Error);
        problem.IsVisible = false;
        field.ProblemChanged += wrong => (problem.Text, problem.IsVisible) = (wrong, wrong is not null);
        field.Edited += typed =>
        {
            field.Value = typed;
            Events.Say($"KeptTextField.Edited  {typed}");
        };
        return new StackPanel { Spacing = 4, Children = { field, problem } };
    }

    private static WholeNumberField Whole(uint? value)
    {
        WholeNumberField? field = null;
        field = InspectorParts.Whole("Example", "", number =>
        {
            field!.Value = number;
            Events.Say($"WholeNumberField.Edited  {number}");
        });
        (field.Width, field.Value) = (120, value);
        return field;
    }

    private static ScrubField Scrub(IReadOnlyList<(string, Avalonia.Media.IBrush)> axis, string pattern, float step, float value, string unit = "", (float, float)? range = null)
    {
        var field = new ScrubField(axis, pattern, step, unit, range) { Width = range is null ? 90 : 160, Height = 26, Value = value };
        AutomationProperties.SetName(field, "Example");
        field.Edited += (number, _) =>
        {
            field.Value = number;
            field.Mixed = false;
            Events.Say($"ScrubField.Edited  {number.ToString(CultureInfo.InvariantCulture)}");
        };
        return field;
    }

    private static ScrubField Mixed()
    {
        ScrubField field = Scrub([], "0.00", .05f, 1);
        field.Mixed = true;
        return field;
    }

    private static StackPanel Dials()
    {
        var whole = new TimeDial { Hours = 15.5f, Margin = new Avalonia.Thickness(8) };
        var small = new TimeDial { Hours = 15.5f, Compact = true, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
        whole.Moved += hours =>
        {
            whole.Hours = small.Hours = hours;
            Events.Say($"TimeDial.Moved  {TimeDial.Clock(hours)}");
        };
        return Line(whole, small);
    }
}
