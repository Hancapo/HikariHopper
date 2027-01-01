using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Hikari;
using HikariHopper.Core;
using HikariHopper.Rendering;
using static Hikari.InspectorParts;
using static HikariHopper.Views.MapParts;

namespace HikariHopper.Views;

/// <summary>
/// Something a map has in it that isn't an object of its, in the Inspector while it's picked in the project's tree: an
/// interior or a patch of grass, by the fields its game's maps have for its kind (<see cref="PartField"/>).
/// </summary>
internal sealed class PartProperties : DockPanel
{
    // A kind's fields, made the first time one of it is shown: what shows a value in each, and those that take numbers.
    private sealed record Sheet(StackPanel Content, List<Action<object>> Shows, List<ScrubField> Numbers, List<KeptTextField> Names, List<WholeNumberField> Wholes, List<Control> Others);

    // Wide enough for most names.
    private const double ValueWidth = 164;

    private readonly Dictionary<MapContent, Sheet> sheets = [];
    private readonly TextBlock title = Line(Hikari.Theme.MonoFont, Hikari.Theme.FontSize, Hikari.Theme.Text, FontWeight.Bold);
    private readonly TextBlock where = Line(Hikari.Theme.MonoFont, Hikari.Theme.SmallFontSize, Hikari.Theme.TextDim);
    private readonly LucideIcon icon;
    private readonly StackPanel body = new();

    // A rotation as it was typed, and what it is: the same one can be said in other angles.
    private (Quaternion Rotation, Vector3 Degrees)? typed;

    public PartProperties()
    {
        Frame = Button("Go to it", () => FrameRequested?.Invoke());
        Delete = Button("Delete", () => DeleteRequested?.Invoke());
        DockPanel header = Header("box", Hikari.Theme.TextDim, title, where, With(Frame, "focus"), With(Delete, "trash-2"));
        icon = (LucideIcon)header.Children[0];
        Children.Add(new Border { [DockProperty] = Dock.Top, Child = header, Height = HeaderHeight, Padding = HeaderPadding, BorderBrush = Hikari.Theme.BorderHard, BorderThickness = new Thickness(0, 0, 0, 1) });
        Children.Add(Scroller(body));
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
    }

    /// <summary>A field of a part has another value.</summary>
    public event Action<EditedMap, MapPart, IReadOnlyList<object>>? Edited;

    /// <summary>Asks for the part to be gone to.</summary>
    public event Action? FrameRequested;

    /// <summary>Asks for the part to be taken out of its map.</summary>
    public event Action? DeleteRequested;

    /// <summary>The keyboard goes back to the world.</summary>
    public event Action? Left;

    /// <summary>What a name is known by in a file, and the name of what is.</summary>
    public Func<string, uint>? HashOf { get; set; }

    /// <inheritdoc cref="HashOf"/>
    public Func<uint, string>? NameOf { get; set; }

    internal ChromeToolButton Frame { get; }

    internal ChromeToolButton Delete { get; }

    /// <summary>The part shown, and its map; null for none.</summary>
    internal (EditedMap Map, MapPart Part)? Shown { get; private set; }

    /// <summary>What it's called.</summary>
    internal string Title => title.Text ?? "";

    /// <summary>A field's control, by what it's called; a vector's or a rotation's by that and its letter.</summary>
    internal T Field<T>(string label) where T : Control => sheets[Shown!.Value.Part.Content] is var sheet
        ? sheet.Numbers.Concat<Control>(sheet.Names).Concat(sheet.Wholes).Concat(sheet.Others).OfType<T>().First(field => AutomationProperties.GetName(field) == label) : null!;

    /// <summary>Shows a part, whose fields are of these; null for none.</summary>
    public void Show(EditedMap? map, MapPart? part, string name = "", IReadOnlyList<PartField>? fields = null)
    {
        if (Shown is var (_, before) && before != part)
            FinishTyping();
        if (map is null || part is null || fields is null)
        {
            Shown = null;
            return;
        }
        Shown = (map, part);
        title.Text = name;
        ThemedToolTip.Set(title, name);
        where.Text = $"in {map.Name}";
        (icon.IconName, icon.Stroke) = (MapsPanel.IconOf(part.Content), MapsPanel.InkOf(part.Content));
        if (!sheets.TryGetValue(part.Content, out Sheet? sheet))
            sheets[part.Content] = sheet = Made(fields);
        if (body.Children is not [var shown] || shown != sheet.Content)
        {
            body.Children.Clear();
            body.Children.Add(sheet.Content);
        }
        for (int i = 0; i < sheet.Shows.Count; i++)
            sheet.Shows[i](part.Values[i]);
    }

    /// <summary>Has its fields made again as they're next shown: the flags go by other names.</summary>
    internal void Rename()
    {
        FinishTyping();
        sheets.Clear();
    }

    /// <summary>Ends what's being typed, keeping it.</summary>
    internal void FinishTyping()
    {
        if (Shown is not var (_, part) || !sheets.TryGetValue(part.Content, out Sheet? sheet))
            return;
        foreach (ScrubField field in sheet.Numbers.Where(field => field.Typing).ToArray())
            field.FinishTyping(keep: true);
        foreach (KeptTextField field in Texts(sheet).ToArray())
            field.Finish();
        foreach (WholeNumberField field in sheet.Wholes)
            field.Finish();
    }

    private static IEnumerable<KeptTextField> Texts(Sheet sheet) => sheet.Names.Concat(sheet.Others.OfType<NamesField>().SelectMany(list => list.Fields));

    private void Edit(int at, Func<object, object> change)
    {
        if (Shown is not var (map, part) || change(part.Values[at]) is not { } now || MapPart.Same([now], [part.Values[at]]))
            return;
        Edited?.Invoke(map, part, [.. part.Values.Select((value, i) => i == at ? now : value)]);
    }

    private Sheet Made(IReadOnlyList<PartField> fields)
    {
        var sheet = new Sheet(new StackPanel(), [], [], [], [], []);
        bool folded = false;
        for (int i = 0; i < fields.Count; i++)
        {
            int at = i;
            PartField field = fields[i];
            if (field.Section.Length > 0)
                sheet.Content.Children.Add(Section(field.Section));
            switch (field.Kind)
            {
                case PartFieldKind.Number:
                    ScrubField number = Number(field, field.Label, [], field.Unit);
                    Commit(number, value => Edit(at, _ => value));
                    sheet.Shows.Add(value => Put(number, (float)value));
                    sheet.Content.Children.Add(Row(field.Label, number, ValueWidth));
                    break;
                case PartFieldKind.Whole:
                    WholeNumberField whole = Whole(field.Label, field.Tip, value => Edit(at, _ => value));
                    sheet.Wholes.Add(whole);
                    sheet.Shows.Add(value => whole.Value = (uint)value);
                    sheet.Content.Children.Add(Row(field.Label, whole, ValueWidth));
                    break;
                case PartFieldKind.Vector or PartFieldKind.Rotation:
                    bool turns = field.Kind == PartFieldKind.Rotation;
                    var axes = new ScrubField[3];
                    for (int axis = 0; axis < 3; axis++)
                    {
                        int along = axis;
                        ScrubField one = axes[axis] = Number(field, $"{field.Label} {field.Letters[axis]}", [(field.Letters[axis], field.Letters[0] == "X" ? ObjectProperties.AxisInks[axis] : Hikari.Theme.TextDim)]);
                        Commit(one, value => Edit(at, before =>
                        {
                            Vector3 to = turns ? DegreesOf((Quaternion)before) : (Vector3)before;
                            to[along] = value;
                            if (!turns)
                                return to;
                            typed = (EulerAngles.Rotation(to), to);
                            return typed.Value.Rotation;
                        }));
                    }
                    sheet.Shows.Add(value =>
                    {
                        Vector3 shown = turns ? DegreesOf((Quaternion)value) : (Vector3)value;
                        for (int axis = 0; axis < 3; axis++)
                            Put(axes[axis], shown[axis]);
                    });
                    TextBlock caption = Caption(field.Label);
                    if (field.Tip.Length > 0)
                        ThemedToolTip.Set(caption, field.Tip);
                    sheet.Content.Children.Add(caption);
                    sheet.Content.Children.Add(Fields(axes));
                    break;
                case PartFieldKind.Name:
                    KeptTextField name = Kept(field.Label, text => text.Length > 0 ? NameWrong(text) : field.Optional ? null : "It needs a name");
                    if (field.Optional)
                        name.PlaceholderText = "None";
                    if (field.Tip.Length > 0)
                        ThemedToolTip.Set(name, field.Tip);
                    name.Edited += text => Edit(at, _ => text.Length == 0 ? 0u : HashOf!(text));
                    sheet.Names.Add(name);
                    sheet.Shows.Add(value => name.Value = field.Optional && (uint)value == 0 ? "" : NameOf!((uint)value));
                    sheet.Content.Children.Add(Row(field.Label, name, ValueWidth));
                    break;
                case PartFieldKind.Choice:
                    var choice = new FlatComboBox { Height = 26, FontSize = Hikari.Theme.SmallFontSize, HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = field.Choices.Select(each => new FlatComboOption(each)).ToArray() };
                    AutomationProperties.SetName(choice, field.Label);
                    choice.Activated += (_, index) => Edit(at, _ => (uint)index);
                    choice.DropDownClosed += (_, _) => Left?.Invoke();
                    sheet.Others.Add(choice);
                    sheet.Shows.Add(value => choice.SelectedIndex = (uint)value < field.Choices.Count ? (int)(uint)value : -1);
                    sheet.Content.Children.Add(Row(field.Label, choice, ValueWidth));
                    break;
                case PartFieldKind.Names:
                    var names = new NamesField(field.Label) { HashOf = text => HashOf!(text), NameOf = hash => NameOf!(hash) };
                    AutomationProperties.SetName(names, field.Label);
                    names.Edited += now => Edit(at, _ => now);
                    sheet.Others.Add(names);
                    InspectorFold listed = Folded(field.Label, names);
                    sheet.Shows.Add(value =>
                    {
                        names.Show((IReadOnlyList<uint>)value);
                        listed.Note = ((IReadOnlyList<uint>)value).Count.ToString(CultureInfo.CurrentCulture);
                    });
                    break;
                default:
                    var boxes = new StackPanel();
                    InspectorFold flags = Folded(field.Label, boxes);
                    foreach (MapFlag flag in field.Flags)
                    {
                        SquareCheckBox box = CheckOf(flag, WorldToolSettings.ExactFlags);
                        box.Click += (_, _) => Edit(at, value => (uint)value ^ flag.Bit);
                        box.AddHandler(PointerReleasedEvent, (_, _) => Dispatcher.UIThread.Post(() => Left?.Invoke()), RoutingStrategies.Bubble, handledEventsToo: true);
                        boxes.Children.Add(box);
                    }
                    sheet.Shows.Add(value =>
                    {
                        foreach (var (box, flag) in boxes.Children.Cast<SquareCheckBox>().Zip(field.Flags))
                            box.IsChecked = ((uint)value & flag.Bit) != 0;
                        flags.Note = BitOperations.PopCount((uint)value) is > 0 and var on ? $"{on} on" : "None on";
                    });
                    break;
            }
        }
        return sheet;

        ScrubField Number(PartField field, string label, IReadOnlyList<(string, IBrush)> letters, string unit = "")
        {
            var box = new ScrubField(letters, field.Kind == PartFieldKind.Rotation ? "0.0" : letters.Count > 0 || field.Slides ? "0.00" : "0.##", field.Step, unit, field.Slides ? field.Limits : null)
            {
                Height = 26, Limits = field.Limits, IsEnabled = !field.Fixed, Opacity = field.Fixed ? .5 : 1,
            };
            AutomationProperties.SetName(box, label);
            if (field.Tip.Length > 0)
                ThemedToolTip.Set(box, field.Tip);
            sheet.Numbers.Add(box);
            return box;
        }

        InspectorFold Folded(string label, Control content)
        {
            var fold = new InspectorFold(label, content) { Margin = new Thickness(0, folded ? 0 : 16, 0, 0) };
            folded = true;
            sheet.Content.Children.Add(fold);
            return fold;
        }
    }

    private Vector3 DegreesOf(Quaternion rotation) => typed is var (own, degrees) && MathF.Abs(Quaternion.Dot(own, rotation)) > .9999999f ? degrees : EulerAngles.Of(rotation);

    // Dragged, only the number changes until it's let go of.
    private static void Commit(ScrubField field, Action<float> edit)
    {
        float? to = null;
        field.Edited += (value, _) => to = value;
        field.Ended += () =>
        {
            if (to is { } number)
                edit(field.Limits is var (least, most) ? Math.Clamp(number, least, most) : number);
            to = null;
        };
    }

    // What's being typed or dragged is the field's own.
    private static void Put(ScrubField field, float value)
    {
        if (!field.Typing && !field.Dragging)
            field.Value = value;
    }

    // Tab goes on to the next number, open to type over; Enter and Escape give the keyboard back to the world.
    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (Shown is not var (_, part) || !sheets.TryGetValue(part.Content, out Sheet? sheet))
            return;
        ScrubField[] order = [.. sheet.Numbers.Where(field => field.IsEnabled)];
        int at = Array.FindIndex(order, field => field.Typing);
        if (e.Key == Key.Tab && at >= 0)
        {
            order[at].FinishTyping(keep: true);
            order[(at + (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? order.Length - 1 : 1)) % order.Length].StartTyping();
            e.Handled = true;
        }
        else if (e.Key is Key.Enter or Key.Escape && (at >= 0 || Texts(sheet).Any(field => field.IsKeyboardFocusWithin && field.Problem is null) || sheet.Wholes.Any(field => field.IsKeyboardFocusWithin)))
        {
            Dispatcher.UIThread.Post(() => Left?.Invoke());
        }
    }
}
