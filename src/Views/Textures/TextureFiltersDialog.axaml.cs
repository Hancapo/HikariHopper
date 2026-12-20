using HikariHopper.Core;
using HikariHopper.ViewModels;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

public partial class TextureFiltersDialog : TextureToolDialog
{
    private bool setting;

    public TextureFiltersDialog()
    {
        InitializeComponent();
        Configure(AlphaSwitch, "Opaque", "Uses alpha");
        Configure(MipSwitch, "Base only", "With mips");
        Configure(ChangesSwitch, "Modified only");
        foreach (var combo in new[] { FormatCombo, ResolutionCombo })
        {
            combo.PropertyChanged += (_, e) =>
            {
                if (e.Property == FlatComboBox.CurrentValueProperty)
                    ApplyChoices();
            };
            combo.ContainerPrepared += (_, e) =>
            {
                if (e.Container is FlatComboBoxItem row)
                    ShowCount(combo, row, e.Index);
            };
            combo.DropDownOpened += (_, _) => ShowCounts(combo);
        }
        ClearFilters.Click += (_, _) =>
        {
            setting = true;
            FormatCombo.SelectedIndex = ResolutionCombo.SelectedIndex = 0;
            AlphaSwitch.SelectedIndex = MipSwitch.SelectedIndex = ChangesSwitch.SelectedIndex = 0;
            setting = false;
            ApplyChoices();
            FormatCombo.Focus();
        };
        ThemedToolTip.Set(ClearFilters, "Clear filters and keep the name search and sort order");
    }

    private void Configure(SegmentedSwitch control, string first, string? second = null)
    {
        control.Sides.Add(new SwitchSide { Text = "Any", Label = "Any", Width = 82 });
        control.Sides.Add(new SwitchSide { Text = first, Label = first, Width = second is null ? 226 : 112 });
        if (second is not null)
            control.Sides.Add(new SwitchSide { Text = second, Label = second, Width = 114 });
        control.SideRequested += (_, side) =>
        {
            control.SelectedIndex = side;
            ApplyChoices();
        };
    }

    private static bool? Choice(SegmentedSwitch control) => control.SelectedIndex switch { 1 => false, 2 => true, _ => null };

    private void ApplyChoices()
    {
        if (!setting && IsOpen)
            ViewModel!.ApplyFilters(new TextureFilters(FormatCombo.CurrentValue as string, ResolutionCombo.CurrentValue as TextureSize,
                Choice(AlphaSwitch), Choice(MipSwitch), ChangesSwitch.SelectedIndex == 1));
    }

    protected override void OnOpened()
    {
        base.OnOpened();
        setting = true;
        var filters = ViewModel!.Filters;
        var items = ViewModel.TexturesModel;
        // Keep a choice available even if an edit removed its last match.
        var formats = items.Select(item => item.ExactFormatName).Append(filters.Format).OfType<string>()
            .Distinct().Order(StringComparer.OrdinalIgnoreCase);
        var sizes = items.Select(item => new TextureSize(item.Texture.Width, item.Texture.Height))
            .Append(filters.Resolution).OfType<TextureSize>().Distinct()
            .OrderBy(size => (long)size.Width * size.Height).ThenBy(size => size.Width);
        Fill(FormatCombo, formats.Select(f => new FlatComboOption(Formatting.FormatTextureFormat(f, includeExact: true), f)), filters.Format);
        Fill(ResolutionCombo, sizes.Select(size => new FlatComboOption($"{size.Width} × {size.Height}", size)), filters.Resolution);
        AlphaSwitch.SelectedIndex = filters.UsesAlpha switch { null => 0, false => 1, true => 2 };
        MipSwitch.SelectedIndex = filters.HasMipmaps switch { null => 0, false => 1, true => 2 };
        ChangesSwitch.SelectedIndex = filters.ModifiedOnly ? 1 : 0;
        setting = false;
        Refresh();
        FormatCombo.Focus();
    }

    private static void Fill(FlatComboBox combo, IEnumerable<FlatComboOption> choices, object? current)
    {
        FlatComboOption[] options = [new("Any"), .. choices];
        combo.ItemsSource = options;
        combo.SelectedIndex = Array.FindIndex(options, option => Equals(option.Value, current));
    }

    // Each choice shows how many textures would match with the other filters left as they are.
    private void ShowCount(FlatComboBox combo, FlatComboBoxItem row, int index)
    {
        if (ViewModel is not { } model || index < 0 || index >= combo.ItemCount || combo.Items[index] is not FlatComboOption choice)
            return;
        var candidate = combo == FormatCombo ? model.Filters with { Format = choice.Value as string }
            : model.Filters with { Resolution = choice.Value as TextureSize };
        row.Note = candidate.UsesAlpha.HasValue && model.ReadingAlpha ? "…"
            : model.TexturesModel.Count(item => model.Matches(item, candidate)).ToString();
    }

    private void ShowCounts(FlatComboBox combo)
    {
        if (combo.IsDropDownOpen)
            foreach (var row in combo.GetRealizedContainers().OfType<FlatComboBoxItem>())
                ShowCount(combo, row, combo.IndexFromContainer(row));
    }

    protected override void OnViewModelChanged(string? property)
    {
        base.OnViewModelChanged(property);
        if (property == nameof(TextureViewerViewModel.VisibleTextures))
            Refresh();
    }

    private void Refresh()
    {
        if (setting || !IsOpen || ViewModel is not { } model)
            return;
        ClearFilters.IsEnabled = model.Filters != default;
        MatchCount.Text = model.ReadingAlpha ? "Checking alpha…" : $"{model.VisibleTextures.Count} of {model.TextureCount} textures";
        ShowCounts(FormatCombo);
        ShowCounts(ResolutionCombo);
    }
}
