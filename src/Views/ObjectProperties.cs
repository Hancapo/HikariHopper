using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Hikari;
using HikariHopper.Core;
using static Hikari.InspectorParts;
using static HikariHopper.Views.MapParts;

namespace HikariHopper.Views;

/// <summary>A number of an object's in the Inspector.</summary>
internal enum ObjectField
{
    PositionX,
    PositionY,
    PositionZ,
    RotationX,
    RotationY,
    RotationZ,
    ScaleXY,
    ScaleZ,
    Distance,
    Natural,
    Artificial,
    ChildDistance,
    Tint,
}

/// <summary>
/// What the Inspector shows: of one object, or of several the numbers they share. A number that isn't in
/// <paramref name="Numbers"/> isn't known, or isn't the same for all of them.
/// </summary>
/// <param name="Name">The object's name, or how many there are.</param>
/// <param name="Where">The map it's in.</param>
internal sealed record ObjectSheet(string Name, string Where, IReadOnlyDictionary<ObjectField, float> Numbers)
{
    /// <summary>Its level of detail; empty when it isn't known.</summary>
    public string Level { get; init; } = "";

    /// <summary>What takes its place from afar, by name; null for nothing.</summary>
    public string? Parent { get; init; }

    /// <summary>Whether the game scales it: it keeps some at their own size.</summary>
    public bool Scales { get; init; } = true;

    /// <summary>Whether it's in a map that can be changed: one that isn't is only moved to look at.</summary>
    public bool InMap { get; init; } = true;

    /// <summary>The flags all of them have, and those any has: every one while they aren't known.</summary>
    public (uint All, uint Any) Flags { get; init; } = (0, uint.MaxValue);

    /// <summary>How much it matters (<see cref="MapFormat.Priorities"/>); null when it isn't known, or the same for all.</summary>
    public int? Priority { get; init; }

    /// <summary>Whether the game can leave it out: nothing takes its place from afar, or it already says so.</summary>
    public bool CanBeOptional { get; init; }

    /// <summary>Whether it takes the place of others from afar.</summary>
    public bool HasChildren { get; init; }

    /// <summary>The number its map tells it from its other objects by; of one alone.</summary>
    public uint? Guid { get; init; }

    /// <summary>The tints its model has.</summary>
    public ObjectTints Tints { get; init; } = ObjectTints.None;

    /// <summary>What else it has, as it's called.</summary>
    public IReadOnlyList<string> Extensions { get; init; } = [];
}

/// <summary>
/// The Inspector, down the world's right side. Of the selected object: its name and map, with going to it, another like
/// it and deleting it; where it stands, how it's turned and scaled; its levels of detail and the light it takes; and
/// folded away, its flags and extensions. A number is dragged sideways or typed, Tab going to the next one. With several
/// selected a number is shown when they share it, and typed, it's all of theirs. With none, a map picked in the
/// project's tree is shown (<see cref="Map"/>), or the world itself (<see cref="World"/>).
/// </summary>
internal sealed class ObjectProperties : Border
{
    internal const double PanelWidth = 296;

    // The flags' number, as wide as the other fields.
    private const double FlagsWidth = 142;

    private static readonly IBrush XInk = new SolidColorBrush(Color.Parse("#E5534B"));
    private static readonly IBrush YInk = new SolidColorBrush(Color.Parse("#7BC96F"));
    private static readonly IBrush ZInk = new SolidColorBrush(Color.Parse("#5E8BD0"));

    /// <summary>The colours of the letters X, Y and Z before a value.</summary>
    internal static IReadOnlyList<IBrush> AxisInks { get; } = [XInk, YInk, ZInk];

    private readonly Dictionary<ObjectField, ScrubField> fields = [];
    private readonly TextBlock name = Line(Hikari.Theme.MonoFont, Hikari.Theme.FontSize, Hikari.Theme.Text, FontWeight.Bold);
    private readonly TextBlock where = Line(Hikari.Theme.MonoFont, Hikari.Theme.SmallFontSize, Hikari.Theme.TextDim);
    private readonly TextBlock level = Line(Hikari.Theme.MonoFont, Hikari.Theme.SmallFontSize, Hikari.Theme.TextRow);
    private readonly TextBlock parent = Line(Hikari.Theme.MonoFont, Hikari.Theme.SmallFontSize, Hikari.Theme.TextRow);
    private readonly LucideIcon parentIcon = Icon("hh-low-detail", 13);
    private readonly Border parentWell;
    private readonly Control body, mapped, guidRow;
    private readonly TextBlock unmapped, none;

    private readonly InspectorFold flagsFold, extensionsFold;

    // The flags, as a game's maps have them: a switch for each place, a check box for each other flag.
    private readonly StackPanel flagRows = new();
    private readonly List<(MapFlagPlace Place, SegmentedSwitch Switch)> places = [];
    private readonly List<(MapFlag Flag, SquareCheckBox Box)> checks = [];
    private MapFlags known = MapFlags.None;
    private bool exact;
    private readonly StackPanel extensions = new() { Spacing = 4 };

    public ObjectProperties()
    {
        Width = PanelWidth;
        Background = Hikari.Theme.SidebarBg;
        ClipToBounds = true;
        AutomationProperties.SetName(this, "Inspector");
        Map.Left += () => Left?.Invoke();
        Part.Left += () => Left?.Invoke();
        World.Left += () => Left?.Invoke();

        Frame = Button("Go to it", () => FrameRequested?.Invoke());
        Copy = Button("Duplicate", () => CopyRequested?.Invoke());
        Delete = Button("Delete", () => DeleteRequested?.Invoke());
        var header = new Border
        {
            Height = HeaderHeight,
            Padding = HeaderPadding,
            BorderBrush = Hikari.Theme.BorderHard,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = Header("box", Hikari.Theme.InkModel, name, where, With(Frame, "focus"), With(Copy, "hh-duplicate"), With(Delete, "trash-2")),
        };
        DockPanel.SetDock(header, Dock.Top);

        parentIcon.HorizontalAlignment = HorizontalAlignment.Right;
        parentWell = Well(new Panel { Children = { parent, parentIcon } });
        parentWell.PointerPressed += (_, e) =>
        {
            if (!parentIcon.IsVisible || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;
            ParentRequested?.Invoke();
            e.Handled = true;
        };
        FlagsValue = Whole("Flags value", "All its flags as one number, to copy or paste. Those that say how the map is put together (1, 8, 16 and 64) stay as they are.", number =>
            ValuesEdited?.Invoke(values => values with { Flags = number & ~known.Kept | values.Flags & known.Kept }));
        FlagsValue.TrailingSpace = 18;
        ChromeToolButton copyFlags = Button("Copy", () => _ = Infrastructure.AppServices.Clipboard.SetTextAsync(FlagsValue.Text ?? ""));
        (copyFlags.Width, copyFlags.Height) = (22, 22);
        Panel copyMark = With(copyFlags, "copy");
        ((LucideIcon)copyMark.Children[1]).Width = ((LucideIcon)copyMark.Children[1]).Height = 13;
        (copyMark.HorizontalAlignment, copyMark.VerticalAlignment, copyMark.Margin) = (HorizontalAlignment.Right, VerticalAlignment.Center, new Thickness(0, 0, 2, 0));
        flagsFold = new InspectorFold("Flags", flagRows, new Panel { Width = FlagsWidth, Height = 26, VerticalAlignment = VerticalAlignment.Center, Cursor = new Cursor(StandardCursorType.Ibeam), Children = { FlagsValue, copyMark } });

        Priority = new FlatComboBox { Height = 26, FontSize = Hikari.Theme.SmallFontSize, HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(Priority, "Priority");
        ThemedToolTip.Set(Priority, "The game can leave an optional object out, the low ones first. Only one with no low-detail parent can be optional.");
        Priority.Activated += (_, index) => ValuesEdited?.Invoke(values => values with { Priority = index });
        Priority.DropDownClosed += (_, _) => Left?.Invoke();
        Guid = Whole("GUID", "The number its map tells it from its other objects by.", number => ValuesEdited?.Invoke(values => values with { Guid = number }));
        extensionsFold = new InspectorFold("Extensions", extensions);
        flagsFold.Margin = new Thickness(0, 16, 0, 0);
        TextBlock tintHeading = Section("TINT");
        Tint.Picked += value => ValuesEdited?.Invoke(values => values with { Tint = value });
        Tint.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty)
                tintHeading.IsVisible = Tint.IsVisible;
        };
        Tint.IsVisible = tintHeading.IsVisible = false;
        mapped = new StackPanel
        {
            Children =
            {
                Section("LOD"),
                Row("LOD Level", Well(level)),
                Row("LOD Distance", Number(ObjectField.Distance, "LOD Distance", "0.##", 1, " m", tip: "How far it’s seen from.")),
                Row("Child LOD Distance", Number(ObjectField.ChildDistance, "Child LOD Distance", "0.##", 1, " m", tip: "Nearer than this, the objects it takes the place of are seen instead of it.", limits: (0, 30000))),
                Row("Parent", parentWell),
                Row("Priority", Priority),
                Section("AMBIENT"),
                Row("Ambient Occlusion", Number(ObjectField.Natural, "Ambient Occlusion", "0", 1, range: (0, 255), tip: "How much natural light it takes, 0 to 255. At 255 the game works it out from where it stands.")),
                Row("Artificial AO", Number(ObjectField.Artificial, "Artificial AO", "0", 1, range: (0, 255), tip: "How much artificial light it takes, 0 to 255. Used when the ambient occlusion is below 255.")),
                tintHeading,
                Tint,
                flagsFold,
                extensionsFold,
            },
        };
        unmapped = Text("It isn’t in a map that can be changed: moving it is only to look, and isn’t saved.");
        unmapped.Margin = new Thickness(0, 18, 0, 0);
        guidRow = Row("GUID", Guid);
        ScrollViewer scroller = Scroller(new StackPanel
        {
            Children =
            {
                Section("ENTITY"),
                guidRow,
                Caption("Position"),
                Fields(Axis(ObjectField.PositionX, "Position X", "0.00", .05f, ("X", XInk)), Axis(ObjectField.PositionY, "Position Y", "0.00", .05f, ("Y", YInk)),
                    Axis(ObjectField.PositionZ, "Position Z", "0.00", .05f, ("Z", ZInk))),
                Caption("Rotation"),
                Fields(Axis(ObjectField.RotationX, "Rotation X", "0.0", .5f, ("X", XInk)), Axis(ObjectField.RotationY, "Rotation Y", "0.0", .5f, ("Y", YInk)),
                    Axis(ObjectField.RotationZ, "Rotation Z", "0.0", .5f, ("Z", ZInk))),
                Caption("Scale"),
                Fields(Axis(ObjectField.ScaleXY, "Scale X and Y", "0.00", .005f, ("X", XInk), ("Y", YInk)), Axis(ObjectField.ScaleZ, "Scale Z", "0.00", .005f, ("Z", ZInk))),
                mapped,
                unmapped,
            },
        });
        body = new DockPanel { Children = { header, scroller } };
        none = Text("Select an object or a map to see and change what it has.");
        none.Margin = new Thickness(14, 14);
        World.IsVisible = false;
        Child = new Panel { Children = { body, Map, Part, World, none } };

        // Tab goes on to the next number, open to type over; Enter and Escape give the keyboard back to the world.
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        foreach (Control field in new Control[] { Priority, Guid }.Concat(fields.Values))
            field.PropertyChanged += (_, e) =>
            {
                if (e.Property == IsEnabledProperty)
                    field.Opacity = field.IsEnabled ? 1 : .5;
            };
        Show(null);
    }

    /// <summary>A number is another: as it's dragged, and once typed.</summary>
    public event Action<ObjectField, float>? Edited;

    /// <summary>A drag or typing ended: what it did is to be kept.</summary>
    public event Action? Ended;

    /// <summary>Something else its map says of it is another: what to change in the values of each object selected.</summary>
    public event Action<Func<ObjectValues, ObjectValues>>? ValuesEdited;

    /// <summary>Asks for what's selected to be gone to.</summary>
    public event Action? FrameRequested;

    /// <summary>Asks for another like what's selected.</summary>
    public event Action? CopyRequested;

    /// <summary>Asks for what's selected to be deleted.</summary>
    public event Action? DeleteRequested;

    /// <summary>Asks for what takes the selected object's place from afar to be selected.</summary>
    public event Action? ParentRequested;

    /// <summary>The keyboard goes back to the world.</summary>
    public event Action? Left;

    internal ChromeToolButton Frame { get; }

    internal ChromeToolButton Copy { get; }

    internal ChromeToolButton Delete { get; }

    /// <summary>All the flags, as one number.</summary>
    internal WholeNumberField FlagsValue { get; }

    /// <summary>How much the object matters.</summary>
    internal FlatComboBox Priority { get; }

    internal WholeNumberField Guid { get; }

    /// <summary>What's shown of a map, with one picked and no object.</summary>
    internal MapProperties Map { get; } = new();

    /// <summary>What's shown of something in a map that isn't an object, with that picked.</summary>
    internal PartProperties Part { get; } = new();

    /// <summary>What's shown of the world itself, with nothing picked, for a game whose world has weathers.</summary>
    internal WorldProperties World { get; } = new();

    /// <summary>The tints it can take: not shown when there's nothing to choose.</summary>
    internal TintBoxes Tint { get; } = new() { Margin = new Thickness(-3, 3, -3, 0) };

    /// <summary>The switch of a place it's seen in: shown, hidden or only there.</summary>
    internal SegmentedSwitch PlaceSwitch(string name) => places.Single(entry => entry.Place.Name == name).Switch;

    /// <summary>The check box of a flag.</summary>
    internal SquareCheckBox FlagBox(string name) => checks.Single(entry => entry.Flag.Name == name || entry.Flag.Exact == name).Box;

    /// <summary>Opens or folds the flags or the extensions, as a click on the heading does.</summary>
    internal void SetOpen(string section, bool open) => (section == "Flags" ? flagsFold : extensionsFold).IsOpen = open;

    /// <summary>What it shows now; null with nothing selected.</summary>
    internal ObjectSheet? Sheet { get; private set; }

    /// <summary>A number's field.</summary>
    internal ScrubField Field(ObjectField field) => fields[field];

    /// <summary>Ends what's being typed, keeping it: something else is about to be selected, or done to what is.</summary>
    internal void FinishTyping()
    {
        foreach (ScrubField field in fields.Values.Where(field => field.Typing).ToArray())
            field.FinishTyping(keep: true);
        FlagsValue.Finish();
        Guid.Finish();
        Map.FinishTyping();
        Part.FinishTyping();
    }

    /// <summary>Takes the flags and priorities a game's maps have, by the names the user wants them to have.</summary>
    public void Use(MapFormat? format)
    {
        if (ReferenceEquals(known, format?.Flags ?? MapFlags.None) && exact == WorldToolSettings.ExactFlags)
            return;
        exact = WorldToolSettings.ExactFlags;
        Map.Use(format);
        Part.Rename();
        known = format?.Flags ?? MapFlags.None;
        flagRows.Children.Clear();
        places.Clear();
        checks.Clear();
        if (exact)
        {
            foreach (MapFlag flag in known.All)
                Check(flag);
        }
        if (!exact && known.Places.Count > 0)
            Heading("Visibility");
        foreach (MapFlagPlace place in exact ? [] : known.Places)
        {
            var choice = new SegmentedSwitch
            {
                Height = 26, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right,
                Sides = { Side("Shown"), Side("Hidden"), Side("Only") },
            };
            choice.SideRequested += (_, side) =>
            {
                uint on = side switch { 1 => place.Hidden, 2 => place.Only, _ => 0 };
                SetFlags(on, (place.Hidden | place.Only) & ~on);
            };
            var row = new Grid { Height = 26, Margin = new Thickness(0, 6, 0, 0), Background = Brushes.Transparent };
            TextBlock label = Line(Hikari.Theme.UiFont, Hikari.Theme.FontSize, Hikari.Theme.TextDim);
            label.Text = place.Name;
            row.Children.Add(label);
            row.Children.Add(choice);
            ThemedToolTip.Set(row, place.Tip);
            flagRows.Children.Add(row);
            places.Add((place, choice));

            SwitchSide Side(string text) => new() { Text = text, Width = 56, Label = $"{place.Name}: {text}", ToolTip = place.Tip };
        }
        foreach (MapFlagGroup group in exact ? [] : known.Groups)
        {
            Heading(group.Name);
            foreach (MapFlag flag in group.Flags)
                Check(flag);
        }
        // Clicked, they leave the keyboard with the world, as the panel's buttons do; reached with it, they keep it.
        foreach (Control control in places.Select(entry => (Control)entry.Switch).Concat(checks.Select(entry => entry.Box)))
            control.AddHandler(PointerReleasedEvent, (_, _) => Dispatcher.UIThread.Post(() => Left?.Invoke()), RoutingStrategies.Bubble, handledEventsToo: true);
        flagsFold.IsVisible = known != MapFlags.None;
        Priority.ItemsSource = format?.Priorities.Select(name => new FlatComboOption(name)).ToArray();

        void Heading(string name)
        {
            TextBlock heading = Section(name.ToUpperInvariant());
            if (flagRows.Children.Count == 0)
                heading.Margin = new Thickness(0, 6, 0, 2);
            flagRows.Children.Add(heading);
        }

        void Check(MapFlag flag)
        {
            SquareCheckBox box = CheckOf(flag, exact);
            // One that only some of them have goes on for all.
            box.Click += (_, _) =>
            {
                bool on = (Sheet?.Flags.All & flag.Bit) == 0;
                box.IsChecked = on;
                SetFlags(on ? flag.Bit : 0, on ? 0 : flag.Bit);
            };
            flagRows.Children.Add(box);
            checks.Add((flag, box));
        }
    }

    private void SetFlags(uint on, uint off) => ValuesEdited?.Invoke(values => values with { Flags = values.Flags & ~off | on });

    /// <summary>Shows a map; none says what to pick.</summary>
    public void Show(EditedMap map, MapSheet sheet)
    {
        Show(null);
        Map.Show(map, sheet);
        (Map.IsVisible, none.IsVisible) = (true, false);
    }

    /// <summary>Shows something in a map that isn't an object.</summary>
    public void Show(EditedMap map, MapPart part, string name, IReadOnlyList<PartField> fields)
    {
        Show(null);
        Part.Show(map, part, name, fields);
        (Part.IsVisible, none.IsVisible) = (true, false);
    }

    /// <summary>Shows the world itself, in one of its weathers, with the groups of maps left out of it.</summary>
    public void Show(string edition, IReadOnlyList<WorldWeather> weathers, string? now, IReadOnlyList<WorldMapGroup> maps)
    {
        Show(null);
        World.Show(edition, weathers, now, maps);
        (World.IsVisible, none.IsVisible) = (true, false);
    }

    /// <summary>Shows an object, or several; none says what to pick.</summary>
    public void Show(ObjectSheet? sheet)
    {
        Sheet = sheet;
        if (sheet is not null)
        {
            Map.Show(null, null);
            Part.Show(null, null);
        }
        body.IsVisible = sheet is not null;
        Map.IsVisible = Part.IsVisible = World.IsVisible = false;
        none.IsVisible = sheet is null;
        if (sheet is null)
            return;
        name.Text = sheet.Name;
        where.Text = sheet.Where;
        ThemedToolTip.Set(name, sheet.Name);
        where.IsVisible = sheet.Where.Length > 0;
        foreach (var (field, box) in fields)
        {
            // What's being typed or dragged is the field's own.
            if (box.Typing || box.Dragging)
                continue;
            bool known = sheet.Numbers.TryGetValue(field, out float value);
            if (known)
                box.Value = value;
            box.Mixed = !known;
        }
        fields[ObjectField.ScaleXY].IsEnabled = fields[ObjectField.ScaleZ].IsEnabled = sheet.Scales;
        level.Text = sheet.Level.Length > 0 ? sheet.Level : "–";
        parent.Text = sheet.Parent ?? "None";
        parent.Foreground = sheet.Parent is null ? Hikari.Theme.TextFaint : Hikari.Theme.TextRow;
        parentIcon.IsVisible = sheet.Parent is not null;
        parentWell.Cursor = sheet.Parent is null ? null : new Cursor(StandardCursorType.Hand);
        ThemedToolTip.Set(parentWell, sheet.Parent is null ? "" : $"Select {sheet.Parent}");
        (uint all, uint any) = sheet.Flags;
        foreach (var (place, choice) in places)
            choice.SelectedIndex = ((all ^ any) & (place.Hidden | place.Only)) != 0 ? -1 : (all & place.Hidden) != 0 ? 1 : (all & place.Only) != 0 ? 2 : 0;
        foreach (var (flag, box) in checks)
            box.IsChecked = (all & flag.Bit) != 0 ? true : (any & flag.Bit) != 0 ? null : false;
        FlagsValue.Value = all == any ? all : null;
        Priority.SelectedIndex = sheet.Priority ?? -1;
        Priority.IsEnabled = sheet.CanBeOptional;
        fields[ObjectField.ChildDistance].IsEnabled = sheet.HasChildren;
        Tint.IsVisible = sheet.Tints.Choices.Count > 1;
        if (Tint.IsVisible)
            Tint.Show(sheet.Tints, sheet.Numbers.TryGetValue(ObjectField.Tint, out float tint) ? (uint)tint : null);
        Guid.Value = sheet.Guid;
        Guid.IsEnabled = sheet.Guid is not null;
        guidRow.IsVisible = sheet.InMap;
        extensionsFold.IsVisible = sheet.Extensions.Count > 0;
        extensionsFold.Note = sheet.Extensions.Count.ToString(CultureInfo.CurrentCulture);
        if (!extensions.Children.Select(child => child.Tag as string).SequenceEqual(sheet.Extensions))
        {
            extensions.Children.Clear();
            extensions.Children.AddRange(sheet.Extensions.Select(Extension));
        }
        mapped.IsVisible = Copy.IsEnabled = Delete.IsEnabled = sheet.InMap;
        unmapped.IsVisible = !sheet.InMap;
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Escape && (FlagsValue.IsKeyboardFocusWithin || Guid.IsKeyboardFocusWithin))
        {
            Dispatcher.UIThread.Post(() => Left?.Invoke());
            return;
        }
        ScrubField[] order = [.. fields.OrderBy(entry => entry.Key).Select(entry => entry.Value).Where(field => field.IsEffectivelyVisible && field.IsEffectivelyEnabled)];
        if (Array.FindIndex(order, field => field.Typing) is not (>= 0 and var at))
            return;
        if (e.Key == Key.Tab)
        {
            order[at].FinishTyping(keep: true);
            order[(at + (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? order.Length - 1 : 1)) % order.Length].StartTyping();
            e.Handled = true;
        }
        else if (e.Key is Key.Enter or Key.Escape)
        {
            // Once the field has taken it.
            Dispatcher.UIThread.Post(() => Left?.Invoke());
        }
    }

    // ---------------- Its parts ----------------

    private ScrubField Axis(ObjectField field, string label, string pattern, float step, params (string Letter, IBrush Ink)[] axis) => Number(field, label, pattern, step, axis: axis);

    private ScrubField Number(ObjectField field, string label, string pattern, float step, string unit = "", string tip = "", (string Letter, IBrush Ink)[]? axis = null, (float, float)? range = null,
        (float, float)? limits = null)
    {
        var box = new ScrubField(axis ?? [], pattern, step, unit, range) { Height = 26, Limits = limits };
        AutomationProperties.SetName(box, label);
        if (tip.Length > 0)
            ThemedToolTip.Set(box, tip);
        box.Edited += (value, _) => Edited?.Invoke(field, value);
        box.Ended += () => Ended?.Invoke();
        fields[field] = box;
        return box;
    }

    private static Border Extension(string name)
    {
        TextBlock text = Line(Hikari.Theme.MonoFont, Hikari.Theme.SmallFontSize, Hikari.Theme.TextRow);
        text.Text = name;
        LucideIcon mark = Icon("puzzle", 13);
        mark.Margin = new Thickness(0, 0, 8, 0);
        return new Border
        {
            Tag = name, Height = 26, Padding = new Thickness(8, 0), CornerRadius = Hikari.Theme.InnerCorner, Background = Hikari.Theme.InsetBg,
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { mark, text } },
        };
    }
}
