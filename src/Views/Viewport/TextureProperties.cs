using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using HikariHopper.Core;
using HikariHopper.ViewModels;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

/// <summary>What uses a texture on a model: a shader's parts, by index, and what it is to them ("Diffuse").</summary>
internal sealed record TextureUse(string Shader, string Role, IReadOnlyList<int> Parts);

/// <summary>
/// The properties of a texture a model carries: its picture, its size and format, what uses it, which a click goes to,
/// and what can be done with it. Of several, what they come to together.
/// </summary>
internal sealed class TextureProperties : DetailProperties
{
    private const double PictureHeight = 158;

    /// <summary>What the picture takes of the properties.</summary>
    internal const double PictureRoom = PictureHeight + 6;

    // As many uses as are listed; the rest are counted.
    private const int MostUses = 4;

    private readonly TextureViewerViewModel textures;
    private readonly Image image = new() { Stretch = Stretch.Uniform };
    private readonly Border picture;
    private readonly TextBlock size = Line(Ui.Theme.TextRow, Ui.Theme.MonoFont), bytes = Note();
    private readonly TextBlock format = Line(Ui.Theme.TextRow, Ui.Theme.MonoFont), mips = Note();
    private readonly StackPanel uses = new();
    private readonly Border actions;

    public TextureProperties(TextureViewerViewModel textures) : base("Texture", "Click a texture to see what uses it on the model. Double-click it to see it large.")
    {
        this.textures = textures;
        Icon.IconName = "image";
        picture = new Border
        {
            Height = PictureHeight, Margin = new Thickness(0, 2, 0, 4), CornerRadius = Ui.Theme.ControlCorner, ClipToBounds = true, Cursor = new Cursor(StandardCursorType.Hand),
            Child = new Panel { Children = { new TextureCheckerboard { CellSize = 10 }, image } },
        };
        AutomationProperties.SetName(picture, "Open large");
        PointerClick.Attach(picture, _ => LargeRequested?.Invoke());
        LargeButton = Button("maximize", "Open large  (Enter)", () => LargeRequested?.Invoke());
        ReplaceButton = Button("replace-image", "Replace from image…", () => _ = textures.ReplaceSelectedFromImage());
        RenameButton = Button("rename", "Rename…  (F2)", () => ToolRequested?.Invoke(TextureTool.Rename));
        ExtractButton = Button("extract", "Extract DDS…  (Ctrl+E)", () => _ = textures.ExtractSelected());
        RemoveButton = Button("remove", "Remove  (Del)", () => ToolRequested?.Invoke(TextureTool.Remove));
        actions = new Border
        {
            Height = 32, Padding = new Thickness(2), Margin = new Thickness(0, 6, 0, 0), CornerRadius = Ui.Theme.ControlCorner, Background = Ui.Theme.InsetBg,
            Child = new Avalonia.Controls.Primitives.UniformGrid { Rows = 1 },
        };
        Fill([
            picture,
            Lead("scaling", "Size", With(size, bytes)).Row,
            Lead("layers", "Format", With(format, mips)).Row,
            uses,
            actions,
        ]);
        textures.PropertyChanged += OnTexturesChanged;
        ShowUses([]);
        Show();
    }

    /// <summary>Asks for it to be shown large.</summary>
    public event Action? LargeRequested;

    /// <summary>Asks for a tool's dialog.</summary>
    public event Action<TextureTool>? ToolRequested;

    /// <summary>What uses it was clicked.</summary>
    public event Action<TextureUse>? UseRequested;

    internal ChromeToolButton LargeButton { get; }

    internal ChromeToolButton ReplaceButton { get; }

    internal ChromeToolButton RenameButton { get; }

    internal ChromeToolButton ExtractButton { get; }

    internal ChromeToolButton RemoveButton { get; }

    /// <summary>What it says; for tests.</summary>
    internal (string? Size, string? Bytes, string? Format, string? Mips) Said => (size.Text, bytes.Text, format.Text, mips.Text);

    /// <summary>What uses it, as listed.</summary>
    internal IReadOnlyList<TextureUse> Uses { get; private set; } = [];

    /// <summary>Whether its picture shows here: not while it's shown large.</summary>
    public bool PictureShown
    {
        set
        {
            picture.IsVisible = value;
            LargeButton.Sunken = !value;
        }
    }

    /// <summary>Lists what uses it on the model.</summary>
    public void ShowUses(IReadOnlyList<TextureUse> found)
    {
        Uses = found;
        uses.Children.Clear();
        if (found.Count == 0)
        {
            TextBlock nothing = Line(Ui.Theme.TextFaint, Ui.Theme.UiFont);
            nothing.Text = "Nothing on the model";
            uses.Children.Add(Lead("boxes", "Used by", nothing).Row);
        }
        for (int i = 0; i < Math.Min(found.Count, MostUses); i++)
        {
            TextureUse use = found[i];
            TextBlock shader = Line(Ui.Theme.Accent, Ui.Theme.UiFont), role = Note();
            (shader.Text, role.Text) = (use.Shader, use.Role);
            shader.Background = Brushes.Transparent;
            shader.HorizontalAlignment = HorizontalAlignment.Left;
            shader.Cursor = new Cursor(StandardCursorType.Hand);
            ThemedToolTip.Set(shader, use.Parts.Count == 1 ? "Go to the part drawn with it" : string.Create(CultureInfo.InvariantCulture, $"Go to the {use.Parts.Count:N0} parts drawn with it"));
            PointerClick.Attach(shader, _ => UseRequested?.Invoke(use));
            Control row = Lead(i == 0 ? "boxes" : "", i == 0 ? "Used by" : "", With(shader, role)).Row;
            row.Height = i == 0 ? 30 : 24;
            uses.Children.Add(row);
        }
        if (found.Count > MostUses)
        {
            TextBlock more = Line(Ui.Theme.TextFaint, Ui.Theme.UiFont);
            more.Text = string.Create(CultureInfo.InvariantCulture, $"and {found.Count - MostUses:N0} more");
            uses.Children.Add(Lead("", "", more).Row);
        }
    }

    private void OnTexturesChanged(object? sender, PropertyChangedEventArgs e)
    {
        // The last each change of the pick tells, and of what can be done.
        if (e.PropertyName is nameof(TextureViewerViewModel.ShowPreviewPlaceholder))
            Show();
    }

    private void Show()
    {
        IReadOnlyList<TextureFacts> facts = textures.SelectionFacts;
        Present(facts.Count switch { 0 => null, 1 => facts[0].Name, _ => $"{facts.Count} textures" });
        ShowActions();
        image.Source = textures.PreviewImage ?? (textures.SelectedIndex >= 0 && textures.SelectedIndex < textures.TextureCount ? textures.TexturesModel[textures.SelectedIndex].Thumbnail : null);
        if (facts.Count == 0)
            return;
        string One(Func<TextureFacts, string> of) => facts.Select(of).Distinct().ToArray() is [var same] ? same : "Mixed";
        size.Text = One(each => $"{each.Width} × {each.Height}");
        bytes.Text = Formatting.FormatSize(facts.Sum(each => each.DataSize));
        format.Text = facts.Count == 1 ? textures.SelectedFormat : One(each => Formatting.FormatTextureFormat(Textures.TextureFormatNames.Name(each.Format)));
        mips.Text = One(each => TextureItem.Mips(each.MipCount));
        uses.IsVisible = facts.Count == 1;
    }

    private void ShowActions()
    {
        ChromeToolButton[] now = textures.ReadOnly ? [LargeButton, ExtractButton] : [LargeButton, ReplaceButton, RenameButton, ExtractButton, RemoveButton];
        Avalonia.Controls.Controls row = ((Panel)actions.Child!).Children;
        if (row.Count != now.Length)
        {
            row.Clear();
            row.AddRange(now);
        }
        ReplaceButton.IsEnabled = RenameButton.IsEnabled = textures.CanEditSingle;
        ExtractButton.IsEnabled = textures.CanExtractSelection;
        RemoveButton.IsEnabled = textures.CanRemove;
    }

    private static TextBlock Note() => Line(Ui.Theme.TextFaint, Ui.Theme.MonoFont, size: Ui.Theme.SmallFontSize);

    private static DockPanel With(Control value, TextBlock note)
    {
        note.Margin = new Thickness(6, 0, 0, 0);
        note.TextTrimming = TextTrimming.None;
        DockPanel.SetDock(note, Dock.Right);
        return new DockPanel { Children = { note, value } };
    }

    private static ChromeToolButton Button(string icon, string says, Action does)
    {
        var button = new ChromeToolButton
        {
            Bordered = false, InWell = true, CornerRadius = Ui.Theme.InnerCorner, IconKind = icon, IconSize = 14, IconThickness = 1.5, Focusable = false,
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
        };
        ThemedToolTip.Set(button, says);
        AutomationProperties.SetName(button, says.Split("  ")[0]);
        button.Click += (_, _) => does();
        return button;
    }
}
