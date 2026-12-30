using System.Numerics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Styling;
using Avalonia.Threading;
using HikariHopper.Core;
using HikariHopper.Views.Controls;
using static HikariHopper.Views.InspectorParts;

namespace HikariHopper.Views;

/// <summary>
/// What a map says of itself, in the Inspector while it's picked in the project's tree: its name and parent, its flags, the
/// boxes its entities are in and it's loaded from, which can be worked out from what's in it; and folded away, its
/// dictionaries of collisions and what made it.
/// </summary>
internal sealed class MapProperties : DockPanel
{
    // How wide a name's field is: they're long.
    private const double Wide = 200;

    private readonly TextBlock title = Line(Ui.Theme.MonoFont, Ui.Theme.FontSize, Ui.Theme.Text, Avalonia.Media.FontWeight.Bold);
    private readonly TextBlock content = Line(Ui.Theme.MonoFont, Ui.Theme.SmallFontSize, Ui.Theme.TextRow);
    private readonly TextBlock problem = Text("");
    private readonly LucideIcon eye;
    private readonly StackPanel flags = new() { Margin = new Thickness(0, 4, 0, 0) };
    private readonly List<(MapFlag Flag, SquareCheckBox Box)> checks = [];

    // The corners of the two boxes: what its entities are in, then where it's loaded from.
    private readonly ScrubField[] corners = new ScrubField[12];
    private readonly StackPanel physics = new() { Spacing = 4 };
    private readonly InspectorFold physicsFold, blockFold;
    private readonly KeptTextField[] block;

    public MapProperties()
    {
        Frame = Button("Go to it", () => FrameRequested?.Invoke());
        Hide = Button("Hide", () => HideRequested?.Invoke());
        Panel hide = With(Hide, "eye");
        eye = (LucideIcon)hide.Children[1];
        DockPanel header = Header("hh-ymap", Ui.Theme.InkMap, title, Line(Ui.Theme.MonoFont, Ui.Theme.SmallFontSize, Ui.Theme.TextDim, text: "Map Data"), With(Frame, "focus"), hide);

        Name = Kept("Name", name => Shown is { } shown ? NameProblem?.Invoke(shown.Map, name) : null);
        Name.Edited += name => Tell((map, _) => Renamed?.Invoke(map, name));
        problem.Foreground = Ui.Theme.Error;
        problem.Margin = new Thickness(0, 4, 0, 0);
        problem.IsVisible = false;
        Name.ProblemChanged += wrong => (problem.Text, problem.IsVisible) = (wrong ?? "", wrong is not null);
        Parent = Kept("Parent", NameWrong);
        Parent.PlaceholderText = "None";
        ThemedToolTip.Set(Parent, "The map with the low-detail models of its entities.");
        Parent.Edited += name => Edit(values => values with { Parent = name.Length == 0 ? 0 : HashOf!(name) });

        Recalculate = new ChromeToolButton { Text = "Recalculate", Bordered = false, Width = 84, Height = 22, FontSize = Ui.Theme.SmallFontSize, CornerRadius = Ui.Theme.InnerCorner, HorizontalAlignment = HorizontalAlignment.Right };
        ThemedToolTip.Set(Recalculate, "Works both out from what’s in the map, now and each time it’s saved.");
        AutomationProperties.SetName(Recalculate, "Recalculate the extents");
        Recalculate.Click += (_, _) => Edit(values => values with { Extents = MapExtents.Measured });
        TextBlock entities = Section("ENTITIES EXTENTS");
        var measured = new Panel { Margin = new Thickness(0, 16, 0, 2), Children = { entities, Recalculate } };
        entities.Margin = default;

        physicsFold = new InspectorFold("Physics Dictionaries", physics);
        block =
        [
            Said("Name", (values, text) => values with { Name = text }), Said("Owner", (values, text) => values with { Owner = text }),
            Said("Exported By", (values, text) => values with { ExportedBy = text }), Said("Time", (values, text) => values with { Time = text }),
        ];
        var said = new StackPanel();
        foreach (KeptTextField field in block)
            said.Children.Add(Row(AutomationProperties.GetName(field)!, field, 180));
        blockFold = new InspectorFold("Block", said);
        physicsFold.Margin = new Thickness(0, 16, 0, 0);

        Children.Add(new Border { [DockProperty] = Dock.Top, Child = header, Height = HeaderHeight, Padding = HeaderPadding, BorderBrush = Ui.Theme.BorderHard, BorderThickness = new Thickness(0, 0, 0, 1) });
        Children.Add(Scroller(new StackPanel
        {
            Children =
            {
                Section("MAP"),
                Row("Name", Name, Wide),
                problem,
                Row("Parent", Parent, Wide),
                Row("Content", Well(content), Wide),
                flags,
                measured,
                Caption("Min"), Corner(0, "Entities min"),
                Caption("Max"), Corner(3, "Entities max"),
                Section("STREAMING EXTENTS"),
                Caption("Min"), Corner(6, "Streaming min"),
                Caption("Max"), Corner(9, "Streaming max"),
                physicsFold,
                blockFold,
            },
        }));
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
    }

    /// <summary>A map was given another name.</summary>
    public event Action<EditedMap, string>? Renamed;

    /// <summary>What a map says of itself is to be another.</summary>
    public event Action<EditedMap, MapValues>? Edited;

    /// <summary>Asks for the map to be gone to.</summary>
    public event Action? FrameRequested;

    /// <summary>Asks for the map to be hidden, or shown again.</summary>
    public event Action? HideRequested;

    /// <summary>The keyboard goes back to the world.</summary>
    public event Action? Left;

    /// <summary>What's wrong with a name for a map.</summary>
    public Func<EditedMap, string, string?>? NameProblem { get; set; }

    /// <summary>What a name is known by in a file, and the name of what is.</summary>
    public Func<string, uint>? HashOf { get; set; }

    /// <inheritdoc cref="HashOf"/>
    public Func<uint, string>? NameOf { get; set; }

    internal ChromeToolButton Frame { get; }

    internal ChromeToolButton Hide { get; }

    internal ChromeToolButton Recalculate { get; }

    internal new KeptTextField Name { get; }

    internal new KeptTextField Parent { get; }

    /// <summary>What it says is in the map.</summary>
    internal string Content => content.Text ?? "";

    /// <summary>The fields of its dictionaries of collisions, the last to add one.</summary>
    internal IReadOnlyList<KeptTextField> Physics => [.. physics.Children.Select(row => (KeptTextField)((Panel)row).Children[0])];

    /// <summary>The fields of what made it: name, owner, exported by and time.</summary>
    internal IReadOnlyList<KeptTextField> Block => block;

    internal SquareCheckBox FlagBox(string name) => checks.Single(entry => entry.Flag.Name == name).Box;

    /// <summary>A corner's number: of the entities' box or the streaming one's, its least or most, along X, Y or Z.</summary>
    internal ScrubField Field(bool streaming, bool most, int axis) => corners[(streaming ? 6 : 0) + (most ? 3 : 0) + axis];

    /// <summary>The map shown, and what it says; null for none.</summary>
    internal (EditedMap Map, MapSheet Sheet)? Shown { get; private set; }

    /// <summary>Takes the flags a game's maps have.</summary>
    public void Use(MapFormat? format)
    {
        flags.Children.Clear();
        checks.Clear();
        foreach (MapFlag flag in format?.OwnFlags ?? [])
        {
            var box = new SquareCheckBox { Text = flag.Name, Height = 26, Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch };
            ThemedToolTip.Set(box, flag.Tip);
            box.Click += (_, _) => Edit(values => values with { Flags = values.Flags ^ flag.Bit });
            box.AddHandler(PointerReleasedEvent, (_, _) => Dispatcher.UIThread.Post(() => Left?.Invoke()), RoutingStrategies.Bubble, handledEventsToo: true);
            flags.Children.Add(box);
            checks.Add((flag, box));
        }
    }

    /// <summary>Shows a map; null for none.</summary>
    public void Show(EditedMap? map, MapSheet? sheet)
    {
        if (map is null || sheet is null)
        {
            Shown = null;
            return;
        }
        // What's typed of another map's isn't this one's.
        if (Shown is var (before, _) && before != map)
            FinishTyping();
        Shown = (map, sheet);
        MapValues values = sheet.Values;
        title.Text = map.Name;
        ThemedToolTip.Set(title, map.Name);
        eye.IconName = map.Hidden ? "eye-off" : "eye";
        ThemedToolTip.Set(Hide, map.Hidden ? "Show" : "Hide");
        AutomationProperties.SetName(Hide, map.Hidden ? "Show" : "Hide");
        Name.Value = map.Name;
        // The game knows its own by their names.
        Name.IsEnabled = map.Game is null;
        Name.Opacity = Name.IsEnabled ? 1 : .5;
        Parent.Value = values.Parent == 0 ? "" : NameOf!(values.Parent);
        content.Text = sheet.Content.Count > 0 ? string.Join(", ", sheet.Content) : "Nothing";
        ThemedToolTip.Set(content, content.Text);
        foreach (var (flag, box) in checks)
            box.IsChecked = (values.Flags & flag.Bit) != 0;
        for (int i = 0; i < corners.Length; i++)
            if (!corners[i].Typing && !corners[i].Dragging)
                corners[i].Value = CornerOf(values, i / 3)[i % 3];
        Recalculate.IsEnabled = values.Extents != MapExtents.Measured;
        Recalculate.Opacity = Recalculate.IsEnabled ? 1 : .5;
        physicsFold.Note = values.Physics.Count.ToString("N0", System.Globalization.CultureInfo.CurrentCulture);
        ShowPhysics(values.Physics);
        foreach (var (field, text) in block.Zip([values.Block.Name, values.Block.Owner, values.Block.ExportedBy, values.Block.Time]))
            field.Value = text;
        blockFold.Note = values.Block.ExportedBy;
    }

    /// <summary>Ends what's being typed, keeping it.</summary>
    internal void FinishTyping()
    {
        foreach (ScrubField field in corners.Where(field => field.Typing))
            field.FinishTyping(keep: true);
        foreach (KeptTextField field in Texts)
            field.Finish();
    }

    /// <summary>Opens or folds its dictionaries or its block, as a click on the heading does.</summary>
    internal void SetOpen(string section, bool open) => (section == "Block" ? blockFold : physicsFold).IsOpen = open;

    private KeptTextField[] Texts => [Name, Parent, .. Physics, .. block];

    // A row for each dictionary, with a button that takes it out, and one more to add another.
    private void ShowPhysics(IReadOnlyList<uint> names)
    {
        while (physics.Children.Count > names.Count + 1)
            physics.Children.RemoveAt(physics.Children.Count - 1);
        while (physics.Children.Count < names.Count + 1)
        {
            int at = physics.Children.Count;
            KeptTextField field = Kept("Physics dictionary", NameWrong);
            field.PlaceholderText = "Add…";
            field.Edited += name => Edit(values =>
            {
                List<uint> now = [.. values.Physics];
                if (name.Length == 0)
                    now.RemoveAt(at);
                else if (at < now.Count)
                    now[at] = HashOf!(name);
                else
                    now.Add(HashOf!(name));
                return values with { Physics = [.. now.Distinct()] };
            });
            ChromeToolButton remove = Button("Take it out", () => Edit(values => values with { Physics = [.. values.Physics.Where((_, i) => i != at)] }));
            (remove.Width, remove.Height) = (22, 22);
            Panel mark = With(remove, "x");
            ((LucideIcon)mark.Children[1]).Width = ((LucideIcon)mark.Children[1]).Height = 12;
            (mark.HorizontalAlignment, mark.VerticalAlignment, mark.Margin) = (HorizontalAlignment.Right, VerticalAlignment.Center, new Thickness(0, 0, 2, 0));
            field.TrailingSpace = 18;
            physics.Children.Add(new Panel { Children = { field, mark } });
        }
        for (int i = 0; i <= names.Count; i++)
        {
            var row = (Panel)physics.Children[i];
            ((KeptTextField)row.Children[0]).Value = i < names.Count ? NameOf!(names[i]) : "";
            row.Children[1].IsVisible = i < names.Count;
        }
    }

    private void Tell(Action<EditedMap, MapSheet> tell)
    {
        if (Shown is var (map, sheet))
            tell(map, sheet);
    }

    private void Edit(Func<MapValues, MapValues> change) => Tell((map, sheet) => Edited?.Invoke(map, change(sheet.Values)));

    // Names as the game's files have them; one that isn't known, by its hash.
    private static string? NameWrong(string name) =>
        name.All(letter => char.IsAsciiLetterOrDigit(letter) || letter is '_' or '-' or '@' or '+' or '.' or '!') ? null : "It can’t have this name";

    private static KeptTextField Kept(string label, Func<string, string?>? check = null)
    {
        var field = new KeptTextField { Height = 26, CornerRadius = Ui.Theme.InnerCorner, FontFamily = Ui.Theme.MonoFont, FontSize = Ui.Theme.SmallFontSize, Foreground = Ui.Theme.TextRow, Check = check };
        AutomationProperties.SetName(field, label);
        return field;
    }

    private KeptTextField Said(string label, Func<MapBlock, string, MapBlock> change)
    {
        KeptTextField field = Kept(label);
        field.Edited += text => Edit(values => values with { Block = change(values.Block, text) });
        return field;
    }

    private static Vector3 CornerOf(MapValues values, int corner) => corner switch
    {
        0 => values.Entities.Min,
        1 => values.Entities.Max,
        2 => values.Streaming.Min,
        _ => values.Streaming.Max,
    };

    private Grid Corner(int first, string label)
    {
        for (int axis = 0; axis < 3; axis++)
        {
            int at = first + axis;
            string letter = "XYZ"[axis..(axis + 1)];
            var field = corners[at] = new ScrubField([(letter, ObjectProperties.AxisInks[axis])], "0.00", .5f) { Height = 26 };
            AutomationProperties.SetName(field, $"{label} {letter}");
            // Dragged, only the number changes until it's let go of.
            float? to = null;
            field.Edited += (value, _) => to = value;
            field.Ended += () =>
            {
                if (to is { } number)
                    Edit(values => Typed(values, at, number));
                to = null;
            };
        }
        return Fields(corners[first..(first + 3)]);
    }

    private static MapValues Typed(MapValues values, int at, float number)
    {
        Vector3[] all = [values.Entities.Min, values.Entities.Max, values.Streaming.Min, values.Streaming.Max];
        all[at / 3][at % 3] = number;
        return values with { Extents = MapExtents.Typed, Entities = new(all[0], all[1]), Streaming = new(all[2], all[3]) };
    }

    // Tab goes on to the next number, open to type over; Enter and Escape give the keyboard back to the world.
    private void OnKey(object? sender, KeyEventArgs e)
    {
        int at = Array.FindIndex(corners, field => field.Typing);
        if (e.Key == Key.Tab && at >= 0)
        {
            corners[at].FinishTyping(keep: true);
            corners[(at + (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? corners.Length - 1 : 1)) % corners.Length].StartTyping();
            e.Handled = true;
        }
        else if (e.Key is Key.Enter or Key.Escape && (at >= 0 || Texts.Any(field => field.IsKeyboardFocusWithin && field.Problem is null)))
        {
            Dispatcher.UIThread.Post(() => Left?.Invoke());
        }
    }
}
